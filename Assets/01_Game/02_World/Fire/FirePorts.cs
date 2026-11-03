// Scope: F1a world fire port - process-wide access to the VFX, SFX and base-building adapters.
using UnityEngine;
using Zombera.Fire;

namespace Zombera.World.Fire
{
    /// <summary>
    ///     Every seam fire does not own yet lives here. The properties never return null: each defaults to
    ///     a no-op implementation, so fire code can call it unconditionally and an adapter can be installed
    ///     later without touching a call site.
    /// </summary>
    public static class FirePorts
    {
        private static readonly IFireVisualPort NullVisualPort = new NullVisual();
        private static readonly IFireAudioPort NullAudioPort = new NullAudio();
        private static readonly IFireStructureLitPort NullStructureLitPort = new NullStructureLit();

        private static IFireVisualPort _visual = NullVisualPort;
        private static IFireAudioPort _audio = NullAudioPort;
        private static IFireStructureLitPort _structureLit = NullStructureLitPort;

        public static IFireVisualPort Visual
        {
            get => _visual;
            set => _visual = value ?? NullVisualPort;
        }

        public static IFireAudioPort Audio
        {
            get => _audio;
            set => _audio = value ?? NullAudioPort;
        }

        public static IFireStructureLitPort StructureLit
        {
            get => _structureLit;
            set => _structureLit = value ?? NullStructureLitPort;
        }

        internal static bool IsNullPort(IFireVisualPort port) => ReferenceEquals(port, NullVisualPort);

        internal static bool IsNullPort(IFireAudioPort port) => ReferenceEquals(port, NullAudioPort);

        internal static bool IsNullPort(IFireStructureLitPort port) => ReferenceEquals(port, NullStructureLitPort);

        private sealed class NullVisual : IFireVisualPort
        {
            public int Acquire(FireTier tier, Vector3 pos, Quaternion rot, FireVisualPriority priority) => 0;

            public void Move(int h, Vector3 pos, Quaternion rot)
            {
            }

            public void SetIntensity(int h, float intensity01)
            {
            }

            public void Release(int h, float fadeSeconds)
            {
            }

            public bool IsVisible(int h) => false;
        }

        private sealed class NullAudio : IFireAudioPort
        {
            public int StartLoop(FireTier tier, Transform follow) => 0;

            public void SetLoop(int h, float volume01)
            {
            }

            public void StopLoop(int h)
            {
            }
        }

        private sealed class NullStructureLit : IFireStructureLitPort
        {
            public void SetLit(GameObject structureRoot, bool lit, float intensity01)
            {
            }
        }
    }
}
