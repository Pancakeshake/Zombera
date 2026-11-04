// FirearmLayerBuildCheck.cs
// Build gate + one-shot play-start check for the firearm upper-body animator layer.
//
// WHY. Assets/02_Shared/Animations/ is gitignored (.gitignore:118), so a fresh clone has no
// Player_Default.controller and no UpperBodyFirearm.mask, and no 'Firearm' layer. Guns then fire with
// idle arms and NO error - that silent failure is the P3a bug. This gate names the problem and the fix.
//
// SHAPE. Same as NavMeshTileCacheBuildCheck: an IPreprocessBuildWithReport that collects every
// problem, names them, and throws ONE BuildFailedException ending with the exact fix to run. The
// decision is NOT here: FirearmLayerCheck (namespace Zombera.Editor, no UnityEngine/UnityEditor)
// decides what the measured facts mean and runs under the offline NUnitLite host. The 'Firearm' layer
// no longer has to be last: layers after it are measured here and allowed only when they are
// finger-only (a humanoid mask with only LeftFingers/RightFingers and no transform paths).
//
// READ-ONLY. Nothing here writes an asset, creates a layer or saves anything. Assets are loaded only
// when the build starts, or once when the play-start check actually runs in play mode - never on a
// domain reload outside play.
//
// WHY THIS ASSEMBLY. Assets/Editor/FirearmLayerBuildCheck.cs is covered by
// Assets/Editor/Zombera.Editor.asmdef, whose includePlatforms is ["Editor"] and which already
// references Zombera.Gameplay (the owner of FirearmAnimatorBindings). No new assembly or reference.
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using Zombera.Combat.Firearms;

namespace Zombera.Editor
{
    /// <summary>Preprocess gate over the firearm animator layer and its four trigger/state parameters.</summary>
    public sealed class FirearmLayerBuildCheck : IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            if (FirearmLayerCheck.IsSkipped(
                    System.Environment.GetEnvironmentVariable(FirearmLayerCheck.SkipEnvironmentVariable)))
            {
                Debug.LogWarning("[FirearmLayerBuildCheck] skipped because " +
                                 FirearmLayerCheck.SkipEnvironmentVariable +
                                 "=1; the build may ship guns that fire with idle arms.");
                return;
            }

            List<string> problems;
            string warning;
            try
            {
                problems = RunCheck(out warning);
            }
            catch (Exception exception)
            {
                // A gate must not let an I/O/import failure read as "nothing to report".
                throw new BuildFailedException(
                    "[FirearmLayerBuildCheck] could not inspect the firearm animator layer (" +
                    exception.GetType().Name + ": " + exception.Message + "). " +
                    FirearmLayerCheck.FixInstruction);
            }

            if (!string.IsNullOrEmpty(warning)) { Debug.LogWarning(warning); }
            if (problems.Count == 0) { return; }

            throw new BuildFailedException(BuildMessage(problems));
        }

        /// <summary>
        ///     Reads the controller and the mask read-only and returns the problems (empty = pass).
        ///     The signature mirrors NavMeshTileCacheBuildCheck.RunCheck so an offline probe can call it.
        /// </summary>
        internal static List<string> RunCheck(out string warning)
        {
            warning = null;
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(FirearmLayerCheck.ControllerPath);
            var mask = AssetDatabase.LoadAssetAtPath<AvatarMask>(FirearmLayerCheck.MaskPath);
            if (controller == null)
            {
                return FirearmLayerCheck.Evaluate(
                    false, mask != null, null, null, false);
            }

            var layers = controller.layers;
            var layerNames = new List<string>(layers.Length);
            var maskAssigned = false;
            var firearmIndex = -1;
            for (var i = 0; i < layers.Length; i++)
            {
                layerNames.Add(layers[i].name);
                if (string.Equals(layers[i].name, FirearmLayerCheck.LayerName, StringComparison.Ordinal))
                {
                    maskAssigned = layers[i].avatarMask != null;
                    firearmIndex = i;
                }
            }

            var layersAfterFirearm = new List<FirearmLayerMaskFacts>(layers.Length);
            for (var i = firearmIndex + 1; i < layers.Length; i++)
            {
                layersAfterFirearm.Add(ReadMaskFacts(layers[i]));
            }

            var parameters = new List<FirearmAnimatorParameter>(controller.parameters.Length);
            var raw = controller.parameters;
            for (var i = 0; i < raw.Length; i++)
            {
                parameters.Add(new FirearmAnimatorParameter(raw[i].name, ToKind(raw[i].type)));
            }

            if (mask == null && maskAssigned)
            {
                warning = "[FirearmLayerBuildCheck] the 'Firearm' layer points at an AvatarMask that is " +
                          "not importable at " + FirearmLayerCheck.MaskPath +
                          "; treating the mask as missing.";
            }

            return FirearmLayerCheck.Evaluate(
                true, mask != null, layerNames, parameters, maskAssigned, layersAfterFirearm);
        }

        /// <summary>
        ///     Measures one layer's AvatarMask for the pure check: has a mask, every active humanoid body
        ///     part below LastBodyPart, and how many transform paths are active. Read-only.
        /// </summary>
        private static FirearmLayerMaskFacts ReadMaskFacts(AnimatorControllerLayer layer)
        {
            var mask = layer.avatarMask;
            if (mask == null)
            {
                return new FirearmLayerMaskFacts(layer.name, false, Array.Empty<int>(), 0);
            }

            var activeParts = new List<int>(4);
            for (var part = 0; part < AvatarMaskBodyParts.LastBodyPart; part++)
            {
                if (mask.GetHumanoidBodyPartActive((AvatarMaskBodyPart)part)) { activeParts.Add(part); }
            }

            var activeTransformPaths = 0;
            for (var i = 0; i < mask.transformCount; i++)
            {
                if (mask.GetTransformActive(i)) { activeTransformPaths++; }
            }

            return new FirearmLayerMaskFacts(layer.name, true, activeParts.ToArray(), activeTransformPaths);
        }

        private static FirearmAnimatorParameterType ToKind(AnimatorControllerParameterType type)
        {
            switch (type)
            {
                case AnimatorControllerParameterType.Int: return FirearmAnimatorParameterType.Int;
                case AnimatorControllerParameterType.Bool: return FirearmAnimatorParameterType.Bool;
                case AnimatorControllerParameterType.Trigger: return FirearmAnimatorParameterType.Trigger;
                default: return FirearmAnimatorParameterType.Other;
            }
        }

        /// <summary>The failure text: every named problem (already capped) plus the exact fix to run.</summary>
        internal static string BuildMessage(List<string> problems)
        {
            var message = new StringBuilder(1024);
            message.AppendLine(
                "[FirearmLayerBuildCheck] the firearm upper-body animation layer is not usable - " +
                "Assets/02_Shared/Animations/ is gitignored, so a fresh clone is missing " +
                "Player_Default.controller and/or UpperBodyFirearm.mask (or the 'Firearm' layer and its " +
                "parameters), and guns then fire with idle arms and no error:");
            for (var i = 0; i < problems.Count; i++) { message.AppendLine("  " + problems[i]); }
            message.Append(FirearmLayerCheck.FixInstruction);
            return message.ToString();
        }
    }

    /// <summary>
    ///     Play-start half of the gate. Logs ONE line, once per play session, and never blocks play.
    ///     EnteredPlayMode is a one-shot edge raised inside the play-mode domain reload, so it can fire
    ///     before this constructor has subscribed; when the constructor instead sees
    ///     EditorApplication.isPlaying, it schedules the same one-shot check on the next editor tick.
    ///     Assets are loaded only when that check actually runs in play mode - never on a domain reload
    ///     outside play.
    /// </summary>
    [InitializeOnLoad]
    internal static class FirearmLayerPlayCheck
    {
        private const string ReportedKey = "Zombera.FirearmLayerPlayCheck.Reported";

        static FirearmLayerPlayCheck()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;

            if (!EditorApplication.isPlaying)
            {
                // An editor or pre-play reload starts a fresh play session.
                SessionState.EraseBool(ReportedKey);
                return;
            }

            if (FirearmLayerCheck.ShouldRunPlayCheck(false, true, Reported))
            {
                EditorApplication.delayCall += RunOnce;
            }
        }

        /// <summary>Survives a mid-play domain reload, so one play session can never report twice.</summary>
        private static bool Reported
        {
            get => SessionState.GetBool(ReportedKey, false);
            set => SessionState.SetBool(ReportedKey, value);
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredEditMode)
            {
                SessionState.EraseBool(ReportedKey);
                return;
            }

            if (FirearmLayerCheck.ShouldRunPlayCheck(
                    state == PlayModeStateChange.EnteredPlayMode, EditorApplication.isPlaying, Reported))
            {
                RunOnce();
            }
        }

        private static void RunOnce()
        {
            // A delayCall can land after play has ended; never load assets outside play mode.
            if (!FirearmLayerCheck.ShouldRunPlayCheck(false, EditorApplication.isPlaying, Reported)) { return; }
            Reported = true;

            try
            {
                string warning;
                var problems = FirearmLayerBuildCheck.RunCheck(out warning);
                if (!string.IsNullOrEmpty(warning)) { Debug.LogWarning(warning); }
                if (problems.Count == 0)
                {
                    Debug.Log("[FirearmLayerPlayCheck] ok: layer, mask and params present");
                    return;
                }

                Debug.LogError(
                    "[FirearmLayerPlayCheck] " + problems[0] +
                    (problems.Count > 1 ? " (+" + (problems.Count - 1) + " more)" : string.Empty) +
                    ". Play continues; the arms keep the base-layer pose. " + FirearmLayerCheck.FixInstruction);
            }
            catch (Exception exception)
            {
                Debug.LogError("[FirearmLayerPlayCheck] could not inspect the firearm layer (" +
                               exception.GetType().Name + ": " + exception.Message + "). Play continues. " +
                               FirearmLayerCheck.FixInstruction);
            }
        }
    }
}
#endif
