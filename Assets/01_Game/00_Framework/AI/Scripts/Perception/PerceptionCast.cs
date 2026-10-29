// The one place that decides how the perception rays are cast. Pure data (no state, no allocation), so the
// host and LosParityProbe cannot disagree about the layer mask or about trigger handling.
using UnityEngine;

namespace Zombera.AI.Perception
{
    /// <summary>
    ///     Mask + trigger mode for one occlusion ray. Sight adds the layer-2 door proxies Interiors pools around
    ///     every nearby door and reports triggers (the classifier then ignores all but occluders); sound keeps the
    ///     configured mask and ignores triggers, so a focused house's door leaf is not attenuated twice.
    /// </summary>
    public readonly struct PerceptionCast
    {
        /// <summary>Unity's Ignore Raycast layer, where Interiors pools its door hover triggers.</summary>
        public const int DoorTriggerLayer = 2;

        public readonly int Mask;

        public readonly QueryTriggerInteraction Triggers;

        private PerceptionCast(int mask, QueryTriggerInteraction triggers)
        {
            Mask = mask;
            Triggers = triggers;
        }

        /// <summary>Sight: the configured mask plus layer-2 door triggers, and trigger colliders are reported.</summary>
        public static PerceptionCast Sight(LayerMask occlusionMask)
        {
            return new PerceptionCast(occlusionMask.value | (1 << DoorTriggerLayer), QueryTriggerInteraction.Collide);
        }

        /// <summary>Sound: the configured mask only, triggers ignored (no double attenuation with a door leaf).</summary>
        public static PerceptionCast Sound(LayerMask occlusionMask)
        {
            return new PerceptionCast(occlusionMask.value, QueryTriggerInteraction.Ignore);
        }
    }
}
