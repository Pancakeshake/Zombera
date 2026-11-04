// Stealth witness adapter (PLAN §8.5): one Vandalism report per committed (cell, layer) inside a
// house owned by anyone but the player. The handler already gates the call on IForeignLandQuery and
// on a commit, so this class only resolves the worker's Unit and the live PerceptionService.
//
// NEVER THROWS: a witness write happens after the terrain commit, and a perception bug must not turn
// a finished dig into a failed job. Missing service and transport failures are logged once.
using System;
using UnityEngine;
using Zombera.AI.Perception;
using Zombera.Characters;
using Zombera.Landscaping;
using Zombera.Perception;

namespace Zombera.World.Landscaping
{
    public sealed class StealthWitnessPort : ILandscapeWitnessPort
    {
        private readonly Func<long, Unit> _resolveUnit;
        private bool _missingLogged;
        private bool _failureLogged;

        public StealthWitnessPort(Func<long, Unit> resolveUnit)
        {
            _resolveUnit = resolveUnit;
        }

        public void ReportVandalism(long workerId, float x, float y, float z, long ownerKey)
        {
            if (ownerKey <= 0L)
            {
                return;
            }

            PerceptionService service = PerceptionService.Instance;
            if (service == null)
            {
                LogMissingOnce();
                return;
            }

            Unit unit = _resolveUnit != null ? _resolveUnit(workerId) : null;
            if (unit == null)
            {
                return;
            }

            try
            {
                service.ReportWitnessableAct(
                    unit,
                    WitnessKind.Vandalism,
                    new Vector3(x, y, z),
                    PerceptionKeys.House((int)ownerKey));
            }
            catch (Exception exception)
            {
                LogFailureOnce(exception);
            }
        }

        private void LogMissingOnce()
        {
            if (_missingLogged)
            {
                return;
            }

            _missingLogged = true;
            Debug.LogWarning("[Landscaping] No PerceptionService; vandalism from landscaping is not " +
                             "reported. Further misses are not logged.");
        }

        private void LogFailureOnce(Exception exception)
        {
            if (_failureLogged)
            {
                return;
            }

            _failureLogged = true;
            Debug.LogWarning("[Landscaping] Witness report failed (" + exception.GetType().Name + ": " +
                             exception.Message + "); the terrain commit stands and further failures are " +
                             "not logged.");
        }
    }
}
