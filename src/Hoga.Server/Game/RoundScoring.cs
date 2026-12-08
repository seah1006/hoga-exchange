namespace Hoga.Server;

internal static class RoundScoring
{
    // 점수 공식, 보너스 기준 및 지급액 (임의 지정)
    private const int BasePoints = 20, ReturnBpPerPoint = 20, MinAdjustment = -20, MaxAdjustment = 80;
    private const int MinParticipantsForBonus = 5;
    private static ReadOnlySpan<int> Bonuses => [15, 10, 5];

    internal readonly record struct Score(int RoundPoints, int RankBonus);

    // Keep the saved standings order, but skip ineligible entries when assigning bonuses.
    internal static Score[] Calculate(IReadOnlyList<RankCandidate> standings, Func<string, bool> isIneligible)
    {
        var participants = Enumerable.Range(0, standings.Count)
            .Where(i => standings[i].TradeCount > 0 && !isIneligible(standings[i].Id)).ToArray();
        var scores = new Score[standings.Count];
        var bonuses = Bonuses;
        for (var rank = 0; rank < participants.Length; rank++)
        {
            var i = participants[rank];
            var adjustment = Math.Clamp(standings[i].ReturnBp / ReturnBpPerPoint, MinAdjustment, MaxAdjustment);
            var bonus = participants.Length >= MinParticipantsForBonus && rank < bonuses.Length ? bonuses[rank] : 0;
            scores[i] = new(BasePoints + (int)adjustment, bonus);
        }
        return scores;
    }
}
