// Pure decision layer for the firearm upper-body animator gate.
//
// Assets/02_Shared/Animations/ is gitignored, so a fresh clone has no Player_Default.controller and
// no UpperBodyFirearm.mask. Guns then fire with idle arms and no error, which is the P3a gap. This
// type decides what the measured animator facts MEAN; FirearmLayerBuildCheck only reads the assets
// and formats the failure.
//
// Unity-free on purpose (it uses the already-Unity-free FirearmAnimatorBindings), so the offline
// NUnitLite suite links this file directly.
using System;
using System.Collections.Generic;
using Zombera.Combat.Firearms;

namespace Zombera.Editor
{
    /// <summary>
    ///     UnityEngine.AvatarMaskBodyPart numbering, mirrored here as named constants so this file
    ///     takes no UnityEngine dependency. FirearmLayerBuildCheck maps the real enum onto these.
    /// </summary>
    public static class AvatarMaskBodyParts
    {
        public const int Root = 0;
        public const int Body = 1;
        public const int Head = 2;
        public const int LeftLeg = 3;
        public const int RightLeg = 4;
        public const int LeftArm = 5;
        public const int RightArm = 6;
        public const int LeftFingers = 7;
        public const int RightFingers = 8;
        public const int LeftFootIk = 9;
        public const int RightFootIk = 10;
        public const int LeftHandIk = 11;
        public const int RightHandIk = 12;
        public const int LastBodyPart = 13;

        /// <summary>The enum member name, for a problem line a human has to act on.</summary>
        public static string Name(int bodyPart)
        {
            switch (bodyPart)
            {
                case Root: return "Root";
                case Body: return "Body";
                case Head: return "Head";
                case LeftLeg: return "LeftLeg";
                case RightLeg: return "RightLeg";
                case LeftArm: return "LeftArm";
                case RightArm: return "RightArm";
                case LeftFingers: return "LeftFingers";
                case RightFingers: return "RightFingers";
                case LeftFootIk: return "LeftFootIK";
                case RightFootIk: return "RightFootIK";
                case LeftHandIk: return "LeftHandIK";
                case RightHandIk: return "RightHandIK";
                default: return "BodyPart" + bodyPart;
            }
        }
    }

    /// <summary>
    ///     Measured AvatarMask facts for ONE layer that follows 'Firearm'. A null fact (the caller
    ///     supplied none) is treated as "no mask", never as a pass.
    /// </summary>
    public readonly struct FirearmLayerMaskFacts
    {
        public FirearmLayerMaskFacts(
            string name, bool hasMask, int[] activeBodyParts, int activeTransformPathCount)
        {
            Name = name ?? string.Empty;
            HasMask = hasMask;
            ActiveBodyParts = activeBodyParts ?? Array.Empty<int>();
            ActiveTransformPathCount = activeTransformPathCount < 0 ? 0 : activeTransformPathCount;
        }

        public string Name { get; }
        public bool HasMask { get; }

        /// <summary>Every active humanoid body part, using AvatarMaskBodyParts numbering.</summary>
        public int[] ActiveBodyParts { get; }

        public int ActiveTransformPathCount { get; }
    }

    public static class FirearmLayerCheck
    {
        public const string ControllerPath = "Assets/02_Shared/Animations/Players/Player_Default.controller";
        public const string MaskPath = "Assets/02_Shared/Animations/Players/UpperBodyFirearm.mask";
        public const string LayerName = "Firearm";
        public const string ReadmePath = "AgentScripts/Weapons/README-firearm-layer.md";
        public const string SkipEnvironmentVariable = "ZOMBERA_SKIP_FIREARM_LAYER_CHECK";
        public const int MaxReportedProblems = 20;

        public const string FixInstruction =
            "fix: following " + ReadmePath + ", restore Player_Default.controller and " +
            "UpperBodyFirearm.mask under Assets/02_Shared/Animations/Players/ and add the 'Firearm' " +
            "layer (mask UpperBodyFirearm; params FirearmHoldStyle Int, FirearmAiming Bool, " +
            "FirearmFire Trigger, FirearmReload Trigger), then build again.";

        public static readonly FirearmAnimatorNames Names = new FirearmAnimatorNames(
            LayerName, "FirearmHoldStyle", "FirearmAiming", "FirearmFire", "FirearmReload");

        /// <summary>Set to "1" to build anyway; the build check logs one warning instead of failing.</summary>
        public static bool IsSkipped(string value)
        {
            return string.Equals(value, "1", StringComparison.Ordinal);
        }

        /// <summary>
        ///     Which path may run the one-shot play check. EnteredPlayMode is a one-shot edge raised
        ///     inside the play-mode domain reload, so it can fire before the check has subscribed; the
        ///     static-constructor path covers "play is already up". A report already made this play
        ///     session defeats both, and neither path may load assets outside play mode.
        /// </summary>
        public static bool ShouldRunPlayCheck(
            bool enteredPlayModeEdge, bool alreadyPlaying, bool alreadyReported)
        {
            if (alreadyReported) { return false; }
            return enteredPlayModeEdge || alreadyPlaying;
        }

        /// <summary>
        ///     One problem line per finding; empty means the layer is usable. <paramref name="layerNames" />
        ///     and <paramref name="parameters" /> are null when the controller itself could not be read.
        ///     <paramref name="layersAfterFirearm" /> holds one measured mask fact per layer that follows
        ///     the 'Firearm' layer, in controller order; a missing fact counts as "no mask".
        /// </summary>
        public static List<string> Evaluate(
            bool controllerExists,
            bool maskExists,
            IReadOnlyList<string> layerNames,
            IReadOnlyList<FirearmAnimatorParameter> parameters,
            bool maskAssigned,
            IReadOnlyList<FirearmLayerMaskFacts> layersAfterFirearm = null)
        {
            var problems = new List<string>(8);
            if (!controllerExists)
            {
                problems.Add("controller is missing: " + ControllerPath);
                Cap(problems);
                return problems;
            }

            if (!maskExists) { problems.Add("mask is missing: " + MaskPath); }

            var bindings = FirearmAnimatorBindings.Resolve(parameters, layerNames, Names);
            EvaluateLayer(layerNames, bindings, maskAssigned, layersAfterFirearm, problems);
            EvaluateParameters(bindings, problems);
            Cap(problems);
            return problems;
        }

        private static void EvaluateLayer(
            IReadOnlyList<string> layerNames,
            FirearmAnimatorBindings bindings,
            bool maskAssigned,
            IReadOnlyList<FirearmLayerMaskFacts> layersAfterFirearm,
            List<string> problems)
        {
            if (!bindings.HasLayer)
            {
                problems.Add("layer '" + LayerName + "' is missing from Player_Default.controller" +
                             DescribeLayers(layerNames));
                return;
            }

            if (!maskAssigned)
            {
                problems.Add("layer '" + LayerName + "' has no mask assigned (expected UpperBodyFirearm)");
            }

            EvaluateLayersAfterFirearm(layerNames, bindings.LayerIndex, layersAfterFirearm, problems);
        }

        /// <summary>
        ///     Only a finger-only layer may follow 'Firearm': a mask, body parts that are a non-empty
        ///     subset of {LeftFingers (7), RightFingers (8)}, and no active transform paths. Everything
        ///     else keeps the old "is present at index N of M but is not last" shape, now with the reason.
        /// </summary>
        private static void EvaluateLayersAfterFirearm(
            IReadOnlyList<string> layerNames,
            int firearmIndex,
            IReadOnlyList<FirearmLayerMaskFacts> facts,
            List<string> problems)
        {
            for (var index = firearmIndex + 1; index < layerNames.Count; index++)
            {
                var reasons = DescribeNotFingerOnly(FactAt(facts, index - firearmIndex - 1));
                if (reasons == null) { continue; }
                problems.Add("layer '" + layerNames[index] + "' is present at index " + index +
                             " of " + layerNames.Count + " but is not last (index " +
                             (layerNames.Count - 1) + " is last); " + reasons);
            }
        }

        private static FirearmLayerMaskFacts? FactAt(
            IReadOnlyList<FirearmLayerMaskFacts> facts, int index)
        {
            if (facts == null || index < 0 || index >= facts.Count) { return null; }
            return facts[index];
        }

        private static string DescribeNotFingerOnly(FirearmLayerMaskFacts? fact)
        {
            if (!fact.HasValue || !fact.Value.HasMask) { return "it has no mask assigned"; }

            var reasons = new List<string>(2);
            AddBodyPartReason(fact.Value.ActiveBodyParts, reasons);
            if (fact.Value.ActiveTransformPathCount > 0)
            {
                reasons.Add("it has " + fact.Value.ActiveTransformPathCount +
                            " active transform path(s) (finger-only layers must have 0)");
            }
            return reasons.Count == 0 ? null : string.Join("; ", reasons.ToArray());
        }

        private static void AddBodyPartReason(int[] bodyParts, List<string> reasons)
        {
            var offenders = new List<string>(2);
            var fingerParts = 0;
            for (var i = 0; i < bodyParts.Length; i++)
            {
                var part = bodyParts[i];
                if (part == AvatarMaskBodyParts.LeftFingers || part == AvatarMaskBodyParts.RightFingers)
                {
                    fingerParts++;
                    continue;
                }
                offenders.Add(AvatarMaskBodyParts.Name(part) + " (" + part + ")");
            }

            if (offenders.Count > 0)
            {
                reasons.Add("body part(s) " + string.Join(", ", offenders.ToArray()) +
                            " are active (only LeftFingers (7) and RightFingers (8) may follow 'Firearm')");
            }
            else if (fingerParts == 0)
            {
                reasons.Add("its mask enables no body parts (only LeftFingers (7) and RightFingers (8) " +
                            "may follow 'Firearm')");
            }
        }

        private static void EvaluateParameters(FirearmAnimatorBindings bindings, List<string> problems)
        {
            if (!bindings.HasHoldStyle) { problems.Add(Missing("FirearmHoldStyle", "Int")); }
            if (!bindings.HasAiming) { problems.Add(Missing("FirearmAiming", "Bool")); }
            if (!bindings.HasFire) { problems.Add(Missing("FirearmFire", "Trigger")); }
            if (!bindings.HasReload) { problems.Add(Missing("FirearmReload", "Trigger")); }
        }

        private static string Missing(string name, string type)
        {
            return "parameter '" + name + "' (" + type + ") is missing";
        }

        private static string DescribeLayers(IReadOnlyList<string> layerNames)
        {
            if (layerNames == null || layerNames.Count == 0) { return " (the controller has no layers)"; }
            var names = string.Empty;
            for (var i = 0; i < layerNames.Count; i++)
            {
                if (i > 0) { names += ", "; }
                names += layerNames[i];
            }
            return " (layers: " + names + ")";
        }

        private static void Cap(List<string> problems)
        {
            if (problems.Count <= MaxReportedProblems) { return; }
            var hidden = problems.Count - MaxReportedProblems;
            problems.RemoveRange(MaxReportedProblems, hidden);
            problems.Add("... and " + hidden + " more");
        }
    }
}
