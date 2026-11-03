// Scope: one level-up VFX call per award, throttled for player and squad units.
using System;
using UnityEngine;
using Zombera.Vfx;

namespace Zombera.Characters
{
    public sealed partial class UnitStats
    {
        internal const float LevelUpVfxCooldownSeconds = 1.5f;

        [NonSerialized] private float _lastLevelUpVfxTime = float.NegativeInfinity;

        internal static bool ShouldPlayLevelUpVfx(
            bool isSquadMember,
            float lastTime,
            float now,
            float cooldownSeconds)
        {
            return isSquadMember && now - lastTime >= cooldownSeconds;
        }

        private void TryPlayLevelUpVfx()
        {
            var unit = _levelEventUnit;
            var isSquadMember = unit != null &&
                                (unit.Role == UnitRole.Player || unit.Role == UnitRole.SquadMember);
            var now = Time.time;
            if (!ShouldPlayLevelUpVfx(isSquadMember, _lastLevelUpVfxTime, now, LevelUpVfxCooldownSeconds))
                return;

            var played = VfxService.PlayOneShot(
                VfxService.Key("rts.levelup"),
                transform.position,
                Quaternion.identity,
                VfxPriority.PlayerBase);
            if (played) _lastLevelUpVfxTime = now;
        }
    }
}
