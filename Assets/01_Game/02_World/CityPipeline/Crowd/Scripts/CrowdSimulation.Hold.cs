using UnityEngine;

namespace Zombera.World.Crowd
{
    /// <summary>How a held civilian is handed back to the crowd.</summary>
    public enum CivilianReleaseMode
    {
        /// <summary>Back to ordinary sidewalk life from where the civilian stands.</summary>
        Resume = 0,

        /// <summary>Run away from the last <c>faceTowards</c> and stay in the normal flee lifecycle.</summary>
        Flee = 1,

        /// <summary>Hand the body to the caller: removed from the simulation, never a despawn.</summary>
        Detach = 2
    }

    /// <summary>
    ///     The hold / release / detach seam on the pure simulation. A hold stops one civilian where it stands,
    ///     turns it toward a point and exempts it from every retirement path until exactly one release — an
    ///     explicit <see cref="Release" /> or the <see cref="CrowdSimulationSettings.HoldSafetyTimeoutSeconds" />
    ///     safety net. Holding nothing leaves every other path bit-for-bit unchanged.
    /// </summary>
    public sealed partial class CrowdSimulation
    {
        /// <summary>Number of hold safety timeouts that have auto-released a civilian.</summary>
        public int HoldTimeoutTotal { get; private set; }

        /// <summary>Civilians currently held; each one counts against <see cref="CrowdSimulationSettings.MaxHeld" />.</summary>
        public int HeldCount
        {
            get
            {
                var held = 0;
                for (var i = 0; i < _civilians.Count; i++)
                    if (_civilians[i].IsHeld) held++;
                return held;
            }
        }

        /// <summary>
        ///     Stops an active civilian, turns it toward <paramref name="faceTowards" /> over ~0.3 s and exempts
        ///     it from despawn, thinning, cap trimming, recycling and <see cref="Reset" /> until released.
        ///     False when the id is unknown, already held, or <see cref="CrowdSimulationSettings.MaxHeld" /> is
        ///     reached.
        /// </summary>
        public bool TryHold(int civilianId, Vector3 faceTowards)
        {
            if (!TryGetCivilian(civilianId, out var civilian) || civilian.IsHeld) return false;
            if (HeldCount >= Mathf.Max(0, _settings.MaxHeld)) return false;

            civilian.IsHeld = true;
            civilian.HeldSeconds = 0f;
            civilian.HoldFaceTowards = faceTowards;
            civilian.Walker?.SetHeld(true);
            SyncKinematics(civilian);
            return true;
        }

        /// <summary>Points a held civilian at a new world position; ignored when the id is not held.</summary>
        public void UpdateHoldFacing(int civilianId, Vector3 faceTowards)
        {
            if (!TryGetCivilian(civilianId, out var civilian) || !civilian.IsHeld) return;
            civilian.HoldFaceTowards = faceTowards;
        }

        /// <summary>
        ///     Ends one hold exactly once. False when the id is unknown or not held. Resume returns the civilian
        ///     to sidewalk life, Flee arms the run gait away from the last facing, and Detach removes it from
        ///     the simulation with its slot freed and no <see cref="PersonDespawned" /> callback.
        /// </summary>
        public bool Release(int civilianId, CivilianReleaseMode mode)
        {
            if (!TryGetCivilian(civilianId, out var civilian) || !civilian.IsHeld) return false;

            EndHold(civilian);
            if (mode == CivilianReleaseMode.Flee)
            {
                civilian.Walker?.FaceAwayFrom(civilian.HoldFaceTowards);
                civilian.Walker?.SetFleeing(true);
                civilian.IsFleeing = true;
            }

            SyncKinematics(civilian);
            if (civilian.Walker != null) civilian.HeadingDegrees = civilian.Walker.HeadingDegrees;
            if (mode == CivilianReleaseMode.Detach) DetachCivilian(civilian);
            return true;
        }

        /// <summary>Finds an active civilian by its stable id. Allocation-free.</summary>
        public bool TryGetCivilian(int civilianId, out CrowdSimCivilian civilian)
        {
            for (var i = 0; i < _civilians.Count; i++)
            {
                if (_civilians[i].Id != civilianId) continue;
                civilian = _civilians[i];
                return true;
            }

            civilian = null;
            return false;
        }

        /// <summary>Advances one held civilian: facing and the safety clock. Called from the active-set tick.</summary>
        private void UpdateHold(CrowdSimCivilian civilian, float deltaTime)
        {
            civilian.HeldSeconds += deltaTime;
            civilian.Walker?.FaceTowards(civilian.HoldFaceTowards, deltaTime);

            if (civilian.HeldSeconds < Mathf.Max(0f, _settings.HoldSafetyTimeoutSeconds)) return;
            HoldTimeoutTotal++;
            EndHold(civilian);
        }

        private static void EndHold(CrowdSimCivilian civilian)
        {
            civilian.IsHeld = false;
            civilian.HeldSeconds = 0f;
            civilian.Walker?.SetHeld(false);
        }

        /// <summary>
        ///     Removes a detached civilian from the active set without a despawn event or callback: its slot is
        ///     freed for the next spawn, and the host keeps the body.
        /// </summary>
        private void DetachCivilian(CrowdSimCivilian civilian)
        {
            _civilians.Remove(civilian);
            ClearHoldState(civilian);
            _free.Push(civilian);
        }

        private static void ClearHoldState(CrowdSimCivilian civilian)
        {
            civilian.IsHeld = false;
            civilian.HeldSeconds = 0f;
            civilian.HoldFaceTowards = default;
        }
    }
}
