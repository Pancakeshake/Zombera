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
        /// </summary>
        public static List<string> Evaluate(
            bool controllerExists,
            bool maskExists,
            IReadOnlyList<string> layerNames,
            IReadOnlyList<FirearmAnimatorParameter> parameters,
            bool maskAssigned)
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
            EvaluateLayer(layerNames, bindings, maskAssigned, problems);
            EvaluateParameters(bindings, problems);
            Cap(problems);
            return problems;
        }

        private static void EvaluateLayer(
            IReadOnlyList<string> layerNames,
            FirearmAnimatorBindings bindings,
            bool maskAssigned,
            List<string> problems)
        {
            if (!bindings.HasLayer)
            {
                problems.Add("layer '" + LayerName + "' is missing from Player_Default.controller" +
                             DescribeLayers(layerNames));
                return;
            }

            var last = layerNames != null && layerNames.Count > 0 ? layerNames.Count - 1 : -1;
            if (bindings.LayerIndex != last)
            {
                problems.Add("layer '" + LayerName + "' is present at index " + bindings.LayerIndex +
                             " of " + (last + 1) + " but is not last (index " + last + " is last)");
            }

            if (!maskAssigned)
            {
                problems.Add("layer '" + LayerName + "' has no mask assigned (expected UpperBodyFirearm)");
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
