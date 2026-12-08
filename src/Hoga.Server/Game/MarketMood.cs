using System.Globalization;
using Hoga.Bots;

namespace Hoga.Server;

internal enum Mood { Calm, Bullish, Bearish, Volatile }
internal enum NewsKind { FatFinger, PanicSell, Headline }

internal sealed class MarketMoodOptions
{
    public bool Moods { get; set; }
}

// Wire values are strings, consistent with the existing market messages.
internal sealed record MarketNews(string Round, long AtLogicalMs, string Kind, string Headline);
internal sealed record MarketMoodSnapshot(string Round, string Mood, MarketNews[] News);

// All game weights, timings, price steps and headlines are 임의 지정.
internal sealed class MarketMood
{
    internal const int NewsCount = 3;
    internal const long FirstNewsMs = 30 * 60 * 1000;
    internal const long LastNewsMs = 20 * 60 * 60 * 1000;
    internal const long MinGapMs = FirstNewsMs;
    private const int RegularStep = 10, VolatileStep = 20;
    private static readonly int[] Weights = [40, 20, 20, 20];
    internal static ReadOnlySpan<int> MoodWeights => Weights;
    private static readonly NewsKind[] NewsKinds = [NewsKind.FatFinger, NewsKind.PanicSell, NewsKind.Headline];
    private static readonly string[] FatFinger = ["대량 주문 입력 실수 발생", "한 참가자의 주문 수량 입력 오류 포착"];
    private static readonly string[] PanicSell = ["대량 매도 주문 소문 확산", "대규모 매도 물량이 나올 수 있다는 관측"];
    private static readonly string[][] Headlines =
    [
        ["관망세 속 조용한 장세", "시장 참여자들, 뚜렷한 방향 없이 관망"],
        ["강세장에 매수 분위기 이어져", "투자자 관심이 상승 흐름에 집중"],
        ["약세장에 신중한 분위기 이어져", "투자자들, 하락 흐름에 경계감"],
        ["출렁이는 시세에 시장 관심 집중", "가격 등락 폭에 투자자 시선 쏠려"]
    ];

    private readonly string _round;
    private readonly (MarketNews Message, NewsKind Kind)[] _schedule;
    private int _published;
    internal long BotSeed { get; }
    internal Mood Mood { get; }

    internal MarketMood(long seed, string round)
    {
        _round = round;
        var date = DateOnly.ParseExact(round, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var dateNumber = date.Year * 10_000 + date.Month * 100 + date.Day;
        var stream = new SplitMix64(unchecked((ulong)seed ^ (uint)dateNumber));
        BotSeed = unchecked((long)stream.Next());
        var roll = stream.NextBelow(Weights.Sum());
        var index = 0;
        while (roll >= Weights[index]) roll -= Weights[index++];
        Mood = (Mood)index;

        // Sample from the window with the minimum gaps removed, then put the gaps back in sorted order.
        var times = new long[NewsCount];
        var window = LastNewsMs - FirstNewsMs - (NewsCount - 1) * MinGapMs + 1;
        for (var i = 0; i < times.Length; i++) times[i] = stream.NextBelow(window);
        Array.Sort(times);
        _schedule = new (MarketNews, NewsKind)[NewsCount];
        for (var i = 0; i < times.Length; i++)
        {
            var kind = NewsKinds[stream.NextBelow(NewsKinds.Length)];
            var options = kind switch
            {
                NewsKind.FatFinger => FatFinger,
                NewsKind.PanicSell => PanicSell,
                _ => Headlines[index]
            };
            _schedule[i] = (new(round, FirstNewsMs + times[i] + i * MinGapMs, kind.ToString(),
                options[stream.NextBelow(options.Length)]), kind);
        }
    }

    internal static long FairStep(Mood mood, SplitMix64 stream) => mood switch
    {
        Mood.Bullish => RegularStep * Math.Min(1, stream.NextBelow(4) - 1),
        Mood.Bearish => RegularStep * Math.Max(-1, stream.NextBelow(4) - 2),
        Mood.Volatile => VolatileStep * (stream.NextBelow(3) - 1),
        _ => RegularStep * (stream.NextBelow(3) - 1)
    };

    internal bool TryTakeDue(long now, out (MarketNews Message, NewsKind Kind) news)
    {
        if (_published < _schedule.Length && _schedule[_published].Message.AtLogicalMs <= now)
        {
            news = _schedule[_published++];
            return true;
        }
        news = default;
        return false;
    }

    internal void SkipPast(long now)
    {
        while (TryTakeDue(now, out _)) { }
    }

    internal MarketMoodSnapshot Snapshot() => new(_round, Mood.ToString(),
        _schedule.Take(_published).Select(entry => entry.Message).ToArray());
}
