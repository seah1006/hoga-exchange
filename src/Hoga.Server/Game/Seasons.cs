using System.Globalization;

namespace Hoga.Server;

internal sealed class SeasonOptions
{
    public string SeasonStartRound { get; init; } = "";
}

internal readonly record struct SeasonWeek(string Id, string StartsRound, string EndsRound)
{
    private const string RoundFormat = "yyyy-MM-dd";

    internal static bool TryRound(string round, out DateOnly date) =>
        DateOnly.TryParseExact(round, RoundFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    internal static SeasonWeek FromRound(string round)
    {
        if (!TryRound(round, out var date)) throw new InvalidDataException("Invalid season round date.");
        return Create(ISOWeek.GetYear(date), ISOWeek.GetWeekOfYear(date));
    }

    internal static bool TryId(string id, out SeasonWeek week)
    {
        week = default;
        if (id.Length != 8 || id.AsSpan(4, 2) is not "-W" ||
            !int.TryParse(id.AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out var year) ||
            !int.TryParse(id.AsSpan(6, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ||
            year is < 1 or > 9999 || number < 1 || number > ISOWeek.GetWeeksInYear(year) ||
            ISOWeek.ToDateOnly(year, number, DayOfWeek.Monday) > DateOnly.MaxValue.AddDays(-6)) return false;
        week = Create(year, number);
        return week.Id == id;
    }

    private static SeasonWeek Create(int year, int number)
    {
        var monday = ISOWeek.ToDateOnly(year, number, DayOfWeek.Monday);
        return new(FormattableString.Invariant($"{year:D4}-W{number:D2}"),
            monday.ToString(RoundFormat, CultureInfo.InvariantCulture),
            monday.AddDays(6).ToString(RoundFormat, CultureInfo.InvariantCulture));
    }
}

internal sealed record SeasonResult(string Season, string MemberId, string Nickname, int Points, int Rounds,
    int BestRound, int Rank, string Tier, DateTime EndedAtUtc);

internal sealed record SeasonParticipation(string MemberId, string Nickname, string Round, int Points, DateTime EndedAtUtc,
    string Generation);

internal static class SeasonRules
{
    // 점수 합산 라운드 수 및 API 표시 한도 (임의 지정)
    private const int ScoringRounds = 5;
    internal const int BoardLimit = 50, HistoryLimit = 30;

    internal static IEnumerable<int> DayPoints(IEnumerable<SeasonParticipation> entries) =>
        entries.GroupBy(e => e.Round, StringComparer.Ordinal).Select(date => date.Max(e => e.Points));

    internal static int Points(IEnumerable<int> dateScores) => dateScores.OrderDescending().Take(ScoringRounds).Sum();

    internal static SeasonResult[] Rank(SeasonWeek week, IEnumerable<SeasonParticipation> entries, DateTime updatedAtUtc) => entries
        .GroupBy(e => e.MemberId, StringComparer.Ordinal).Select(member =>
        {
            var dates = DayPoints(member).ToArray();
            return new { Id = member.Key, member.First().Nickname, Points = Points(dates), Rounds = dates.Length,
                Best = dates.Max(), FirstAt = member.Min(e => e.EndedAtUtc) };
        })
        .OrderByDescending(e => e.Points).ThenBy(e => e.Rounds).ThenByDescending(e => e.Best)
        .ThenBy(e => e.FirstAt).ThenBy(e => e.Id, StringComparer.Ordinal)
        .Select((e, i) => new SeasonResult(week.Id, e.Id, e.Nickname, e.Points, e.Rounds, e.Best,
            i + 1, Tiers.For(e.Points).Code, updatedAtUtc)).ToArray();
}
