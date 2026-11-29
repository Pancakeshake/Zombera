#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections;
using UnityEngine;
using Zombera.Core.Environment;

namespace Zombera.Vfx.Runtime.Dev
{
    /// <summary>
    ///     Scene construction for the A/B driver. Everything here is fixed geometry with shared materials: the point is
    ///     to give the VFX director a real camera and real world-space hit points, while keeping the non-VFX GPU cost
    ///     small and identical in both runs. The zombie and squad actors are deterministic proxies, not the live
    ///     ZombieManager prefabs (the Vfx assembly cannot reference Zombera.AI without an asmdef change).
    ///     An in-world run skips the private ground, camera and sun and stages the same actors on the live world in
    ///     front of the game camera, after rain has soaked the roads.
    /// </summary>
    public sealed partial class VfxAbDriver
    {
        private const float GroundSize = 40f;
        private const float ZombieBodyHeight = 1f;
        private const float SquadBodyHeight = 0.95f;
        private const float AnchorRayLength = 400f;
        private const float RainWaitSeconds = 30f;
        private const float SoakedRain01 = 0.5f;

        private Vector3 _origin;
        private Quaternion _yaw = Quaternion.identity;

        private void BuildScene()
        {
            _zombies = new Transform[VfxAbTimeline.ZombieCount];
            _zombieStart = new Vector3[VfxAbTimeline.ZombieCount];
            _squad = new Transform[VfxAbTimeline.SquadSize];

            var zombieMaterial = CreateMaterial(new Color(0.28f, 0.36f, 0.22f, 1f));
            var squadMaterial = CreateMaterial(new Color(0.2f, 0.25f, 0.34f, 1f));
            if (_options.InWorld) AnchorToGameCamera();
            else BuildPrivateStage();
            CreateZombies(zombieMaterial);
            CreateSquad(squadMaterial);
            UpdateCamera(0f);
            Debug.Log("[VfxAb] scene zombies=" + _zombies.Length + " squad=" + _squad.Length);
        }

        private void BuildPrivateStage()
        {
            CreateGround(CreateMaterial(new Color(0.34f, 0.33f, 0.3f, 1f)));
            CreateCamera();
            EnsureSun();
        }

        /// <summary>Local +z points away from the game camera, origin is where its view centre meets the world.</summary>
        private void AnchorToGameCamera()
        {
            _camera = Camera.main;
            if (_camera == null)
            {
                Debug.LogError("[VfxAb] in-world run found no main camera; staging at the world origin");
                return;
            }

            var view = _camera.transform;
            var forward = Vector3.ProjectOnPlane(view.forward, Vector3.up);
            if (forward.sqrMagnitude < 1e-4f) forward = Vector3.ProjectOnPlane(view.up, Vector3.up);
            _yaw = Quaternion.LookRotation(forward.normalized, Vector3.up);

            var ray = _camera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            var grounded = Physics.Raycast(ray, out var hit, AnchorRayLength, ~0, QueryTriggerInteraction.Ignore);
            _origin = grounded ? hit.point : ray.GetPoint(20f);
            Debug.Log("[VfxAb] in-world anchor=" + _origin + " grounded=" + grounded + " yaw=" + _yaw.eulerAngles.y.ToString("F0")
                + " camera=" + _camera.name + " screen=" + Screen.width + "x" + Screen.height);
        }

        private IEnumerator WaitForSoakedRain()
        {
            var deadline = Time.unscaledTime + RainWaitSeconds;
            while (GameEnvironment.Rain01 < SoakedRain01 && Time.unscaledTime < deadline) yield return null;
            Debug.Log("[VfxAb] rain01=" + GameEnvironment.Rain01.ToString("F2") + " soakSeconds=" + _options.SoakSeconds);
            yield return new WaitForSecondsRealtime(_options.SoakSeconds);
            Debug.Log("[VfxAb] soaked rain01=" + GameEnvironment.Rain01.ToString("F2")
                + " wetness01=" + Shader.GetGlobalFloat("_ZomberaWetness01").ToString("F2"));
        }

        private Vector3 ToWorld(Vector3 local)
        {
            return _origin + _yaw * local;
        }

        /// <summary>Drops a point onto whatever is under it, so blasts sit on sloped terrain in an in-world run.</summary>
        private Vector3 OnGround(Vector3 point, float lift)
        {
            var top = point + Vector3.up * 5f;
            if (_options.InWorld && Physics.Raycast(top, Vector3.down, out var hit, 20f, ~0, QueryTriggerInteraction.Ignore))
                return hit.point + Vector3.up * lift;
            return point + Vector3.up * lift;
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
                    "~VfxAbZombie" + index,
                    ToWorld(start + Vector3.up * ZombieBodyHeight),
                    material,
                    new Vector3(0.55f, 1f, 0.55f));
                _zombies[index].gameObject.layer = ZombieLayer;
                spawns++;
            }
        }

        private void CreateSquad(Material material)
        {
            for (var i = 0; i < _squad.Length; i++)
            {
                _squad[i] = CreateCapsule("~VfxAbSquad" + i, ToWorld(SquadPosition(i)), material, new Vector3(0.5f, 0.95f, 0.5f));
                _squad[i].rotation = _yaw;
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
