using Hoga.Server.Operations;
using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace Hoga.Server;
internal sealed record RankingSnapshot(string Generation, string Round, DateTime UpdatedAtUtc, RankCandidate[] Entries);
internal sealed partial class MarketLoop
{
    private AccountLedger _ledger = null!;
    private string _round = null!;
    private RankingSnapshot _ranking = null!;
    private long _lastRanking;
    private readonly Dictionary<string, string> _online = new(StringComparer.Ordinal);
    private readonly HashSet<string> _withdrawn = new(StringComparer.Ordinal);
    private string Generation => _header.MarketGeneration?.ToString("N") ?? "legacy";
    private string RoundPath => _path + "." + Generation + ".round";
    private sealed record RoundMetadata(string Round, long InitialCash, long InitialShares);

    internal Task<BackupCheckpoint> CaptureBackup(ISqliteSnapshot snapshot, string dbStage, CancellationToken ct) => Invoke(async () =>
    {
        var checkpoint = new BackupCheckpoint();
        try
        {
            using var scope = scopes.CreateScope();
            var paths = scope.ServiceProvider.GetRequiredService<Members.StoragePaths>();
            // Capture a committed SQLite image at the same market command boundary as the journal cut.
            if (!await snapshot.Copy(paths.Database, dbStage, ct)) throw new IOException("SQLite backup unavailable.");
            checkpoint.Add("journal/market.jsonl", _path);
            checkpoint.Add("journal/market.jsonl." + Generation + ".round", RoundPath);
            foreach (var path in Directory.EnumerateFiles(Path.GetDirectoryName(_path)!, "market-????????-??????.jsonl"))
                if (DateTime.TryParseExact(Path.GetFileName(path), "'market-'yyyyMMdd-HHmmss'.jsonl'", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                    checkpoint.Add("journal/" + Path.GetFileName(path), path);
            foreach (var path in Directory.EnumerateFiles(paths.Keys, "*.xml"))
                checkpoint.Add("keys/" + Path.GetFileName(path), path);
            return checkpoint;
        }
        catch { await checkpoint.DisposeAsync(); throw; }
    }, ct, readOnly: true, waitForCompletion: true);

    private void LoadRound(DateTimeOffset now, bool restoring = false)
    {
        RoundMetadata metadata;
        if (File.Exists(RoundPath))
            metadata = JsonSerializer.Deserialize<RoundMetadata>(File.ReadAllText(RoundPath))
                ?? throw new InvalidDataException("Missing round metadata.");
        else
        {
            var options = configuration.Value;
            if (restoring && !options.AllowMissingRoundMetadata)
                throw new InvalidDataException("Existing journal has no matching .round metadata.");
            if (restoring) logger.LogWarning("Missing .round metadata explicitly reconstructed from current settings");
            metadata = new(RoundAt(now), options.InitialCash, options.InitialShares);
            var staged = RoundPath + ".tmp";
            File.WriteAllText(staged, JsonSerializer.Serialize(metadata));
            File.Move(staged, RoundPath);
        }
        var initialValue = (Int128)metadata.InitialCash + (Int128)metadata.InitialShares * _header.BasePrice;
        if (!DateOnly.TryParseExact(metadata.Round, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) ||
            metadata.InitialCash < 0 || metadata.InitialShares < 0 ||
            initialValue <= 0 || initialValue > long.MaxValue)
            throw new InvalidDataException("Invalid .round metadata.");
        _round = metadata.Round;
        _ledger = new(metadata.InitialCash, metadata.InitialShares, _header.BasePrice);
    }
    private string RoundAt(DateTimeOffset now)
    {
        var local = TimeZoneInfo.ConvertTime(now, TimeZoneInfo.FindSystemTimeZoneById("Asia/Seoul"));
        var reset = MarketOptions.TryParseResetTime(configuration.Value.DailyResetLocalTime, out var clock) ? clock : new TimeOnly(5, 0);
        return local.Date.AddDays(local.TimeOfDay < reset.ToTimeSpan() ? -1 : 0).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }
    private AccountSnapshot AccountView(string id) => _ledger.Snapshot(id, _round, _engine.DynamicReferencePrice) with { IsDemo = IsDemoOwner(id) };
    internal Task<AccountSnapshot> Account(string id, CancellationToken ct) => Read(() => AccountView(id), ct);
    internal Task<AccountOrder[]> MemberOrders(string id, CancellationToken ct) => Read(() => _ledger.Orders(id, _projection.Vi is not null), ct);
    internal Task<AccountTrade[]> MemberTrades(string id, CancellationToken ct) => Read(() => _ledger.Trades(id), ct);
    internal Task<RankingSnapshot> Ranking(CancellationToken ct) => Read(() => _ranking, ct);
    internal Task<bool> Unsubscribe(string id) => Read(() => _online.Remove(id), CancellationToken.None);

    internal Task<bool> RevokeAccountSubscriptions(string id) => Invoke(() =>
    {
        RevokeAccount(id);
        return ValueTask.FromResult(true);
    }, CancellationToken.None, readOnly: true, waitForCompletion: true);
    private void RevokeAccount(string id)
    {
        foreach (var key in _online.Where(p => p.Value == id).Select(p => p.Key).ToArray()) _online.Remove(key);
    }

    private async Task PublishAccount(string id)
    {
        var connections = _online.Where(p => p.Value == id).Select(p => p.Key).ToArray();
        if (connections.Length == 0) return;
        using var send = CancellationTokenSource.CreateLinkedTokenSource(_stopping);
        send.CancelAfter(TimeSpan.FromSeconds(1));
        try { await hub.Clients.Clients(connections).SendAsync("accountUpdate", AccountView(id), send.Token); }
        catch (Exception ex) { logger.LogWarning("Account update delivery failed ({FailureType})", ex.GetType().Name); }
    }
    private void RefreshRanking(DateTimeOffset now)
    {
        _lastRanking = time.GetTimestamp();
        _ranking = new(Generation, _round, now.UtcDateTime, _ledger.Standings(_engine.DynamicReferencePrice));
    }
    private async Task<bool> SaveRound(DateTimeOffset now)
    {
        // Match balances and VWAP to the successful attempt's LogicalNow(); trading continues between retries.
        var closeLogicalMs = LogicalNow();
        var valuationPrice = _ledger.ClosingPrices.Vwap(closeLogicalMs, _engine.DynamicReferencePrice);
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MarketDb>();
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(_stopping);
            // A staged result for the live generation is hidden by read APIs until rotation succeeds.
            var staged = await db.Rounds.AsNoTracking().SingleOrDefaultAsync(r => r.Generation == Generation, _stopping);
            if (staged is not null)
                await AchievementRules.ForRound(db, staged.Round, staged.EndedAtUtc).ExecuteDeleteAsync(_stopping);
            await db.Rounds.Where(r => r.Generation == Generation).ExecuteDeleteAsync(_stopping);
            var endedAt = now.UtcDateTime;
            // A frozen clock or successive manual resets can produce the same timestamp on one date.
            while (await db.Rounds.AnyAsync(r => r.Round == _round && r.EndedAtUtc == endedAt, _stopping))
                endedAt = endedAt.AddTicks(1);
            var standings = _ledger.Standings(valuationPrice);
            var members = await db.Users.Select(u => new { u.Id, u.Nickname, u.IsDemo }).ToDictionaryAsync(u => u.Id, _stopping);
            bool Excluded(string id)
                => IsDemoOwner(id) || !members.TryGetValue(id, out var member) || member.IsDemo;
            var scores = RoundScoring.Calculate(standings, Excluded);
            var result = new RoundResult { Generation = Generation, Round = _round, EndedAtUtc = endedAt,
                ValuationPrice = valuationPrice,
                Entries = standings.Select((a, i) => new RoundEntry(Generation, i + 1, a.Id,
                    members.GetValueOrDefault(a.Id)?.Nickname ?? Members.DeletedNickname, a.ReturnBp, a.Valuation,
                    a.TradeCount, scores[i].RoundPoints, scores[i].RankBonus)).ToList() };
            var seasonStart = scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<SeasonOptions>>().Value.SeasonStartRound;
            await AchievementRules.Stage(db, result, _ledger, Excluded, seasonStart, _stopping);
            db.Rounds.Add(result);
            await db.SaveChangesAsync(_stopping);
            await transaction.CommitAsync(_stopping);
            scope.ServiceProvider.GetRequiredService<SeasonBoard>().RoundSaved();
            return true;
        }
        catch (Exception ex) when (ex is DbUpdateException or Microsoft.Data.Sqlite.SqliteException)
        { logger.LogWarning("Round result could not be saved"); return false; }
    }
    internal Task<bool> Withdraw(string id, CancellationToken ct) => Invoke(async () =>
    {
        if (_withdrawn.Contains(id)) return true;
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MarketDb>();
        var users = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<Member>>();
        var user = await users.FindByIdAsync(id);
        if (user is null) return true;
        foreach (var orderId in _ledger.OpenOrders(id).ToArray())
            await Process(new Hoga.Engine.CancelOrder(orderId, checked(_seq + 1), LogicalNow()));
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(_stopping);
            await db.Set<RoundEntry>().Where(e => e.MemberId == id)
                .ExecuteUpdateAsync(e => e.SetProperty(x => x.Nickname, Members.DeletedNickname), _stopping);
            await db.SeasonResults.Where(e => e.MemberId == id)
                .ExecuteUpdateAsync(e => e.SetProperty(x => x.Nickname, Members.DeletedNickname), _stopping);
            await db.Achievements.Where(a => a.MemberId == id).ExecuteDeleteAsync(_stopping);
            if (!(await users.DeleteAsync(user)).Succeeded) return false;
            await transaction.CommitAsync(_stopping);
        }
        catch (Exception ex) when (ex is DbUpdateException or Microsoft.Data.Sqlite.SqliteException)
        { logger.LogWarning("Account removal could not be saved"); return false; }
        scope.ServiceProvider.GetRequiredService<SeasonBoard>().Invalidate();
        _withdrawn.Add(id);
        foreach (var key in _online.Where(p => p.Value == id).Select(p => p.Key).ToArray()) _online.Remove(key);
        return true;
    }, ct);
}
