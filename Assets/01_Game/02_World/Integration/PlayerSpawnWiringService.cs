#region

using System;
using System.Linq;
using UnityEngine;
using Zombera.BuildingSystem;
using Zombera.Combat;
using Zombera.Core;
using Zombera.Inventory;
using Zombera.Systems;
using Zombera.UI;
using Object = UnityEngine.Object;

#endregion

namespace Zombera.Characters
{
    public static class PlayerSpawnWiringService
    {
        /// <summary>
        ///     The display state a camera had before the world session took it over.
        /// </summary>
        /// <remarks>
        ///     Captured because the world session normalizes whichever camera it adopts - culling mask to
        ///     <c>~0</c>, clear flags to Skybox, and a follow component bolted on - and on the shipped project that
        ///     camera is <c>PersistentDisplayCamera</c>, an authored child of the <c>DontDestroyOnLoad</c>
        ///     GameManager root. It therefore outlives the world scene and goes straight back to rendering the main
        ///     menu, so anything the world session changed has to be put back or the menu inherits a world camera.
        /// </remarks>
        private struct CameraDisplayState
        {
            public Camera Camera;
            public CameraClearFlags ClearFlags;
            public Color BackgroundColor;
            public int CullingMask;
        }

        private static CameraDisplayState _preWorldDisplayState;
        private static bool _hasPreWorldDisplayState;

        public static Camera EnsureWorldCamera(Camera preferredCamera, Vector3 focusPoint)
        {
            LogDiag($"EnsureWorldCamera: preferred={(preferredCamera != null ? preferredCamera.name : "(null)")}, focus={focusPoint}.", preferredCamera);

            var worldCamera = IsUsableGameplayCamera(preferredCamera)
                ? preferredCamera
                : ResolveUsableGameplayCamera();

            if (worldCamera == null)
            {
                worldCamera = CreateRuntimeWorldCamera(focusPoint);
                LogDiag($"EnsureWorldCamera: created runtime camera '{worldCamera.name}'.", worldCamera);
            }
            else
            {
                LogDiag($"EnsureWorldCamera: selected existing camera '{worldCamera.name}'.", worldCamera);
            }

            NormalizeGameplayCameraForWorld(worldCamera);
            LogDiag($"EnsureWorldCamera: normalized '{worldCamera.name}' (enabled={worldCamera.enabled}, clearFlags={worldCamera.clearFlags}, targetTexture={(worldCamera.targetTexture != null ? worldCamera.targetTexture.name : "none")}).", worldCamera);

            RetireDuplicateWorldCameras(worldCamera);

            return worldCamera;
        }

        public static void BindCameraToUnit(GameObject unitObject, Camera worldCamera)
        {
            if (unitObject == null || worldCamera == null) return;

            LogDiag($"BindCameraToUnit: unit='{unitObject.name}', camera='{worldCamera.name}'.", unitObject);

            var input = unitObject.GetComponent<PlayerInputController>();
            if (input != null) input.SetWorldCamera(worldCamera);
            LogDiag($"BindCameraToUnit: inputController={(input != null ? "found" : "missing")}.", unitObject);

            var follow = worldCamera.GetComponent<PlayerFollowCamera>();
            if (follow == null)
            {
                follow = worldCamera.gameObject.AddComponent<PlayerFollowCamera>();
                LogDiag($"BindCameraToUnit: added PlayerFollowCamera to '{worldCamera.name}'.", worldCamera);
            }

            if (follow != null)
            {
                follow.SetTarget(unitObject.transform);
                LogDiag($"BindCameraToUnit: assigned follow target '{unitObject.name}'.", worldCamera);
            }
            else
            {
                LogDiag($"BindCameraToUnit: failed to resolve PlayerFollowCamera on '{worldCamera.name}'.", worldCamera);
            }
        }

        // [AB F5 decl]
        /// <summary>
        ///     Scene systems resolved once per spawn/control-swap pass instead of once per unit.
        /// </summary>
        /// <remarks>
        ///     <see cref="WireInputSystems(GameObject)" /> used to resolve these with whole-scene
        ///     <c>FindFirstObjectByType</c> calls (CombatManager, CombatSystem, plus a SquadManager
        ///     fallback) for EVERY unit. Those engine calls carry no profiler marker, so on the load
        ///     frame they landed in <c>FinalizeWorldSpawnRoutine</c>'s self time. The pass now resolves
        ///     them once and hands the result in.
        /// </remarks>
        public readonly struct InputSystemBindings
        {
            public readonly CombatManager Combat;
            public readonly CombatSystem CombatSystem;
            public readonly SquadManager Squad;

            public InputSystemBindings(CombatManager combat, CombatSystem combatSystem, SquadManager squad)
            {
                Combat = combat;
                CombatSystem = combatSystem;
                Squad = squad;
            }
        }

        public static InputSystemBindings ResolveInputSystemBindings()
        {
            var combatManager = Object.FindFirstObjectByType<CombatManager>();
            var combatSystem = Object.FindFirstObjectByType<CombatSystem>();
            var squadManager = SquadManager.Instance != null
                ? SquadManager.Instance
                : Object.FindFirstObjectByType<SquadManager>();

            return new InputSystemBindings(combatManager, combatSystem, squadManager);
        }
        // [/AB F5 decl]

        public static void WireInputSystems(GameObject unitObject)
        {
            if (unitObject == null) return;

            var input = unitObject.GetComponent<PlayerInputController>();
            if (input == null) return;

            var combatManager = Object.FindFirstObjectByType<CombatManager>();
            var combatSystem = Object.FindFirstObjectByType<CombatSystem>();
            var squadManager = SquadManager.Instance != null
                ? SquadManager.Instance
                : Object.FindFirstObjectByType<SquadManager>();

            input.InjectSystems(combatManager, combatSystem, squadManager);

            if (unitObject.GetComponent<ContainerInteractor>() == null) unitObject.AddComponent<ContainerInteractor>();

            // DoorInteractor is what PlayerInputController.HandleInteractInput() reaches first, and its
            // serialized field on the input controller is only populated when the prefab carries the
            // component. Spawned units are built at runtime, so without this line pressing Interact looks
            // for a door that nothing is listening for.
            if (unitObject.GetComponent<DoorInteractor>() == null) unitObject.AddComponent<DoorInteractor>();
        }

        // [AB F5 decl]
        /// <summary>Wires one unit with a binding set resolved once for the whole pass.</summary>
        public static void WireInputSystems(GameObject unitObject, in InputSystemBindings bindings)
        {
            if (unitObject == null) return;

            var input = unitObject.GetComponent<PlayerInputController>();
            if (input == null) return;

            input.InjectSystems(bindings.Combat, bindings.CombatSystem, bindings.Squad);

            if (unitObject.GetComponent<ContainerInteractor>() == null) unitObject.AddComponent<ContainerInteractor>();

            if (unitObject.GetComponent<DoorInteractor>() == null) unitObject.AddComponent<DoorInteractor>();
        }
        // [/AB F5 decl]

        public static void BindHudToUnit(Unit unit)
        {
            if (unit == null) return;

            var hudManagers =
                Object.FindObjectsByType<HUDManager>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            // ReSharper disable once LoopCanBeConvertedToQueryUsingAnotherGetEnumerator
            foreach (var hudManager in hudManagers) hudManager?.BindPlayerUnit(unit);
        }

        private static Camera ResolveUsableGameplayCamera()
        {
            if (IsUsableGameplayCamera(Camera.main)) return Camera.main;

            var cameras = Object.FindObjectsByType<Camera>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            return cameras.FirstOrDefault(IsUsableGameplayCamera);
        }

        private static bool IsUsableGameplayCamera(Camera candidate)
        {
            if (candidate == null || !candidate.enabled || !candidate.gameObject.activeInHierarchy) return false;

            if (candidate.targetTexture != null) return false;

            var candidateName = candidate.gameObject.name;
            return string.IsNullOrWhiteSpace(candidateName)
                   || candidateName.IndexOf("Preview", StringComparison.OrdinalIgnoreCase) < 0;
        }

        private static Camera CreateRuntimeWorldCamera(Vector3 focusPoint)
        {
            var cameraObject = new GameObject("RuntimeWorldCamera") { tag = "MainCamera" };

            var runtimeCamera = cameraObject.AddComponent<Camera>();
            runtimeCamera.clearFlags = CameraClearFlags.Skybox;
            runtimeCamera.cullingMask = ~0;
            runtimeCamera.nearClipPlane = 0.05f;
            runtimeCamera.farClipPlane = Zombera.UI.DisplayCameraUtility.WorldRenderDistanceMeters;

            cameraObject.transform.position = focusPoint + new Vector3(0f, 12f, -8f);
            cameraObject.transform.rotation = Quaternion.Euler(55f, 0f, 0f);

            if (Object.FindFirstObjectByType<AudioListener>() == null) cameraObject.AddComponent<AudioListener>();

            return runtimeCamera;
        }

        private static void NormalizeGameplayCameraForWorld(Camera camera)
        {
            if (camera == null) return;

            CapturePreWorldDisplayState(camera);

            camera.enabled = true;
            camera.cameraType = CameraType.Game;
            camera.targetDisplay = 0;

            // Preview/portrait pipelines can leave an RT target behind; world gameplay needs direct display output.
            if (camera.targetTexture != null) camera.targetTexture = null;

            if (camera.clearFlags != CameraClearFlags.Skybox)
                camera.clearFlags = CameraClearFlags.Skybox;

            if (camera.cullingMask == 0)
                camera.cullingMask = ~0;

            // THE FAR CLIP IS SET HERE, NOT INHERITED, and this line is the whole reason the value has an owner.
            // An adopted camera carries whatever far plane its scene was last saved with - on the shipped project
            // PersistentDisplayCamera is authored at 5000 m in Boot.unity - and until this assignment existed
            // nothing on the world path overwrote it, so the game rendered 5000 m of world that no code described
            // and the fog hid. The four 3000 m assignments elsewhere are all FALLBACK camera creators that never
            // run while an authored camera exists, which is why they never disagreed with it out loud.
            camera.farClipPlane = Zombera.UI.DisplayCameraUtility.WorldRenderDistanceMeters;
        }

        /// <summary>
        ///     Remembers what the adopted camera looked like before the world session changed it, once per camera.
        /// </summary>
        /// <remarks>
        ///     Once per camera on purpose: <c>EnsureWorldCamera</c> runs on every control-swap, and re-capturing after
        ///     the first normalization would record the WORLD values as the "original" ones and make the restore a
        ///     no-op.
        /// </remarks>
        private static void CapturePreWorldDisplayState(Camera camera)
        {
            if (_hasPreWorldDisplayState && _preWorldDisplayState.Camera == camera) return;

            _preWorldDisplayState = new CameraDisplayState
            {
                Camera = camera,
                ClearFlags = camera.clearFlags,
                BackgroundColor = camera.backgroundColor,
                CullingMask = camera.cullingMask
            };
            _hasPreWorldDisplayState = true;
        }

        /// <summary>
        ///     Hands the adopted camera back: stops it following a unit that is about to be destroyed and restores
        ///     the display state the world session changed.
        /// </summary>
        /// <remarks>
        ///     WHY THIS MUST EXIST. When a world session ends - normally, by quitting to the menu, or by failing
        ///     validation - the player is destroyed. <c>PlayerFollowCamera.LateUpdate</c> then early-returns with no
        ///     target and leaves the transform wherever the follow had put it, which for the shipped project is the
        ///     world spawn kilometres away, while <c>MainMenuController</c> happily REUSES that same persistent
        ///     camera for the menu. The visible result is the menu (and the scene view) rendering from a world
        ///     position, which reads as "the camera went back to the main menu".
        /// </remarks>
        public static void UnbindWorldCamera(Camera worldCamera)
        {
            var camera = worldCamera;
            if (camera == null && _hasPreWorldDisplayState) camera = _preWorldDisplayState.Camera;
            if (camera == null) return;

            var follow = camera.GetComponent<PlayerFollowCamera>();
            if (follow != null)
            {
                follow.SetTarget(null);
                follow.enabled = false;

                if (Application.isPlaying) Object.Destroy(follow);
                else Object.DestroyImmediate(follow);
            }

            if (!_hasPreWorldDisplayState || _preWorldDisplayState.Camera != camera) return;

            camera.clearFlags = _preWorldDisplayState.ClearFlags;
            camera.backgroundColor = _preWorldDisplayState.BackgroundColor;
            camera.cullingMask = _preWorldDisplayState.CullingMask;

            _hasPreWorldDisplayState = false;
            _preWorldDisplayState = default;
        }

        /// <summary>
        ///     Stops any OTHER enabled camera that would render the whole world, so the frame is not submitted twice.
        /// </summary>
        /// <remarks>
        ///     WHY THIS EXISTS. Measured on a development build at 1920x1080 with the frame cap lifted: the shipped
        ///     world renders from TWO enabled cameras at the same pose - <c>PersistentDisplayCamera</c>
        ///     (DontDestroyOnLoad, the one adopted here) and <c>Main Camera</c> (authored in the World scene under an
        ///     <c>[ENVIRONMENT]</c> root). Both carry <c>cullingMask = ~0</c>, so the whole scene is submitted twice
        ///     every frame, and because both sit at the same position with the same fov the second pass draws the
        ///     same picture over the first - which is why this survived unnoticed for so long.
        ///     Zeroing either camera's culling mask moved the frame from 27.9 ms to 18.8 ms, gpuMs 22.7 -> 12.6,
        ///     main-thread present-wait 9.8 -> 5.0, and 716 -> 1067 frames in the same 20 s, while
        ///     <c>renderVisibility</c> stayed at ~611 visible renderers. The saving is therefore a duplicate
        ///     submission, not a world that stopped being drawn - and a player screenshot with one camera confirms
        ///     the world still renders complete.
        ///
        ///     WHY cullingMask ~0 AND NOT THE TAG. Both cameras are tagged <c>MainCamera</c>, which also makes
        ///     <c>Camera.main</c> ambiguous between them, so retiring the extra one fixes that as a side effect.
        ///     The tag is not the criterion though: the COST is "renders every layer to the screen", and a camera
        ///     that draws only UI or only a minimap is a different thing that must be left alone. Requiring
        ///     <c>~0</c> excludes those; requiring no <c>targetTexture</c> excludes the UMA and portrait preview
        ///     cameras; and an already-disabled camera is skipped, which is what makes this idempotent and safe to
        ///     call on every control swap.
        /// </remarks>
        private static void RetireDuplicateWorldCameras(Camera adopted)
        {
            var cameras = Object.FindObjectsByType<Camera>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            for (var i = 0; i < cameras.Length; i++)
            {
                var candidate = cameras[i];
                if (candidate == null || candidate == adopted) continue;
                if (!candidate.enabled) continue;
                if (!candidate.gameObject.activeInHierarchy) continue;
                if (candidate.targetTexture != null) continue;
                if (candidate.cullingMask != ~0) continue;

                candidate.enabled = false;
                LogDiag(
                    $"Retired duplicate world camera '{candidate.name}' (scene='{candidate.gameObject.scene.name}', " +
                    $"root='{candidate.transform.root.name}') - it was rendering the whole world a second time.",
                    candidate);
            }
        }

        [System.Diagnostics.Conditional("UNITY_EDITOR")]
        [System.Diagnostics.Conditional("DEVELOPMENT_BUILD")]
        private static void LogDiag(string message, Object context = null)
        {
            Debug.Log($"[PlayerSpawnWiringService] {message}", context);
        }
    }
}