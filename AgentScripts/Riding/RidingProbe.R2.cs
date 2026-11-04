// R2 probe entries: take direct control of the main character, step into reach, photograph the seat.
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.AI;
using Zombera.Characters;
using Zombera.Characters.DirectControl;
using Zombera.Systems;
using Zombera.World.Riding;

namespace AgentScripts
{
    public static partial class RidingProbe
    {
        private const string ShotDirectory =
            @"A:\Zombera\.claude\worktrees\goofy-bell-f3922e\artifacts\riding-horses\screenshots";
        private const int ShotWidth = 1600;
        private const int ShotHeight = 900;
        private const float ShotDistance = 4f;
        private const float SideShotClearance = 1.2f;
        private const float ReachStandOff = 1.5f;

        /// <summary>Selects the main character and acquires direct control, as the vehicle probe does.</summary>
        public static string AcquireControl()
        {
            if (!Application.isPlaying) return "[FAIL] not in play mode";

            var current = DirectControlRegistry.Current;
            if (current != null) return $"already controlling '{current.name}'";

            var unit = FindPlayerUnit();
            if (unit == null) return "[FAIL] no living player unit among the active units";

            var acquired = DirectControlRegistry.Acquire(unit);
            return $"acquire '{unit.name}' => {acquired}; current={DirectControlRegistry.Current?.name ?? "<none>"}";
        }

        /// <summary>Warps the controlled unit to the horse's left, inside the 2.5 m interaction reach.</summary>
        public static string MoveIntoReach()
        {
            var actor = DirectControlRegistry.Current;
            if (actor == null) return "[FAIL] no directly controlled unit";

            var horse = FindProbeHorse();
            if (horse == null)
            {
                return "[FAIL] no probe horse ('" + BlockHorseProbeName() + "' or '" + PrefabHorseName +
                       "') in the scene";
            }

            var left = horse.transform.position - (horse.transform.right * ReachStandOff);
            if (!NavMesh.SamplePosition(left, out var navHit, 2f, NavMesh.AllAreas))
            {
                return $"[FAIL] no NavMesh within 2 m of {Format(left)} beside '{horse.name}'";
            }

            var agent = actor.GetComponent<NavMeshAgent>();
            if (agent != null && agent.isOnNavMesh) agent.Warp(navHit.position);
            else actor.transform.position = navHit.position;

            var distance = Vector3.Distance(actor.transform.position, horse.transform.position);
            return $"'{actor.name}' at {Format(actor.transform.position)}, {distance:F2} m from the horse";
        }

        /// <summary>Prefers the real prefab when both probe horses exist; the spawn entries remove the other.</summary>
        private static GameObject FindProbeHorse()
        {
            var prefabHorse = GameObject.Find(PrefabHorseName);
            return prefabHorse != null ? prefabHorse : GameObject.Find(BlockHorseProbeName());
        }

        /// <summary>Renders one side or behind view of the seated horse to a PNG under artifacts.</summary>
        public static string Shot(string fileStem, bool behind)
        {
            var horse = SeatedHorse();
            if (horse == null) return "[FAIL] no seated horse";

            var root = horse.transform;
            var eye = behind
                ? root.position - (root.forward * ShotDistance) + (Vector3.up * 2.2f)
                : root.position - (root.right * ShotDistance) + (Vector3.up * 1.6f);
            var aim = root.position + (Vector3.up * 1.5f);
            var path = Path.Combine(ShotDirectory, fileStem + ".png");
            // The barrel's near side is about 0.6 m from the horse's centre; anything closer to the camera is foreground.
            var nearClip = behind ? 0.1f : ShotDistance - SideShotClearance;
            return RenderShot(eye, aim, path, nearClip);
        }

        private static string RenderShot(Vector3 eye, Vector3 aim, string path, float nearClip)
        {
            var cameraObject = new GameObject("~RidingShotCamera");
            var target = new RenderTexture(ShotWidth, ShotHeight, 24, RenderTextureFormat.ARGB32);
            try
            {
                var camera = cameraObject.AddComponent<Camera>();
                camera.transform.position = eye;
                camera.transform.LookAt(aim);
                camera.fieldOfView = 40f;
                camera.nearClipPlane = nearClip;
                camera.targetTexture = target;
                camera.Render();
                camera.targetTexture = null;
                return WriteShot(target, path);
            }
            finally
            {
                target.Release();
                UnityEngine.Object.DestroyImmediate(target);
                UnityEngine.Object.DestroyImmediate(cameraObject);
            }
        }

        private static string WriteShot(RenderTexture source, string path)
        {
            var previous = RenderTexture.active;
            RenderTexture.active = source;
            var pixels = new Texture2D(source.width, source.height, TextureFormat.RGB24, false);
            pixels.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0);
            pixels.Apply();
            RenderTexture.active = previous;

            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, pixels.EncodeToPNG());
            var center = pixels.GetPixel(source.width / 2, source.height / 2);
            UnityEngine.Object.DestroyImmediate(pixels);
            return $"wrote {path} centerPixel={center}";
        }

        public static string RideWalk() => Ride(1, 0f);
        public static string RideGallop() => Ride(3, 0f);
        public static string ShotHaltSide() => Shot("r2-halt-side", false);
        public static string ShotHaltBehind() => Shot("r2-halt-behind", true);
        public static string ShotGallopSide() => Shot("r2-gallop-side", false);
        public static string ShotGallopBehind() => Shot("r2-gallop-behind", true);

        private static Unit FindPlayerUnit()
        {
            if (!UnitManager.HasInstance) return null;

            List<Unit> units = UnitManager.Instance.GetAllActiveUnits();
            foreach (var unit in units)
            {
                if (unit != null && unit.Role == UnitRole.Player) return unit;
            }

            return null;
        }

        private static string BlockHorseProbeName() => ProbeHorseName + "_Block";
    }
}
