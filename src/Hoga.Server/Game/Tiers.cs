namespace Hoga.Server;

internal static class Tiers
{
    internal sealed record Tier(int At, string Code, string Name);

    // 등급 이름 및 하한 (임의 지정), 오름차순.
    private static readonly Tier[] Levels =
    [
        new(0, "coin", "동전주"), new(50, "small", "소형주"), new(130, "mid", "중형주"),
        new(230, "large", "대형주"), new(330, "blueChip", "우량주"), new(430, "leader", "대장주")
    ];

    internal static Tier For(int points) => Levels.Last(t => points >= t.At);
    internal static int? NextAt(int points) => Levels.FirstOrDefault(t => points < t.At)?.At;
}
