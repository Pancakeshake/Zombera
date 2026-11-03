// Scope: F1a world fire port - the SFX loop seam, reached through FirePorts until SFX cues land.
using UnityEngine;
using Zombera.Fire;

namespace Zombera.World.Fire
{
    /// <summary>
    ///     Looping fire audio. A zero handle means "no loop now"; callers must treat every method as a
    ///     no-op for handle 0, exactly like SfxService does today.
    /// </summary>
    public interface IFireAudioPort
    {
        int StartLoop(FireTier tier, Transform follow);

        void SetLoop(int h, float volume01);

        void StopLoop(int h);
    }
}
