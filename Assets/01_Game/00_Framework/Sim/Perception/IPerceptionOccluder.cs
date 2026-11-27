// A hit collider that is partially transparent to perception: a window, a shutter, a vehicle door, a tent wall.
// Pure C# on purpose (no UnityEngine), so the rules that consume it stay testable without a scene.

namespace Zombera.Perception
{
    /// <summary>
    ///     Optional component contract for sight/sound occluders a ray can hit. A solid wall without this keeps the
    ///     tuning defaults (sight 0, wall sound transmission); an occluder replaces them with its own values.
    /// </summary>
    public interface IPerceptionOccluder
    {
        /// <summary>Fraction of sight that crosses this occluder, 0 = opaque, 1 = fully transparent.</summary>
        float SightTransmission01 { get; }

        /// <summary>Multiplier applied to an audible radius crossing this occluder, 1 = no attenuation.</summary>
        float SoundTransmission01 { get; }

        /// <summary>True when the occluder is open right now (a window pane removed, a shutter raised).</summary>
        bool IsOpen { get; }
    }
}
