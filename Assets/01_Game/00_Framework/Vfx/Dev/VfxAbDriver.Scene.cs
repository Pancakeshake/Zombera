#if UNITY_EDITOR || DEVELOPMENT_BUILD
using UnityEngine;

namespace Zombera.Vfx.Runtime.Dev
{
    /// <summary>
    ///     Scene construction for the A/B driver. Everything here is fixed geometry with shared materials: the point is
    ///     to give the VFX director a real camera and real world-space hit points, while keeping the non-VFX GPU cost
    ///     small and identical in both runs. The zombie and squad actors are deterministic proxies, not the live
    ///     ZombieManager prefabs (the Vfx assembly cannot reference Zombera.AI without an asmdef change).
    /// </summary>
    public sealed partial class VfxAbDriver
    {
        private const float GroundSize = 40f;
        private const float ZombieBodyHeight = 1f;
        private const float SquadBodyHeight = 0.95f;

        private void BuildScene()
        {
            _zombies = new Transform[VfxAbTimeline.ZombieCount];
            _zombieStart = new Vector3[VfxAbTimeline.ZombieCount];
            _squad = new Transform[VfxAbTimeline.SquadSize];

            var zombieMaterial = CreateMaterial(new Color(0.28f, 0.36f, 0.22f, 1f));
            var squadMaterial = CreateMaterial(new Color(0.2f, 0.25f, 0.34f, 1f));
            var groundMaterial = CreateMaterial(new Color(0.34f, 0.33f, 0.3f, 1f));
            CreateGround(groundMaterial);
            CreateZombies(zombieMaterial);
            CreateSquad(squadMaterial);
            CreateCamera();
            EnsureSun();
            UpdateCamera(0f);
            Debug.Log("[VfxAb] scene zombies=" + _zombies.Length + " squad=" + _squad.Length);
        }

        private void CreateGround(Material material)
        {
            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "~VfxAbGround";
            ground.transform.SetPositionAndRotation(new Vector3(0f, 0f, 6f), Quaternion.identity);
            ground.transform.localScale = new Vector3(GroundSize / 10f, 1f, GroundSize / 10f);
            ground.GetComponent<Renderer>().sharedMaterial = material;
        }

        private void CreateZombies(Material material)
        {
            var spawns = 0;
            var events = _timeline.Events;
            for (var i = 0; i < events.Length && spawns < _zombies.Length; i++)
            {
                if (events[i].Kind != VfxAbEventKind.ZombieSpawn) continue;
                var index = events[i].Index % _zombies.Length;
                var start = new Vector3(
                    events[i].SpreadX * 7f,
                    0f,
                    9f + (index % 4) * 1.7f + events[i].SpreadY * 0.25f);
                _zombieStart[index] = start;
                _zombies[index] = CreateCapsule(
                    "~VfxAbZombie" + index, start + Vector3.up * ZombieBodyHeight, material, new Vector3(0.55f, 1f, 0.55f));
                _zombies[index].gameObject.layer = ZombieLayer;
                spawns++;
            }
        }

        private void CreateSquad(Material material)
        {
            for (var i = 0; i < _squad.Length; i++)
            {
                _squad[i] = CreateCapsule(
                    "~VfxAbSquad" + i, SquadPosition(i), material, new Vector3(0.5f, 0.95f, 0.5f));
                _squad[i].rotation = Quaternion.LookRotation(Vector3.forward, Vector3.up);
            }
        }

        private static Transform CreateCapsule(string name, Vector3 position, Material material, Vector3 scale)
        {
            var capsule = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            capsule.name = name;
            capsule.transform.position = position;
            capsule.transform.localScale = scale;
            capsule.GetComponent<Renderer>().sharedMaterial = material;
            return capsule.transform;
        }

        private void CreateCamera()
        {
            var go = new GameObject("~VfxAbCamera");
            go.tag = "MainCamera";
            var camera = go.AddComponent<Camera>();
            camera.depth = 100f;
            camera.clearFlags = CameraClearFlags.Skybox;
            camera.farClipPlane = 120f;
            camera.fieldOfView = 55f;
            _camera = camera;

            var cameras = Camera.allCameras;
            for (var i = 0; i < cameras.Length; i++)
            {
                if (cameras[i] != camera) cameras[i].enabled = false;
            }
        }

        private static void EnsureSun()
        {
            if (RenderSettings.sun != null) return;
            var go = new GameObject("~VfxAbSun");
            var light = go.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.1f;
            light.shadows = LightShadows.Soft;
            go.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            RenderSettings.sun = light;
        }

        private static Material CreateMaterial(Color color)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            var material = new Material(shader);
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
            if (material.HasProperty("_Color")) material.SetColor("_Color", color);
            return material;
        }

        private static Vector3 SquadPosition(int index)
        {
            return new Vector3(-4.5f + index * 3f, SquadBodyHeight, -3.5f);
        }
    }
}
#endif
