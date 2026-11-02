// Pure capture-once ledger for PlayerSaveProvider's squad sweep: the instance key decides a repeated
// unit, while UnitId decides two different units that somehow share an id.
using System;
using System.Collections.Generic;

namespace Zombera.Characters.Work
{
    public enum SquadCaptureDecision
    {
        Capture,
        Skip,
        RegenerateThenCapture
    }

    public sealed class SquadCaptureLedger
    {
        private readonly HashSet<int> _capturedInstances = new();
        private readonly HashSet<string> _capturedUnitIds = new(StringComparer.Ordinal);

        // A repeated instance is the same recruit seen twice (roster + active-unit sweep): skip it.
        // Only two different instances that genuinely share an id need a regenerated id.
        public SquadCaptureDecision Decide(int instanceKey, string unitId)
        {
            if (_capturedInstances.Contains(instanceKey))
            {
                return SquadCaptureDecision.Skip;
            }

            if (!string.IsNullOrWhiteSpace(unitId) && _capturedUnitIds.Contains(unitId))
            {
                return SquadCaptureDecision.RegenerateThenCapture;
            }

            return SquadCaptureDecision.Capture;
        }

        public void Commit(int instanceKey, string unitId)
        {
            _capturedInstances.Add(instanceKey);
            if (!string.IsNullOrWhiteSpace(unitId))
            {
                _capturedUnitIds.Add(unitId);
            }
        }

        public void Reset()
        {
            _capturedInstances.Clear();
            _capturedUnitIds.Clear();
        }
    }
}
