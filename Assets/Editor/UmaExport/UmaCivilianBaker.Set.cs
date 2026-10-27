#if UNITY_EDITOR
// UmaCivilianBaker.Set.cs
// The crowd SET driver: one request, many seeds, race alternation and a set report.
//
// WHY IT IS STEPPED AND WHY ONE QUEUE JOB. A set is 8+8 bakes of ~60-90 s each, and EditorJobQueue's job
// body is a synchronous Func - there is no way for one queued job to yield between seeds. So QueueSet queues
// exactly ONE job (never N, the queue refuses overlap) whose only work is to arm this stepper and write the
// set header; the stepper then bakes ONE SEED PER EditorApplication.update tick and appends that seed's line
// to artifacts/uma-civilian/set.txt before the next tick. Queue stays occupied for one tick, the editor keeps
// breathing between seeds, and nobody can queue a second set by accident: the stepper holds _setEntries.
//
// SEEDS ARE UNIQUE ACROSS RACES. A per-seed report is bake-<seed>.txt, so the female block starts at
// seedBase + FemaleSeedOffset. FemaleSeedOffset = 1000 keeps male and female seeds from colliding without
// hashing them into a range that no longer relates to seedBase.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class UmaCivilianBaker
    {
        /// <summary>Female seeds start here above <c>seedBase</c>, so bake-&lt;seed&gt;.txt is unique per race.</summary>
        public const int FemaleSeedOffset = 1000;

        private sealed class SetEntry
        {
            public string RaceName;
            public int Seed;
            public int AtlasSize;
        }

        private static List<SetEntry> _setEntries;
        private static int _setIndex;
        private static string _setPath;

        /// <summary>True while a stepped set is baking (the queue job itself has already completed).</summary>
        private static bool IsSetRunning => _setEntries != null;

        /// <summary>
        ///     Bakes <paramref name="males" /> HumanMale and <paramref name="females" /> HumanFemale civilians as
        ///     ONE stepped set, with crowd prefabs and a profile sidecar per seed. Returns immediately; progress
        ///     is <c>artifacts/uma-civilian/set.txt</c>.
        /// </summary>
        public static string QueueSet(int males, int females, int seedBase, int atlasSize = CrowdAtlasDefault)
        {
            if (IsSetRunning)
                return "refused: a civilian set is already baking; wait for set.txt to stop growing.";

            if (males < 0 || females < 0 || males + females <= 0)
                return "refused: males and females must be >= 0 and the set must contain at least one civilian.";

            var resolvedAtlas = atlasSize > 0 ? atlasSize : CrowdAtlasDefault;
            var started = EditorJobQueue.TryBegin(
                "uma-civilian-set",
                () => ArmSet(males, females, seedBase, resolvedAtlas),
                out var error);

            return started
                ? "queued: " + males.ToString(CultureInfo.InvariantCulture) + " male + " +
                  females.ToString(CultureInfo.InvariantCulture) + " female -> " + CrowdTargetFolder +
                  " (progress: " + Path.Combine(OutputRelativeDir, "set.txt") + ")"
                : "refused: " + error;
        }

        private static EditorJobResult ArmSet(int males, int females, int seedBase, int atlasSize)
        {
            var entries = new List<SetEntry>(males + females);
            for (var i = 0; i < males; i++)
                entries.Add(new SetEntry { RaceName = "HumanMale", Seed = seedBase + i, AtlasSize = atlasSize });
            for (var i = 0; i < females; i++)
                entries.Add(new SetEntry
                {
                    RaceName = "HumanFemale",
                    Seed = seedBase + FemaleSeedOffset + i,
                    AtlasSize = atlasSize
                });

            _setEntries = entries;
            _setIndex = 0;
            Directory.CreateDirectory(OutputDirectory);
            _setPath = Path.Combine(OutputDirectory, "set.txt");
            File.WriteAllText(_setPath, BuildSetHeader(males, females, seedBase, atlasSize), new UTF8Encoding(false));

            EditorApplication.update -= StepSet;
            EditorApplication.update += StepSet;

            return EditorJobResult.Success(
                "set armed: males=" + males + " females=" + females + " seedBase=" + seedBase +
                " atlas=" + atlasSize + " report=" + _setPath +
                "\nbaking one seed per editor update; do not queue another civilian bake until set.txt ends " +
                "with set-complete");
        }

        private static string BuildSetHeader(int males, int females, int seedBase, int atlasSize)
        {
            var builder = new StringBuilder();
            builder.AppendLine("UMA CIVILIAN SET");
            builder.AppendLine("unity=" + Application.unityVersion);
            builder.AppendLine("males=" + males.ToString(CultureInfo.InvariantCulture) +
                               " females=" + females.ToString(CultureInfo.InvariantCulture) +
                               " seedBase=" + seedBase.ToString(CultureInfo.InvariantCulture) +
                               " femaleSeedOffset=" + FemaleSeedOffset.ToString(CultureInfo.InvariantCulture) +
                               " atlas=" + atlasSize.ToString(CultureInfo.InvariantCulture));
            builder.AppendLine("target=" + CrowdTargetFolder);
            builder.AppendLine("startedUtc=" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
            builder.AppendLine("--- one line per seed ---");
            return builder.ToString();
        }

        /// <summary>Runs exactly one seed's bake, appends its set line, then returns for the next update.</summary>
        private static void StepSet()
        {
            if (_setEntries == null || _setIndex >= _setEntries.Count)
            {
                FinishSet();
                return;
            }

            var entry = _setEntries[_setIndex];
            var startedUtc = DateTime.UtcNow;
            var summary = CivilianBakeSummary.Fail("not run");
            var state = "ok";

            try
            {
                var request = CivilianBakeRequest.Crowd(entry.RaceName, entry.Seed, entry.AtlasSize);
                request.ReportPath = Path.Combine(
                    OutputDirectory, "bake-" + entry.Seed.ToString(CultureInfo.InvariantCulture) + ".txt");
                summary = BakeOne(request);
                if (!summary.Ok) state = "FAILED: " + (summary.Error ?? "unknown");
            }
            catch (Exception exception)
            {
                // A failed seed must never stop the set; the exception is the line's whole story.
                summary = CivilianBakeSummary.Fail(exception.GetType().Name + ": " + exception.Message);
                state = "EXCEPTION: " + exception.GetType().Name + ": " + exception.Message;
            }

            var seconds = (DateTime.UtcNow - startedUtc).TotalSeconds;
            AppendSetLine(entry, summary, seconds, state);

            _setIndex++;
            if (_setIndex >= _setEntries.Count)
                FinishSet();
        }

        private static void AppendSetLine(
            SetEntry entry, CivilianBakeSummary summary, double seconds, string state)
        {
            var line = string.Format(
                CultureInfo.InvariantCulture,
                "race={0} seed={1} verts={2} tris={3} submeshes={4} materials={5} atlasMB={6:F2} " +
                "texMB={7:F2} texCount={8} maxTexDim={9} seconds={10:F1} state={11}",
                entry.RaceName, entry.Seed, summary.Verts, summary.Tris, summary.SubMeshes, summary.Materials,
                summary.AtlasMb, summary.TextureBytes / 1048576f, summary.TextureCount, summary.MaxTextureDim,
                seconds, state);

            try
            {
                File.AppendAllText(_setPath, line + System.Environment.NewLine, new UTF8Encoding(false));
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[UmaCivilianBaker] could not append set line: " + exception.Message);
            }

            if (summary.Ok)
                Debug.Log("[UmaCivilianBaker] set " + (_setIndex + 1) + "/" + _setEntries.Count + " " + line);
            else
                Debug.LogWarning("[UmaCivilianBaker] set " + (_setIndex + 1) + "/" + _setEntries.Count + " " + line);
        }

        private static void FinishSet()
        {
            EditorApplication.update -= StepSet;

            if (_setEntries == null) return;

            var line = "set-complete seeds=" + _setEntries.Count.ToString(CultureInfo.InvariantCulture) +
                       " finishedUtc=" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            try
            {
                if (!string.IsNullOrEmpty(_setPath))
                    File.AppendAllText(_setPath, line + System.Environment.NewLine, new UTF8Encoding(false));
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[UmaCivilianBaker] could not finish set report: " + exception.Message);
            }

            Debug.Log("[UmaCivilianBaker] " + line);

            _setEntries = null;
            _setIndex = 0;
            _setPath = null;
        }
    }
}
#endif
