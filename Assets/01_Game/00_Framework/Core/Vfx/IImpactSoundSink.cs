using UnityEngine;

namespace Zombera.Vfx
{
    /// <summary>Receives the cue chosen by the impact matrix so SFX never has to resolve surfaces again.</summary>
    public interface IImpactSoundSink
    {
        void PlayImpactSound(string cueId, Vector3 point);
    }
}
