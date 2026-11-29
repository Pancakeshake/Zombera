#if UNITY_EDITOR
// PlayTestHarness.VfxAb - arms one play-test run with the in-world VFX GPU A/B driver: 1080p game view,
// forced storm so roads soak and water ripples, and VFX spawning on or off as the only difference between runs.
using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using Zombera.Core;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Editor.PlayTest
{
    public static partial class PlayTestHarness
    {
        /// <summary>Must equal <c>Zombera.Vfx.Runtime.Dev.VfxAbDriver.EditorArgsKey</c>; the driver erases it on read.</summary>
        public const string VfxAbArgsKey = "Zombera.PlayTest.VfxAbArgs";

        public const string VfxAbStormKey = "Zombera.PlayTest.VfxAbStorm";
        private const int VfxAbSoakSeconds = 45;
        private const int VfxAbDefaultSettleSeconds = 130;

        /// <summary>
        ///     Arms a standard uncapped run with the VFX A/B driver staged in front of the game camera. The capture
        ///     lands in <c>artifacts/vfx-factory/milestones/V6/runs/vfxab-&lt;on|off&gt;-&lt;label&gt;.jsonl</c>.
        ///     The settle window must outlast rain wait (up to 30 s) + soak + the ~25 s scripted timeline.
        /// </summary>
        public static string ArmVfxAb(bool vfxOn, string label, int settleSeconds = VfxAbDefaultSettleSeconds)
        {
            PlayModeWindow.GetRenderingResolution(out var oldWidth, out var oldHeight);
            PlayModeWindow.SetCustomRenderingResolution(1920, 1080, "VfxAb 1080p");

            var mode = vfxOn ? "on" : "off";
            var runLabel = "vfxab-" + mode + "-" + label;
            var result = Arm(runLabel, settleSeconds, false, false, true, false);
            if (!result.StartsWith("QUEUED", StringComparison.Ordinal)) return result;

            var capture = Path.GetFullPath(Path.Combine(
                Application.dataPath, "..", "artifacts", "vfx-factory", "milestones", "V6", "runs", runLabel + ".jsonl"));
            Directory.CreateDirectory(Path.GetDirectoryName(capture));
            SessionState.SetString(VfxAbArgsKey,
                "-zomberaVfxAb=" + mode + "|-zomberaVfxAbCapture=" + capture + "|-zomberaVfxAbInWorld=" + VfxAbSoakSeconds);
            SessionState.SetBool(VfxAbStormKey, true);
            return result + " vfxab=" + mode + " capture=" + capture + " gameView=1920x1080 (was " + oldWidth + "x" + oldHeight + ")";
        }

        internal static void ClearVfxAbRunFlags()
        {
            SessionState.EraseString(VfxAbArgsKey);
            SessionState.EraseBool(VfxAbStormKey);
        }
    }

    /// <summary>Forces the storm once the armed VFX A/B session is playing; the weather owner lives in Zombera.World.City.</summary>
    [InitializeOnLoad]
    internal static class PlayTestVfxAbStorm
    {
        private const string StormWeatherId = "Storm";
        private const float HoldGameHours = 12f;

        static PlayTestVfxAbStorm()
        {
            EditorApplication.update += Tick;
        }

        private static void Tick()
        {
            if (!EditorApplication.isPlaying || !SessionState.GetBool(PlayTestHarness.VfxAbStormKey, false)) return;
            if (!GameManager.HasInstance || GameManager.Instance.CurrentState != GameState.Playing) return;

            SessionState.EraseBool(PlayTestHarness.VfxAbStormKey);
            var forced = WorldWeatherDirector.TryForceWeather(StormWeatherId, true, HoldGameHours);
            Debug.Log("[PlayTestHarness] vfxab weather=" + StormWeatherId + " forced=" + forced);
        }
    }
}
#endif
