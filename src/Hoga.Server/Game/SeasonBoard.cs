using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hoga.Server;

internal sealed record SeasonSnapshot(SeasonWeek Week, DateTime UpdatedAtUtc, SeasonResult[] Entries, string Generation);

internal sealed class SeasonBoard(MarketLoop market, IServiceScopeFactory scopes, IOptions<SeasonOptions> options,
    TimeProvider time, ILogger<MarketLoop> log)
{
    private readonly SemaphoreSlim _gate = new(1);
    private readonly SemaphoreSlim _finalizeGate = new(1);
    private readonly HashSet<string> _emptyFinalized = new(StringComparer.Ordinal);
    private readonly Channel<bool> _refresh = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
    {
        SingleReader = true, FullMode = BoundedChannelFullMode.DropWrite, AllowSynchronousContinuations = false
    });
    private long _version, _cachedVersion;
    private SeasonSnapshot? _cached;
    private int _currentLoads;
    internal int CurrentLoads => Volatile.Read(ref _currentLoads);

    internal static void Register(IServiceCollection services)
    {
        services.AddOptions<SeasonOptions>().BindConfiguration("Game")
            .Validate(o => string.IsNullOrEmpty(o.SeasonStartRound) || SeasonWeek.TryRound(o.SeasonStartRound, out _),
                "Game:SeasonStartRound must be empty or YYYY-MM-DD.").ValidateOnStart();
        services.AddSingleton<SeasonBoard>();
        services.AddHostedService<SeasonFinalizer>();
    }

    internal void Invalidate() => Interlocked.Increment(ref _version);

    internal void RoundSaved()
    {
        Invalidate();
        RequestFinalization();
    }

    internal void RequestFinalization() => _refresh.Writer.TryWrite(true);

    internal IAsyncEnumerable<bool> Refreshes(CancellationToken ct) => _refresh.Reader.ReadAllAsync(ct);

    internal async Task<SeasonSnapshot> Current(CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            while (true)
            {
                var version = Volatile.Read(ref _version);
                var live = await market.Ranking(ct);
                if (_cached is { } cached && _cachedVersion == version && cached.Generation == live.Generation &&
                    version == Volatile.Read(ref _version)) return cached;

                var week = SeasonWeek.FromRound(live.Round);
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<MarketDb>();
                var rows = await Participants(db, week, live.Generation, ct);
                Interlocked.Increment(ref _currentLoads);
                if (version != Volatile.Read(ref _version)) continue;
                var at = time.GetUtcNow().UtcDateTime;
                _cachedVersion = version;
                return _cached = new(week, at, SeasonRules.Rank(week, rows, at), live.Generation);
            }
        }
        finally { _gate.Release(); }
    }

    private string FirstRound(string round) => string.CompareOrdinal(round, options.Value.SeasonStartRound) >= 0
        ? round : options.Value.SeasonStartRound;

    private async Task<SeasonParticipation[]> Participants(MarketDb db, SeasonWeek week, string generation, CancellationToken ct,
        string? owner = null, string? throughRound = null)
    {
        var earliest = FirstRound(week.StartsRound);
        var until = throughRound ?? week.EndsRound;
        var query = from round in db.Rounds.AsNoTracking()
                    where round.Generation != generation && round.Round.CompareTo(earliest) >= 0 && round.Round.CompareTo(until) <= 0
                    from entry in round.Entries
                    join member in db.Users on entry.MemberId equals member.Id
                    where entry.TradeCount > 0 && !member.IsDemo && (owner == null || entry.MemberId == owner)
                    select new SeasonParticipation(member.Id, member.Nickname, round.Round,
                        entry.RoundPoints + entry.RankBonus, round.EndedAtUtc, round.Generation);
        var rows = await query.ToArrayAsync(ct);
        return rows.Where(e => !MarketLoop.IsDemoOwner(e.MemberId)).ToArray();
    }

    internal async Task<LastRoundSummary?> LastRound(MarketDb db, string owner, string generation, CancellationToken ct)
    {
        var round = await db.Rounds.AsNoTracking().Where(r => r.Generation != generation)
            .OrderByDescending(r => r.EndedAtUtc).ThenByDescending(r => r.Generation).FirstOrDefaultAsync(ct);
        if (round is null) return null;
        var entry = await db.Set<RoundEntry>().AsNoTracking().FirstOrDefaultAsync(e => e.Generation == round.Generation && e.MemberId == owner, ct);
        if (entry is null) return null;
        var week = SeasonWeek.FromRound(round.Round);
        var rows = await Participants(db, week, generation, ct, owner, round.Round);
        var before = SeasonRules.Points(SeasonRules.DayPoints(rows.Where(e => e.Generation != round.Generation)));
        var after = SeasonRules.Points(SeasonRules.DayPoints(rows));
        var newAchievements = await AchievementRules.ForRound(db, round.Round, round.EndedAtUtc)
            .Where(a => a.MemberId == owner).OrderBy(a => a.Code).Select(a => a.Code).ToArrayAsync(ct);
        return new(round.Round, entry.Rank, entry.ReturnBp, entry.RoundPoints, entry.RankBonus,
            Tiers.For(before).Code, Tiers.For(after).Code, newAchievements);
    }

    internal async Task FinalizeEnded(CancellationToken ct)
    {
        await _finalizeGate.WaitAsync(ct);
        try
        {
            // Ranking is queued behind the reset. A saved row whose rotation failed is still live.
            var live = await market.Ranking(ct);
            foreach (var week in await PendingWeeks(live, ct))
            {
                ct.ThrowIfCancellationRequested();
                try { await FinalizeWeek(week, live.Generation, ct); }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                { log.LogWarning("Season finalization deferred for {Season} ({FailureType})", week.Id, ex.GetType().Name); }
            }
        }
        finally { _finalizeGate.Release(); }
    }

    private async Task<SeasonWeek[]> PendingWeeks(RankingSnapshot live, CancellationToken ct)
    {
        var currentWeek = SeasonWeek.FromRound(live.Round);
        var lower = FirstRound("");
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MarketDb>();
        var known = (await db.SeasonResults.Select(s => s.Season).Distinct().ToArrayAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var dates = await db.Rounds.Where(r => r.Generation != live.Generation && r.Round.CompareTo(lower) >= 0 &&
                r.Round.CompareTo(currentWeek.StartsRound) < 0)
            .Select(r => r.Round).Distinct().ToArrayAsync(ct);
        return dates.Select(SeasonWeek.FromRound).Distinct()
            .Where(w => !known.Contains(w.Id) && !_emptyFinalized.Contains(w.Id))
            .OrderBy(w => w.Id, StringComparer.Ordinal).ToArray();
    }

    private async Task FinalizeWeek(SeasonWeek week, string generation, CancellationToken ct)
    {
        // A fresh context keeps another week's tracked state out of this transaction, even after a failure.
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MarketDb>();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (await db.SeasonResults.AnyAsync(e => e.Season == week.Id, ct)) return;
        var rows = await Participants(db, week, generation, ct);
        if (rows.Length > 0)
        {
            db.SeasonResults.AddRange(SeasonRules.Rank(week, rows, time.GetUtcNow().UtcDateTime));
            await db.SaveChangesAsync(ct);
        }
        await transaction.CommitAsync(ct);
        if (rows.Length == 0) _emptyFinalized.Add(week.Id);
    }
}

internal sealed record LastRoundSummary(string Round, int Rank, long ReturnBp, int RoundPoints, int RankBonus,
    string TierBefore, string TierAfter, string[] NewAchievements);

// Production logging already allows the market lifecycle category.
internal sealed class SeasonFinalizer(SeasonBoard board, ILogger<MarketLoop> log, TimeProvider time) : BackgroundService
{
    internal static readonly TimeSpan RetryInterval = TimeSpan.FromMinutes(10); // 임의 지정

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await using var timer = time.CreateTimer(_ =>
        {
            if (!stoppingToken.IsCancellationRequested) board.RequestFinalization();
        }, null, RetryInterval, RetryInterval);
        await TryFinalize(stoppingToken);
        await foreach (var _ in board.Refreshes(stoppingToken)) await TryFinalize(stoppingToken);
    }

    private async Task TryFinalize(CancellationToken ct)
    {
        try { await board.FinalizeEnded(ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) { log.LogWarning("Season finalization deferred ({FailureType})", ex.GetType().Name); }
    }
}
