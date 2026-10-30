// Player-build gate: a stale house plan or chunk set disables the interior view, so fail the build before it
// ships. This runs the read-only check only; it never bakes, relinks or saves.

using System;
using System.Text;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

namespace Zombera.World.City.Editor.Interiors
{
    /// <summary>Preprocess gate over <see cref="HousePlanBaker.CheckFreshness"/>.</summary>
    public sealed class HouseChunkBuildCheck : IPreprocessBuildWithReport
    {
        private const int MaxReportedSources = 20;

        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            var stale = HousePlanBaker.CheckFreshness();
            if (stale.Count == 0) return;

            var message = new StringBuilder(512);
            message.AppendLine("[HouseChunkBuildCheck] " + stale.Count + " house chunk source(s) are stale:");
            var shown = Math.Min(stale.Count, MaxReportedSources);
            for (var i = 0; i < shown; i++)
                message.AppendLine("  " + stale[i].Key + ": " + stale[i].Value);
            if (stale.Count > shown)
                message.AppendLine("  ... and " + (stale.Count - shown) + " more");

            message.Append(
                "run Tools/World/House Interiors/Ensure Plans + Chunks Fresh " +
                "(HousePlanBaker.QueueEnsureFresh()) before building");
            throw new BuildFailedException(message.ToString());
        }
    }
}
