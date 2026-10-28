using System;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using Zombera.World.Crowd;
using Object = UnityEngine.Object;

namespace Zombera.Editor.Crowd
{
    /// <summary>
    ///     Builds the civilian-only locomotion controller and measures how fast each clip actually covers
    ///     ground, so the runtime can play a walk at walking speed instead of a jog cycle at 1.4 m/s.
    /// </summary>
    /// <remarks>
    ///     The clips are COPIES of the shared ExtractedClips sources: the originals are reference content
    ///     used by other systems, so this builder never changes their loop flags. It is idempotent — running
    ///     it again refreshes the copies, rebuilds the controller in place (same GUID) and rewrites the
    ///     catalog fields. Callable from the menu or from <c>unity command run_script --entry</c>.
    /// </remarks>
    public static class CivilianLocomotionBuilder
    {
        public const string ClipsFolder = "Assets/02_Shared/Animations/Civilians";
        public const string ControllerPath = ClipsFolder + "/Civilian_Locomotion.controller";
        public const string WalkClipPath = ClipsFolder + "/Animation_Walking.anim";
        public const string RunClipPath = ClipsFolder + "/Animation_Running.anim";
        public const string IdleClipPath = ClipsFolder + "/Animation_Idle.anim";

        /// <summary>The copy produced by the previous walk source; deleted on rebuild so nothing keeps using it.</summary>
        public const string LegacyWalkClipPath = ClipsFolder + "/Animation_Casual_Walk.anim";

        private const string ExtractedClipsFolder =
            "Assets/02_Shared/Animations/Animation Packs/ExtractedClips";

        // One place to change the three source clips. Their ground speed is measured, never assumed.
        public const string WalkSourcePath = ExtractedClipsFolder + "/Walk/Animation_Walking.anim";
        public const string RunSourcePath = ExtractedClipsFolder + "/Jog/Animation_Running.anim";
        public const string IdleSourcePath = ExtractedClipsFolder + "/Idle/Animation_Idle.anim";

        // Bands that keep AnimSpeed near 1x: civilians walk 1.2-1.5 m/s and flee at 3.0-3.8 m/s.
        private const float MinimumWalkClipSpeedMetersPerSecond = 1.0f;
        private const float MaximumWalkClipSpeedMetersPerSecond = 1.8f;
        private const float MinimumRunClipSpeedMetersPerSecond = 2.2f;
        private const float MaximumRunClipSpeedMetersPerSecond = 4.5f;

        private const string GaitParameter = "Gait";
        private const string AnimSpeedParameter = "AnimSpeed";
        private const float TransitionSeconds = 0.2f;
        private const int ProbeSteps = 60;
        private const float ProbeOffsetMeters = 500f;
        private const float ProbeContactToleranceMeters = 0.03f;
        private const float MinimumPlausibleClipSpeed = 0.2f;
        private const float MaximumPlausibleClipSpeed = 8f;

        [MenuItem("Tools/World/Crowd/Build Civilian Locomotion")]
        public static void BuildFromMenu()
        {
            Build();
        }

        /// <summary>
        ///     Copies the three clips, builds the controller, measures the walk/run clips and writes
        ///     everything into the crowd catalog. Returns a one-line summary for a run_script caller.
        /// </summary>
        public static string Build()
        {
            EnsureFolder(ClipsFolder);
            DeleteLegacyWalkClip();

            var walkClip = CopyClip(WalkSourcePath, WalkClipPath);
            var runClip = CopyClip(RunSourcePath, RunClipPath);
            var idleClip = CopyClip(IdleSourcePath, IdleClipPath);
            if (walkClip == null || runClip == null || idleClip == null)
            {
                var missing = MissingClipSummary(walkClip, runClip, idleClip);
                Debug.LogWarning("[CivilianLocomotionBuilder] " + missing);
                return missing;
            }

            var controller = BuildController(idleClip, walkClip, runClip);
            var probePrefab = FindProbePrefab();
            var walkSpeed = MeasureOrFallback(probePrefab, walkClip, "walk",
                CivilianLocomotion.FallbackWalkClipSpeedMetersPerSecond,
                MinimumWalkClipSpeedMetersPerSecond, MaximumWalkClipSpeedMetersPerSecond, out var walkStatus);
            var runSpeed = MeasureOrFallback(probePrefab, runClip, "run",
                CivilianLocomotion.FallbackRunClipSpeedMetersPerSecond,
                MinimumRunClipSpeedMetersPerSecond, MaximumRunClipSpeedMetersPerSecond, out var runStatus);

            var catalog = LoadOrCreateCatalog();
            if (catalog == null)
            {
                const string missingCatalog = "catalog missing and could not be created at " +
                                              CivilianCrowdCatalogBuilder.CatalogPath;
                Debug.LogWarning("[CivilianLocomotionBuilder] " + missingCatalog);
                return missingCatalog;
            }

            catalog.SetCivilianLocomotion(controller, walkSpeed, runSpeed);
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();

            var summary = $"[CivilianLocomotionBuilder] walk={walkSpeed:F2} m/s ({walkStatus}) " +
                          $"run={runSpeed:F2} m/s ({runStatus}) controller={ControllerPath}";
            Debug.Log(summary);
            return summary;
        }

        /// <summary>Removes the previous walk copy (builder output) so the controller cannot keep referencing it.</summary>
        private static void DeleteLegacyWalkClip()
        {
            if (AssetDatabase.LoadAssetAtPath<AnimationClip>(LegacyWalkClipPath) == null) return;
            AssetDatabase.DeleteAsset(LegacyWalkClipPath);
            Debug.Log("[CivilianLocomotionBuilder] deleted stale walk copy " + LegacyWalkClipPath);
        }

        private static string MissingClipSummary(AnimationClip walk, AnimationClip run, AnimationClip idle)
        {
            return "missing source clip(s): walk=" + (walk != null) + " run=" + (run != null) +
                   " idle=" + (idle != null) + " under " + ExtractedClipsFolder;
        }

        /// <summary>Copies the source clip once and makes the copy loop, leaving the shared source untouched.</summary>
        private static AnimationClip CopyClip(string sourcePath, string destinationPath)
        {
            var source = AssetDatabase.LoadAssetAtPath<AnimationClip>(sourcePath);
            if (source == null) return null;

            var existing = AssetDatabase.LoadAssetAtPath<AnimationClip>(destinationPath);
            if (existing == null)
            {
                AssetDatabase.DeleteAsset(destinationPath);
                if (!AssetDatabase.CopyAsset(sourcePath, destinationPath)) return null;
                existing = AssetDatabase.LoadAssetAtPath<AnimationClip>(destinationPath);
            }

            if (existing == null) return null;
            MakeLooping(existing);
            return existing;
        }

        private static void MakeLooping(AnimationClip clip)
        {
            clip.wrapMode = WrapMode.Loop;

            var serialized = new SerializedObject(clip);
            var settings = serialized.FindProperty("m_AnimationClipSettings");
            var loopTime = settings?.FindPropertyRelative("m_LoopTime");
            if (loopTime == null)
            {
                EditorUtility.SetDirty(clip);
                return;
            }

            loopTime.boolValue = true;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(clip);
        }

        /// <summary>Creates the controller once and refreshes it in place, preserving its asset GUID.</summary>
        private static AnimatorController BuildController(AnimationClip idle, AnimationClip walk, AnimationClip run)
        {
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            if (controller == null) controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            else ClearController(controller);

            controller.AddParameter(GaitParameter, AnimatorControllerParameterType.Int);
            controller.AddParameter(AnimSpeedParameter, AnimatorControllerParameterType.Float);

            var machine = controller.layers[0].stateMachine;
            var idleState = AddState(machine, "Idle", idle, false);
            var walkState = AddState(machine, "Walk", walk, true);
            var runState = AddState(machine, "Run", run, true);
            machine.defaultState = idleState;

            AddTransition(idleState, walkState, (int)CivilianGait.Walk);
            AddTransition(idleState, runState, (int)CivilianGait.Run);
            AddTransition(walkState, idleState, (int)CivilianGait.Idle);
            AddTransition(walkState, runState, (int)CivilianGait.Run);
            AddTransition(runState, idleState, (int)CivilianGait.Idle);
            AddTransition(runState, walkState, (int)CivilianGait.Walk);

            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();
            return controller;
        }

        private static void ClearController(AnimatorController controller)
        {
            var machine = controller.layers[0].stateMachine;
            var states = machine.states;
            for (var i = states.Length - 1; i >= 0; i--) machine.RemoveState(states[i].state);
            while (controller.parameters.Length > 0) controller.RemoveParameter(0);
        }

        private static AnimatorState AddState(AnimatorStateMachine machine, string name, AnimationClip clip,
            bool useSpeedParameter)
        {
            var state = machine.AddState(name);
            state.motion = clip;
            if (!useSpeedParameter) return state;

            state.speedParameterActive = true;
            state.speedParameter = AnimSpeedParameter;
            return state;
        }

        private static void AddTransition(AnimatorState from, AnimatorState to, int gait)
        {
            var transition = from.AddTransition(to);
            transition.hasExitTime = false;
            transition.hasFixedDuration = true;
            transition.duration = TransitionSeconds;
            transition.AddCondition(AnimatorConditionMode.Equals, gait, GaitParameter);
        }

        /// <summary>
        ///     Measures one clip on a hidden catalog prefab at x = 500, then destroys the probe. Returns the
        ///     documented fallback (and says why in <paramref name="status" />) when the probe cannot run.
        ///     A measured speed outside <paramref name="minimumSpeed" />..<paramref name="maximumSpeed" />
        ///     is still written, but warns: the animator would clamp AnimSpeed and the feet would slide.
        /// </summary>
        private static float MeasureOrFallback(GameObject prefab, AnimationClip clip, string label,
            float fallback, float minimumSpeed, float maximumSpeed, out string status)
        {
            if (TryMeasureClipSpeed(prefab, clip, out var speed, out var error))
            {
                status = "measured";
                WarnIfOutsideExpectedBand(label, speed, minimumSpeed, maximumSpeed);
                return speed;
            }

            status = "fallback, " + error;
            Debug.LogWarning($"[CivilianLocomotionBuilder] {label} clip speed unmeasured ({error}); using {fallback:F2} m/s.");
            return fallback;
        }

        private static void WarnIfOutsideExpectedBand(string label, float speed, float minimumSpeed, float maximumSpeed)
        {
            if (speed >= minimumSpeed && speed <= maximumSpeed) return;

            Debug.LogWarning($"[CivilianLocomotionBuilder] {label} clip speed {speed:F2} m/s is outside the " +
                             $"{minimumSpeed:F2}-{maximumSpeed:F2} m/s band; AnimSpeed will clamp and the feet will slide.");
        }

        private static bool TryMeasureClipSpeed(GameObject prefab, AnimationClip clip, out float speed, out string error)
        {
            speed = 0f;
            error = null;
            if (prefab == null)
            {
                error = "no civilian prefab in the catalog";
                return false;
            }

            if (clip == null || clip.length <= 0.01f)
            {
                error = "clip missing or empty";
                return false;
            }

            GameObject probe = null;
            try
            {
                probe = Object.Instantiate(prefab, new Vector3(ProbeOffsetMeters, 0f, 0f), Quaternion.identity);
                probe.hideFlags = HideFlags.HideAndDontSave;

                var animator = probe.GetComponentInChildren<Animator>();
                if (animator == null)
                {
                    error = "prefab has no Animator";
                    return false;
                }

                var left = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
                var right = animator.GetBoneTransform(HumanBodyBones.RightFoot);
                if (left == null || right == null)
                {
                    error = "prefab has no humanoid foot bones";
                    return false;
                }

                animator.enabled = false;
                SampleFeet(probe, clip, left, right, out var leftFeet, out var rightFeet);
                var travel = SumPlantedTravel(leftFeet, rightFeet);
                speed = travel / clip.length;
                if (speed <= MinimumPlausibleClipSpeed || speed >= MaximumPlausibleClipSpeed)
                {
                    error = $"measured {speed:F2} m/s outside the plausible range";
                    return false;
                }

                return true;
            }
            catch (Exception exception)
            {
                error = exception.GetType().Name + ": " + exception.Message;
                return false;
            }
            finally
            {
                if (probe != null) Object.DestroyImmediate(probe);
            }
        }

        private static void SampleFeet(GameObject probe, AnimationClip clip, Transform left, Transform right,
            out Vector3[] leftFeet, out Vector3[] rightFeet)
        {
            leftFeet = new Vector3[ProbeSteps + 1];
            rightFeet = new Vector3[ProbeSteps + 1];
            for (var i = 0; i <= ProbeSteps; i++)
            {
                var time = clip.length * i / ProbeSteps;
                clip.SampleAnimation(probe, time);
                leftFeet[i] = left.position;
                rightFeet[i] = right.position;
            }
        }

        /// <summary>
        ///     Sums the horizontal travel of the planted foot while it stays the lower foot and stays within
        ///     its contact band. The two stance phases per loop add up to the ground the clip covers.
        /// </summary>
        private static float SumPlantedTravel(Vector3[] leftFeet, Vector3[] rightFeet)
        {
            FindRange(leftFeet, out var leftMin, out var leftSpan);
            FindRange(rightFeet, out var rightMin, out var rightSpan);

            var travel = 0f;
            for (var i = 1; i < leftFeet.Length; i++)
            {
                var useLeft = leftFeet[i].y <= rightFeet[i].y;
                var wasLeft = leftFeet[i - 1].y <= rightFeet[i - 1].y;
                if (useLeft != wasLeft) continue;

                var feet = useLeft ? leftFeet : rightFeet;
                var minimum = useLeft ? leftMin : rightMin;
                var tolerance = Mathf.Max(ProbeContactToleranceMeters, 0.08f * (useLeft ? leftSpan : rightSpan));
                if (feet[i].y > minimum + tolerance || feet[i - 1].y > minimum + tolerance) continue;

                travel += new Vector2(feet[i].x - feet[i - 1].x, feet[i].z - feet[i - 1].z).magnitude;
            }

            return travel;
        }

        private static void FindRange(Vector3[] feet, out float minimum, out float span)
        {
            minimum = float.MaxValue;
            var maximum = float.MinValue;
            for (var i = 0; i < feet.Length; i++)
            {
                if (feet[i].y < minimum) minimum = feet[i].y;
                if (feet[i].y > maximum) maximum = feet[i].y;
            }

            span = maximum - minimum;
        }

        private static GameObject FindProbePrefab()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<CivilianCrowdCatalog>(CivilianCrowdCatalogBuilder.CatalogPath);
            if (catalog != null && catalog.Count > 0) return catalog.PrefabAt(0);

            var folder = CivilianCrowdCatalogBuilder.CrowdPrefabFolder;
            if (!AssetDatabase.IsValidFolder(folder)) return null;

            var guids = AssetDatabase.FindAssets("t:Prefab", new[] { folder });
            for (var i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                var fileName = System.IO.Path.GetFileNameWithoutExtension(path);
                if (!fileName.StartsWith("Civilian_", StringComparison.Ordinal)) continue;
                return AssetDatabase.LoadAssetAtPath<GameObject>(path);
            }

            return null;
        }

        private static CivilianCrowdCatalog LoadOrCreateCatalog()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<CivilianCrowdCatalog>(CivilianCrowdCatalogBuilder.CatalogPath);
            if (catalog != null) return catalog;

            CivilianCrowdCatalogBuilder.Build();
            return AssetDatabase.LoadAssetAtPath<CivilianCrowdCatalog>(CivilianCrowdCatalogBuilder.CatalogPath);
        }

        private static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder)) return;

            var parent = System.IO.Path.GetDirectoryName(folder)?.Replace('\\', '/');
            var leaf = System.IO.Path.GetFileName(folder);
            if (string.IsNullOrEmpty(parent) || string.IsNullOrEmpty(leaf)) return;

            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, leaf);
        }
    }
}
