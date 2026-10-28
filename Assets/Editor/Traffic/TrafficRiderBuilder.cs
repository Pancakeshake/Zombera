using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using Zombera.Editor.Crowd;
using Zombera.World.Crowd;

namespace Zombera.Editor.Traffic
{
    /// <summary>
    ///     Builds the traffic rider assets: a looping copy of the best seated idle clip and a one-state
    ///     Humanoid controller with an IK pass, then stores that controller on the civilian crowd catalog
    ///     as <c>_riderController</c>. Idempotent — re-running keeps the same asset GUIDs and rewrites the
    ///     catalog reference.
    /// </summary>
    public static class TrafficRiderBuilder
    {
        public const string ClipsFolder = "Assets/02_Shared/Animations/Civilians";
        public const string RiderClipPath = ClipsFolder + "/Rider_Sit_Idle.anim";
        public const string ControllerPath = ClipsFolder + "/Traffic_Rider.controller";

        /// <summary>The one long, non-transition seated idle the research recommends.</summary>
        public const string SourceClipPath =
            "Assets/02_Shared/Animations/Animation Packs/ExtractedClips/Idle/Animation_Chair_Sit_Idle_M.anim";

        private const string StateName = "RiderSitIdle";
        private const string RiderControllerProperty = "_riderController";

        [MenuItem("Tools/World/Traffic/Build Bike Rider Rig")]
        public static void BuildFromMenu()
        {
            Debug.Log(Build());
        }

        /// <summary>
        ///     Copies the seated clip (loop on), builds the controller and writes its reference into the
        ///     Resources crowd catalog. Returns a one-line summary for a run_script caller.
        /// </summary>
        public static string Build()
        {
            EnsureFolder(ClipsFolder);

            var clip = CopyLoopingClip();
            if (clip == null)
            {
                var missing = "[TrafficRiderBuilder] missing source clip: " + SourceClipPath;
                Debug.LogWarning(missing);
                return missing;
            }

            var controller = BuildController(clip);
            var catalog = AssetDatabase.LoadAssetAtPath<CivilianCrowdCatalog>(
                CivilianCrowdCatalogBuilder.CatalogPath);
            if (catalog == null)
            {
                var missingCatalog = "[TrafficRiderBuilder] catalog missing: " +
                                     CivilianCrowdCatalogBuilder.CatalogPath;
                Debug.LogWarning(missingCatalog);
                return missingCatalog;
            }

            if (!TryWriteRiderController(catalog, controller))
            {
                var missingField = "[TrafficRiderBuilder] catalog has no " + RiderControllerProperty + " field.";
                Debug.LogWarning(missingField);
                return missingField;
            }

            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();

            var summary = $"[TrafficRiderBuilder] clip={RiderClipPath} controller={ControllerPath} " +
                          $"catalog={CivilianCrowdCatalogBuilder.CatalogPath}";
            Debug.Log(summary);
            return summary;
        }

        /// <summary>Copies the source clip once (if absent) and forces its serialized loop-time flag.</summary>
        private static AnimationClip CopyLoopingClip()
        {
            var source = AssetDatabase.LoadAssetAtPath<AnimationClip>(SourceClipPath);
            if (source == null) return null;

            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(RiderClipPath);
            if (clip == null)
            {
                if (!AssetDatabase.CopyAsset(SourceClipPath, RiderClipPath)) return null;
                clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(RiderClipPath);
            }

            if (clip == null) return null;
            MakeLooping(clip);
            return clip;
        }

        private static void MakeLooping(AnimationClip clip)
        {
            clip.wrapMode = WrapMode.Loop;

            var serialized = new SerializedObject(clip);
            var settings = serialized.FindProperty("m_AnimationClipSettings");
            var loopTime = settings?.FindPropertyRelative("m_LoopTime");
            if (loopTime != null)
            {
                loopTime.boolValue = true;
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }

            EditorUtility.SetDirty(clip);
        }

        /// <summary>Creates the controller once, or clears and rebuilds it in place to preserve its GUID.</summary>
        private static AnimatorController BuildController(AnimationClip clip)
        {
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            if (controller == null) controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            ClearController(controller);

            EnableIkPass(controller);
            var machine = controller.layers[0].stateMachine;
            var state = machine.AddState(StateName);
            state.motion = clip;
            machine.defaultState = state;

            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();
            return controller;
        }

        /// <summary>The rider pose is written by OnAnimatorIK, so the base layer must evaluate an IK pass.</summary>
        private static void EnableIkPass(AnimatorController controller)
        {
            var layers = controller.layers;
            if (layers == null || layers.Length == 0) return;
            layers[0].iKPass = true;
            controller.layers = layers;
        }

        private static void ClearController(AnimatorController controller)
        {
            var machine = controller.layers[0].stateMachine;
            var states = machine.states;
            for (var i = states.Length - 1; i >= 0; i--) machine.RemoveState(states[i].state);
            while (controller.parameters.Length > 0) controller.RemoveParameter(0);
        }

        /// <summary>Writes the catalog's private <c>_riderController</c> field without changing its API.</summary>
        private static bool TryWriteRiderController(CivilianCrowdCatalog catalog, RuntimeAnimatorController controller)
        {
            var serialized = new SerializedObject(catalog);
            var property = serialized.FindProperty(RiderControllerProperty);
            if (property == null) return false;

            property.objectReferenceValue = controller;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            return true;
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
