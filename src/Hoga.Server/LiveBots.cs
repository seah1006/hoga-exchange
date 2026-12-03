using Hoga.Bots;
using Hoga.Engine;

namespace Hoga.Server;

// Runs exclusively on the market queue. Strategies produce proposals, never engine commands.
internal sealed class LiveBots(long seed, long basePrice, double intensity = 1.0)
{
    internal const long TickMs = 100; // Same logical grid as TASK-005 (toy setting).
    internal const long CooldownMs = 180_000; // 임의 지정: includes a possible 150s VI auction.
    private readonly TickSizeTable _ticks = new();
    private readonly SplitMix64 _fairStream = SplitMix64.ForFairValue(seed);
    private readonly Bot[] _regular = [new MarketMaker(seed), new Noise(seed), new Momentum(seed)];
    private readonly Bot _fatFinger = new FatFinger(seed);
    private readonly Bot _panic = new PanicSeller(seed);
    private readonly Dictionary<string, Bot> _owners = new(StringComparer.Ordinal);
    private long _fair = basePrice, _previousClose = basePrice, _downStreak;
    private long _expires;
    private bool _fired;
    private long _fairDraws, _panicQuotes;
    private long? _previousPanicOffer;
    private readonly long[] _regularQuotes = new long[3];
    internal Scenario CurrentScenario { get; private set; }

    internal sealed record State(Scenario Scenario, long Expires, bool Fired, long Fair, long PreviousClose,
        long DownStreak, long FairDraws, long[] RegularQuotes, long PanicQuotes, long? PreviousPanicOffer);

    internal State Capture() => new(CurrentScenario, _expires, _fired, _fair, _previousClose,
        _downStreak, _fairDraws, _regularQuotes.ToArray(), _panicQuotes, _previousPanicOffer);

    // Only called on fresh strategies. Inventory and open orders are independently replayed from the journal.
    internal void Restore(State state)
    {
        CurrentScenario = state.Scenario;
        (_expires, _fired, _fair, _previousClose, _downStreak) =
            (state.Expires, state.Fired, state.Fair, state.PreviousClose, state.DownStreak);
        for (; _fairDraws < state.FairDraws; _fairDraws++) _fairStream.NextBelow(3);
        // Each non-null requote consumes the same draws regardless of market inputs, including an empty Momentum quote.
        // Use the strategies themselves so rejection sampling stays identical and no private RNG API is needed.
        if (state.RegularQuotes.Length != _regular.Length) throw new InvalidDataException("Invalid bot quote counters.");
        for (var i = 0; i < _regular.Length; i++)
            for (; _regularQuotes[i] < state.RegularQuotes[i]; _regularQuotes[i]++)
                _regular[i].Requote(new(1_000, state.Fair, state.PreviousClose, state.PreviousClose, 0, state.Fair));
        if (state.PreviousPanicOffer is long offer)
        {
            // With last price = offer + 200 and lower limit = offer, the quote always restores the exact raw offer.
            var view = new MarketView(1_000, state.Fair, offer + 200, state.PreviousClose, 2, offer);
            for (; _panicQuotes < state.PanicQuotes; _panicQuotes++) _panic.Requote(view);
            _previousPanicOffer = offer;
        }
    }

    private long StrategyStep(long tick) => (long)Math.Floor(tick / TickMs * intensity);
    internal bool ChangesOnTick(long tick) => StrategyStep(tick) > StrategyStep(tick - TickMs) ||
        (CurrentScenario != Scenario.Calm && tick >= _expires) ||
        (!_fired && (CurrentScenario == Scenario.FatFinger || CurrentScenario == Scenario.PanicSell && tick % 1_000 == 0));

    public async ValueTask Select(Scenario scenario, long now, Func<string, Task> cancel)
    {
        if (CurrentScenario == Scenario.PanicSell)
            foreach (var id in _panic.LiveOrders.ToArray()) await cancel(id);
        CurrentScenario = scenario;
        _expires = checked(now + CooldownMs);
        _fired = false;
    }

    public async ValueTask Step(long tick, MatchingEngine engine,
        Func<string, Task> cancel, Func<string, Side, long, long, Task> place)
    {
        if (CurrentScenario != Scenario.Calm && tick >= _expires) await Select(Scenario.Calm, tick, cancel);
        // Only the regular strategy clock slows down; the market and scenario clock do not.
        var strategyStep = StrategyStep(tick);
        var regularDue = strategyStep > StrategyStep(tick - TickMs);
        if (regularDue)
        {
            _fair = Math.Clamp(_fair + 10 * (_fairStream.NextBelow(3) - 1), engine.LowerLimit, engine.UpperLimit);
            _fairDraws++;
            for (var i = 0; i < _regular.Length; i++)
                if (_regular[i].Requote(View(strategyStep * TickMs, engine)) is { } quotes)
                {
                    _regularQuotes[i]++;
                    await Requote(_regular[i], quotes);
                }
        }
        if (!_fired && CurrentScenario == Scenario.FatFinger)
        {
            _fired = true;
            // Prime an empty/early book without waiting for the first slow maker refresh (demo policy).
            if (intensity < 1 && _regular[0].LiveOrders.Count == 0)
            {
                _regularQuotes[0]++;
                await Requote(_regular[0], _regular[0].Requote(View(500, engine))!);
            }
            await Requote(_fatFinger, _fatFinger.Requote(View(60_000, engine))!);
        }
        if (!_fired && CurrentScenario == Scenario.PanicSell && tick % 1_000 == 0)
        {
            _fired = true;
            // Selecting the scenario simulates two down ticks (임의 지정), so the demo fires once even in a rising market.
            var quotes = _panic.Requote(View(tick, engine) with { DownStreak = Math.Max(2, _downStreak) })!;
            _panicQuotes++;
            _previousPanicOffer = quotes[0].Price;
            await Requote(_panic, quotes);
        }
        if (regularDue && strategyStep % 10 == 0)
        {
            _downStreak = engine.DynamicReferencePrice < _previousClose ? _downStreak + 1 : 0;
            _previousClose = engine.DynamicReferencePrice;
        }

        async Task Requote(Bot bot, IReadOnlyList<Quote> quotes)
        {
            foreach (var id in bot.LiveOrders.ToArray()) await cancel(id);
            foreach (var quote in quotes)
            {
                var price = _ticks.FloorToTick(Math.Clamp(quote.Price, engine.LowerLimit, engine.UpperLimit));
                await place(bot.Name, quote.Side, price, quote.Quantity);
            }
        }
    }

    private MarketView View(long tick, MatchingEngine engine) =>
        new(tick, _fair, engine.DynamicReferencePrice, _previousClose, _downStreak, engine.LowerLimit);

    public void Observe(OrderCommand command, IReadOnlyList<EngineEvent> events)
    {
        if (command is PlaceLimitOrder p)
        {
            var account = p.AccountId.StartsWith("bot:", StringComparison.Ordinal) ? p.AccountId[4..] : p.AccountId;
            var bot = account switch
            {
                "MarketMaker" => _regular[0], "Noise" => _regular[1], "Momentum" => _regular[2],
                "FatFinger" => _fatFinger, "PanicSeller" => _panic, _ => null
            };
            if (bot is not null)
            {
                _owners.Add(p.OrderId, bot);
                bot.LiveOrders.Add(p.OrderId);
            }
        }
        foreach (var e in events)
        {
            switch (e)
            {
                case Trade t:
                    if (_owners.TryGetValue(t.BuyOrderId, out var buyer)) buyer.Inventory += t.Quantity;
                    if (_owners.TryGetValue(t.SellOrderId, out var seller)) seller.Inventory -= t.Quantity;
                    break;
                case OrderFilled filled: Forget(filled.OrderId); break;
                case OrderCancelled cancelled: Forget(cancelled.OrderId); break;
                case OrderRejected rejected when command is PlaceLimitOrder: Forget(rejected.OrderId); break;
            }
        }
    }

    private void Forget(string id)
    {
        if (_owners.Remove(id, out var bot)) bot.LiveOrders.Remove(id);
    }
}
