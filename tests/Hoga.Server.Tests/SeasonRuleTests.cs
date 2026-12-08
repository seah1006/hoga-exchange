namespace Hoga.Server.Tests;

public sealed class SeasonRuleTests
{
    [Theory]
    [InlineData("2026-12-28", "2026-W53", "2026-12-28", "2027-01-03")]
    [InlineData("2027-01-01", "2026-W53", "2026-12-28", "2027-01-03")]
    [InlineData("2027-01-03", "2026-W53", "2026-12-28", "2027-01-03")]
    [InlineData("2027-01-04", "2027-W01", "2027-01-04", "2027-01-10")]
    [InlineData("2024-12-30", "2025-W01", "2024-12-30", "2025-01-05")]
    public void IsoWeeksSpanCalendarYears(string round, string id, string start, string end)
    {
        Assert.Equal(new SeasonWeek(id, start, end), SeasonWeek.FromRound(round));
        Assert.True(SeasonWeek.TryId(id, out var parsed));
        Assert.Equal(new SeasonWeek(id, start, end), parsed);
    }

    [Theory]
    [InlineData("2027-W53")]
    [InlineData("2026-W00")]
    [InlineData("2026-W1")]
    [InlineData("0000-W01")]
    [InlineData("2026-w50")]
    public void InvalidSeasonIds(string id) => Assert.False(SeasonWeek.TryId(id, out _));

    [Theory]
    [InlineData(49, "coin", "동전주", 50)]
    [InlineData(50, "small", "소형주", 130)]
    [InlineData(129, "small", "소형주", 130)]
    [InlineData(130, "mid", "중형주", 230)]
    [InlineData(229, "mid", "중형주", 230)]
    [InlineData(230, "large", "대형주", 330)]
    [InlineData(329, "large", "대형주", 330)]
    [InlineData(330, "blueChip", "우량주", 430)]
    [InlineData(429, "blueChip", "우량주", 430)]
    [InlineData(430, "leader", "대장주", null)]
    public void TierBoundaries(int points, string code, string name, int? next)
    {
        Assert.Equal(code, Tiers.For(points).Code);
        Assert.Equal(name, Tiers.For(points).Name);
        Assert.Equal(next, Tiers.NextAt(points));
    }

    [Fact]
    public void RankDeduplicatesDatesScoresBestFiveAndBreaksAllTies()
    {
        var start = new DateTime(2026, 12, 28, 0, 0, 0, DateTimeKind.Utc);
        SeasonParticipation Play(string id, int day, int points, int hour = 0)
        {
            var date = start.AddDays(day);
            return new(id, id, date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), points,
                date.AddHours(hour), "fixture");
        }
        var rows = new[] { 10, 20, 30, 40, 50, 60, 70 }.Select((points, day) => Play("top", day, points))
            .Concat([Play("top", 0, 65), Play("top", 0, 15),
                Play("few", 1, 100), Play("best", 0, 90), Play("best", 1, 10),
                Play("later", 0, 80, 2), Play("later", 1, 20),
                Play("a", 0, 80, 1), Play("a", 1, 20), Play("Z", 0, 80, 1), Play("Z", 1, 20)]);
        var ranked = SeasonRules.Rank(SeasonWeek.FromRound("2026-12-28"), rows.Reverse(), start);
        Assert.Equal(new[] { "top", "few", "best", "Z", "a", "later" }, ranked.Select(r => r.MemberId));
        Assert.Equal(new[] { 1, 2, 3, 4, 5, 6 }, ranked.Select(r => r.Rank));
        Assert.Equal((285, 7, 70), (ranked[0].Points, ranked[0].Rounds, ranked[0].BestRound));
    }
}
