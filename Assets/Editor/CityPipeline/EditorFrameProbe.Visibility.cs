#if UNITY_EDITOR
// EditorFrameProbe.Visibility.cs
// WHAT THE SAMPLE WAS LOOKING AT, recorded per phase and at arm instead of once at the end.
//
// WHY THIS EXISTS. The first cull-LOD A/B is already in artifacts/probes/scene-view-frames.txt and it cannot
// be trusted, for a structural reason rather than a statistical one:
//
//   cull-ab-lods-ON    visibleInView=92      median 277.97 ms   p95 385.73   frames=63
//   cull-ab-lods-OFF   visibleInView=10583   median 324.40 ms   p95 797.92   frames=46
//
// That reads as a large win for the cull LODs. It is not evidence of one. `visibleInView` there comes from
// DescribeView() called by WriteReport - ONE snapshot taken AFTER the sample finished - and the sample SWEEPS
// the camera, so "after" is whatever pose the sweep happened to reach at the end. 92 visible renderers out of
// 198,820 active is not a view of anything. The frame-time gap between those two samples could be the LOD
// toggle, or it could simply be where the two sweeps stopped. Nothing in the report separates them.
//
// This file already knows the hazard: _subsystemsAtArm exists because "toggling a root during or just after a
// sample made the previous sample's report describe the NEXT sample's configuration, which silently
// mis-attributes a measurement". The LOD toggle had no such guard, and the renderer census had no per-phase
// record at all.
//
// So this partial adds the two controls the A/B needs:
//
//   1. visibleInView per BucketSeconds phase, so ON and OFF are compared at MATCHING sweep times rather than
//      at two arbitrary end poses.
//   2. the LODGroup enabled/disabled census captured AT ARM, so a toggle that changed nothing cannot read as
//      a result. SetLodGroupsEnabled already returns `changed=`; nothing persisted it, which made a no-op
//      indistinguishable from a real switch in the artifact.
//
// THE CENSUS COSTS A FRAME, SO IT IS PAID FOR EXPLICITLY. FindObjectsByType<Renderer> over ~199k renderers is
// not free and it runs inside Tick, so without care the frame AFTER a census would carry the census's own
// cost and be reported as a slow frame caused by whatever was being tested. The delta immediately following a
// census is therefore discarded - the same reason WarmupFrames exists.

using System.Globalization;
using System.Text;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Per-phase renderer census and the at-arm LODGroup census.</summary>
    public static partial class EditorFrameProbe
    {
        /// <summary>
        ///     LODGroup enabled/disabled census captured when the sample STARTS. Never read at the end, for the
        ///     same reason <c>_subsystemsAtArm</c> is not: the report would then describe the next sample's
        ///     configuration.
        /// </summary>
        private static string _lodGroupsAtArm;

        /// <summary>Active renderers counted once per phase. Zero when that phase was never sampled.</summary>
        private static int[] _bucketActive;

        /// <summary>Renderers reporting <c>isVisible</c> in the same phase.</summary>
        private static int[] _bucketVisible;

        /// <summary>The phase currently in progress; -1 before the first tick.</summary>
        private static int _visibilityBucket = -1;

        /// <summary>Set by a census, consumed by the NEXT tick, so the census's own cost is not recorded.</summary>
        private static bool _skipNextDelta;

        private static void BeginVisibilityTrack(int bucketCount)
        {
            _bucketActive = new int[bucketCount];
            _bucketVisible = new int[bucketCount];
            _visibilityBucket = -1;
            _skipNextDelta = false;
            _lodGroupsAtArm = DescribeLodGroups();
        }

        /// <summary>
        ///     Files the census for the phase that just ended. Called from Tick at a phase boundary, because the
        ///     pose at that moment IS the pose the ended phase finished at.
        /// </summary>
        private static void AdvanceVisibility(int index)
        {
            if (_bucketVisible == null || index < 0 || index == _visibilityBucket)
                return;

            if (_visibilityBucket >= 0)
                SampleVisibility(_visibilityBucket);

            _visibilityBucket = index;
        }

        /// <summary>The phase still in progress when the sample ends has no later tick, so it is sampled here.</summary>
        private static void SampleFinalVisibility()
        {
            if (_bucketVisible == null)
                return;

            SampleVisibility(_visibilityBucket < 0 ? 0 : _visibilityBucket);
        }

        /// <summary>
        ///     Counts what the pinned/swept view currently draws and files it under <paramref name="bucket"/>.
        ///     Called at a phase boundary, never every tick: the census is a world scan.
        /// </summary>
        private static void SampleVisibility(int bucket)
        {
            if (_bucketVisible == null || bucket < 0 || bucket >= _bucketVisible.Length)
                return;

            CountRenderers(out var active, out var visible);
            _bucketActive[bucket] = active;
            _bucketVisible[bucket] = visible;
            _skipNextDelta = true;
        }

        private static void CountRenderers(out int active, out int visible)
        {
            var renderers = UnityEngine.Object.FindObjectsByType<Renderer>(
                FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            active = renderers.Length;
            visible = 0;
            for (var i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] != null && renderers[i].isVisible)
                    visible++;
            }
        }

        /// <summary>
        ///     How many LODGroups exist and how many are enabled, so the cull-LOD A/B can prove its own toggle
        ///     landed. A run where nothing was disabled and a run where the cull genuinely works otherwise
        ///     produce the same report.
        /// </summary>
        private static string DescribeLodGroups()
        {
            var groups = UnityEngine.Object.FindObjectsByType<LODGroup>(
                FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            var enabled = 0;
            for (var i = 0; i < groups.Length; i++)
            {
                if (groups[i] != null && groups[i].enabled)
                    enabled++;
            }

            return "lodGroups=" + groups.Length + " enabled=" + enabled +
                   " disabled=" + (groups.Length - enabled);
        }

        /// <summary>Per-phase renderer census plus the at-arm LOD census, appended to every sample report.</summary>
        private static void AppendVisibilityLines(StringBuilder builder)
        {
            builder.AppendLine("lodGroupsAtArm " + (_lodGroupsAtArm ?? DescribeLodGroups()));

            if (_bucketVisible == null)
                return;

            builder.AppendLine("-- renderers per phase (counted at each phase boundary; the delta after a " +
                               "census is discarded) --");
            for (var i = 0; i < _bucketVisible.Length; i++)
            {
                var stamp = (i * BucketSeconds).ToString("F0", CultureInfo.InvariantCulture);
                if (_bucketActive[i] == 0 && _bucketVisible[i] == 0)
                {
                    builder.AppendLine("   t=" + stamp + "s census=none");
                    continue;
                }

                builder.AppendLine("   t=" + stamp + "s active=" + _bucketActive[i] +
                                   " visibleInView=" + _bucketVisible[i]);
            }
        }
    }
}
#endif
