using System.Globalization;
using Microsoft.EntityFrameworkCore;

namespace Hoga.Server;

[Flags]
internal enum AchievementSignals { None = 0, Auction = 1, PriceLimit = 2, Queue = 4, DiscountBuy = 8 }

internal sealed record Achievement(string MemberId, string Code, string Round, DateTime AchievedAtUtc);

internal static class AchievementRules
{
    internal const string Streak7 = "streak7";
    private const int StreakDays = 7; // 임의 지정: TASK-G04
    internal static bool Discounted(long price, long basePrice) => (Int128)price * 10 <= (Int128)basePrice * 9;

    internal static IEnumerable<string> Codes(AchievementSignals signals, int trades, long profit)
    {
        if (signals.HasFlag(AchievementSignals.PriceLimit)) yield return "priceLimit";
        if (trades <= 0) yield break;
        yield return "firstFill";
        if (signals.HasFlag(AchievementSignals.Auction)) yield return "auctionFill";
        if (signals.HasFlag(AchievementSignals.Queue)) yield return "queueFill";
        if (profit > 0 && signals.HasFlag(AchievementSignals.DiscountBuy)) yield return "contrarian";
    }

    internal static bool Streak(string round, string start, IReadOnlySet<string> past)
    {
        if (!SeasonWeek.TryRound(round, out var date) || date.DayNumber < StreakDays - 1) return false;
        for (var i = 0; i < StreakDays; i++)
        {
            var day = date.AddDays(-i).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (string.CompareOrdinal(day, start) < 0 || (i > 0 && !past.Contains(day))) return false;
        }
        return true;
    }

    // Use the saved round's composite date/time identity without adding to the contract table.
    internal static IQueryable<Achievement> ForRound(MarketDb db, string round, DateTime end) =>
        db.Achievements.Where(a => a.Round == round && a.AchievedAtUtc == end);

    internal static async Task Stage(MarketDb db, RoundResult result, AccountLedger ledger, Func<string, bool> excluded,
        string start, CancellationToken ct)
    {
        var candidates = result.Entries.Where(e => !excluded(e.MemberId)).ToArray();
        if (candidates.Length == 0) return;
        var ids = candidates.Select(e => e.MemberId).ToArray();
        var existing = (await db.Achievements.Where(a => ids.Contains(a.MemberId)).Select(a => new { a.MemberId, a.Code })
            .ToArrayAsync(ct)).Select(a => (a.MemberId, a.Code)).ToHashSet();
        var past = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        if (SeasonWeek.TryRound(result.Round, out var date) && date.DayNumber >= StreakDays - 1 &&
            string.CompareOrdinal(result.Round, start) >= 0 && candidates.Any(e => e.TradeCount > 0 && !existing.Contains((e.MemberId, Streak7))))
        {
            var first = date.AddDays(1 - StreakDays).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var rows = await (from round in db.Rounds.AsNoTracking()
                              where round.Generation != result.Generation && round.Round.CompareTo(first) >= 0 &&
                                    round.Round.CompareTo(start) >= 0 && round.Round.CompareTo(result.Round) < 0
                              from entry in round.Entries
                              where entry.TradeCount > 0 && ids.Contains(entry.MemberId)
                              select new { entry.MemberId, round.Round }).Distinct().ToArrayAsync(ct);
            past = rows.GroupBy(r => r.MemberId).ToDictionary(g => g.Key, g => g.Select(r => r.Round).ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);
        }
        foreach (var entry in candidates)
        {
            var id = entry.MemberId;
            // Basis-point display truncates: a strictly positive VWAP-valued profit may display as 0 bp.
            foreach (var code in Codes(ledger.Signals(id), entry.TradeCount, entry.Valuation - ledger.InitialValue)) Add(code);
            if (entry.TradeCount > 0 && past.TryGetValue(id, out var days) && Streak(result.Round, start, days)) Add(Streak7);

            void Add(string code)
            {
                if (existing.Add((id, code))) db.Achievements.Add(new(id, code, result.Round, result.EndedAtUtc));
            }
        }
    }
}
