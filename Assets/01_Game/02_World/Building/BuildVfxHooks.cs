// BuildVfxHooks.cs
// Scope: Unity-side play and attach helpers for the build VFX hooks. The pure key/scale rules live in
// Core/Building/Data/BuildVfxKeys.cs; this file caches the nine resolved VfxKey values, reads the one
// cheap in-combat signal and attaches the SurfaceMarker, so each call site stays a few lines.
using UnityEngine;
using Zombera.Building;
using Zombera.Characters.Work;
using Zombera.Core;
using Zombera.Jobs;
using Zombera.Vfx;

namespace Zombera.World.Building
{
    internal static class BuildVfxHooks
    {
        private const int MaterialCount = 4;

        private static readonly VfxKey[] CompletionKeys = new VfxKey[MaterialCount];
        private static readonly VfxKey[] WorkKeys = new VfxKey[MaterialCount];
        private static readonly VfxKey[] DestroyedKeys = new VfxKey[MaterialCount];
        private static bool _keysResolved;

        /// <summary>Completion effect at the piece's centre: its base position plus half its catalogue height.</summary>
        internal static void PlayCompletion(BuildPieceDef def, Vector3 basePosition)
        {
            if (def == null)
            {
                return;
            }

            var position = basePosition + new Vector3(0f, def.FootprintMeters.Y * 0.5f, 0f);
            Play(CompletionKeys, BuildVfxKeys.MaterialOf(def), position, BuildVfxKeys.ScaleOf(def));
        }

        /// <summary>One work tick at the worker's position; the director enforces its own one-per-site limit.</summary>
        internal static void PlayWork(BuildPieceDef def, Vector3 workerPosition)
        {
            if (def == null)
            {
                return;
            }

            Play(WorkKeys, BuildVfxKeys.MaterialOf(def), workerPosition, BuildVfxKeys.ScaleOf(def));
        }

        internal static void PlayDestroyed(BuildPieceDef def, Vector3 position)
        {
            if (def == null)
            {
                return;
            }

            Play(DestroyedKeys, BuildVfxKeys.MaterialOf(def), position, BuildVfxKeys.ScaleOf(def));
        }

        /// <summary>Adds the root's <see cref="SurfaceMarker" /> once; a re-stream finds and reuses it.</summary>
        internal static void EnsureSurfaceMarker(GameObject root, BuildPieceDef def)
        {
            if (root == null || def == null)
            {
                return;
            }

            var marker = root.GetComponent<SurfaceMarker>();
            if (marker == null)
            {
                marker = root.AddComponent<SurfaceMarker>();
            }

            marker.Kind = SurfaceKindOf(BuildVfxKeys.MaterialOf(def));
        }

        internal static void EnsureSurfaceMarker(GameObject root, string defId)
        {
            if (root == null || !BuildCatalog.TryGet(defId, out var def))
            {
                return;
            }

            EnsureSurfaceMarker(root, def);
        }

        private static void Play(VfxKey[] keys, BuildVfxMaterial material, Vector3 position, float scale)
        {
            if (material == BuildVfxMaterial.None || !TryEnsureKeys())
            {
                return;
            }

            var key = keys[(int)material];
            if (!key.IsValid)
            {
                return;
            }

            VfxService.PlayOneShot(key, position, Quaternion.identity, Priority(), scale);
        }

        private static bool TryEnsureKeys()
        {
            if (_keysResolved)
            {
                return true;
            }

            // Gate first: VfxService.Key cannot resolve keys before a world session exists. Once it
            // does, report ready even when a key is missing — Play skips only that invalid key. The
            // cache flag stays false while any key is invalid, so a late backend is retried later.
            if (!WorldSessionGate.IsAllowed)
            {
                return false;
            }

            var allValid = true;
            for (var i = (int)BuildVfxMaterial.Wood; i < MaterialCount; i++)
            {
                var material = (BuildVfxMaterial)i;
                var completion = VfxService.Key(BuildVfxKeys.CompletionKey(material));
                var work = VfxService.Key(BuildVfxKeys.WorkKey(material));
                var destroyed = VfxService.Key(BuildVfxKeys.DestroyedKey(material));
                CompletionKeys[i] = completion;
                WorkKeys[i] = work;
                DestroyedKeys[i] = destroyed;
                if (!completion.IsValid || !work.IsValid || !destroyed.IsValid)
                {
                    allValid = false;
                }
            }

            _keysResolved = allValid;
            return true;
        }

        /// <summary>Alert is the job board's existing "an enemy was spotted" state; everything else is ambient.</summary>
        private static VfxPriority Priority()
        {
            var workManager = WorkManager.Instance;
            var board = workManager != null ? workManager.Board : null;
            return board != null && board.Posture == ThreatPosture.Alert
                ? VfxPriority.ActiveCombat
                : VfxPriority.Ambient;
        }

        private static SurfaceKind SurfaceKindOf(BuildVfxMaterial material)
        {
            switch (material)
            {
                case BuildVfxMaterial.Wood: return SurfaceKind.Wood;
                case BuildVfxMaterial.Metal: return SurfaceKind.Metal;
                case BuildVfxMaterial.Concrete: return SurfaceKind.Concrete;
                default: return SurfaceKind.Unknown;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetForSubsystemRegistration()
        {
            _keysResolved = false;
        }
    }
}
