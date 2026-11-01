// Scope: landed hard-surface casing cues from the live Zombera.Combat CasingLandedEvent.

#region

using UnityEngine;
using Zombera.Combat;
using Zombera.Core;

#endregion

namespace Zombera.Audio
{
    /// <summary>
    ///     Partial of <see cref="SfxGameplayBridge" />: subscribes <c>CasingLandedEvent</c> in the same
    ///     world-session gate as the other bridges. Terrain and no-hit landings are dropped; the pure
    ///     selector maps the caliber and tags are constants, so a played casing never allocates a string.
    /// </summary>
    public sealed partial class SfxGameplayBridge
    {
        private const string TagCasingPistol = "casing.Casing.Pistol";
        private const string TagCasingRifle = "casing.Casing.Rifle";
        private const string TagCasingShotgun = "casing.Casing.Shotgun";
        private const string TagCasingHeavy = "casing.Casing.Heavy";

        private void SubscribeCasings(CoreEventBus bus)
        {
            bus.Subscribe<CasingLandedEvent>(OnCasingLanded);
        }

        private void UnsubscribeCasings(CoreEventBus bus)
        {
            bus.Unsubscribe<CasingLandedEvent>(OnCasingLanded);
        }

        private void OnCasingLanded(CasingLandedEvent gameEvent)
        {
            if (!GameplayActive() || !gameEvent.HardSurface) return;
            var cue = SfxCasingCueSelector.Select(gameEvent.Caliber);
            if (!cue.HasValue) return;
            Play(cue.Value, gameEvent.Point, CasingTag(cue.Value));
        }

        private static string CasingTag(SfxCueKind cue)
        {
            switch (cue)
            {
                case SfxCueKind.CasingPistol: return TagCasingPistol;
                case SfxCueKind.CasingRifle: return TagCasingRifle;
                case SfxCueKind.CasingShotgun: return TagCasingShotgun;
                case SfxCueKind.CasingHeavy: return TagCasingHeavy;
                default: return TagCasingPistol;
            }
        }
    }
}
