// Immutable per-load outcome; Watts is the load's declared draw, not what the grid allocated.
namespace Zombera.Power
{
    public sealed class PowerLoadResult
    {
        public PowerLoadResult(string id, PowerLoadState state, string networkId, double watts)
        {
            Id = id ?? string.Empty;
            State = state;
            NetworkId = networkId ?? string.Empty;
            Watts = watts;
        }

        public string Id { get; }

        public PowerLoadState State { get; }

        public string NetworkId { get; }

        public double Watts { get; }
    }
}
