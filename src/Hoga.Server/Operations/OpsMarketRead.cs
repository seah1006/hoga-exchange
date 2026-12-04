using Hoga.Server.Operations;

namespace Hoga.Server;

internal sealed partial class MarketLoop
{
    private (string Generation, long Seq, string State, string Ledger)? _opsHashes;

    internal Task<OpsMarket> ReadOpsMarket(CancellationToken stop) => Read(() =>
    {
        // Read on the same boundary as /api/state/hash; avoid recomputing while idle.
        var generation = Generation;
        if (_opsHashes is not { } hashes || hashes.Generation != generation || hashes.Seq != _seq)
        {
            hashes = (generation, _seq, _engine.ComputeStateHash(), _ledger.Hash());
            _opsHashes = hashes;
        }
        return new OpsMarket(_seq, hashes.State, hashes.Ledger, _round, new FileInfo(_path).Length, _restored);
    }, stop);
}
