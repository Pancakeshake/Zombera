#if UNITY_EDITOR
// UmaCivilianBaker.Zombie.cs
// The zombie TWIN driver (design §3.1): one request per civilian profile sidecar, one bake per
// EditorApplication.update tick, in the same stepper shape as QueueSet.
//
// WHY IT IS STEPPED. A twin is a full crowd bake (~60-90 s). EditorJobQueue's job body is a
// synchronous Func, so the queued job only ARMS this stepper and writes the report header; the
// stepper then bakes exactly one twin per editor update and appends that body's line before the
// next tick. The queue stays occupied for one tick, so a second set cannot be queued by accident.
//
// THE PROFILE COMES FROM THE SIDECAR, NOT FROM THE SEED. A seed is not reproducible once the
// wardrobe pools change (design D3), so each request re-applies the appearance profile that the
// civilian actually captured.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.UI.Menus.CharacterCreation;

namespace Zombera.Editor
{
    /// <summary>Per-seam payload of one zombie twin bake: the look, the twin identity and its report.</summary>
    public sealed class UmaZombieTag
    {
        /// <summary>Look parameters this twin was baked with; never null for a twin built here.</summary>
        public UmaZombieLookParams Look;

        /// <summary>GUID of the civilian prefab this body is the twin of (empty when it is missing).</summary>
        public string CivilianPrefabGuid;

        /// <summary>The validated civilian sidecar the request was built from.</summary>
        public CivilianSidecar Sidecar;

        /// <summary>One-line validation report written by <see cref="UmaZombiePrefabAssembler" />.</summary>
        public string ValidationReport;

        /// <summary>True when every component the assembler requires was present after the copy.</summary>
        public bool Assembled;
    }

    public static partial class UmaCivilianBaker
    {
        /// <summary>Where every zombie twin lands; the sidecar and its `.zombie.json` sit beside it.</summary>
        public const string ZombieTwinsFolder = "Assets/00_Inbox/Characters/UmaZombies/Twins";

        /// <summary>Prefab-name prefix of a twin; the civilian it twins is named <c>Civilian_</c>.</summary>
        public const string ZombieNamePrefix = "Zombie_";

        private const string ZombieJobName = "uma-zombie-twins";
        private const string ZombieReportFileName = "zombie-twins.txt";
        private const string SidecarSuffix = ".profile.json";
        private const string PrefabSuffix = ".prefab";

        /// <summary>The editor-side shape of a crowd sidecar, with the REAL appearance profile.</summary>
        [Serializable]
        private sealed class ZombieBakeSidecarDto
        {
            public string race;
            public int seed;
            public int atlasSize;
            public CharacterAppearanceProfile profile;
        }

        private sealed class ZombieTwinEntry
        {
            public CivilianBakeRequest Request;
            public string SidecarPath;
        }

        private static List<ZombieTwinEntry> _zombieTwinEntries;
        private static int _zombieTwinIndex;
        private static int _zombieTwinOk;
        private static string _zombieTwinReportPath;

        /// <summary>
        ///     True while the stepper owns a twin set. The folder watcher uses this to stand down: the bake
        ///     already rebuilds the catalogue once, at its end, so per-prefab rebuilds would be wasted.
        /// </summary>
        internal static bool IsZombieTwinBakeInProgress => _zombieTwinEntries != null;

        /// <summary>
        ///     Queues one zombie twin per <c>Crowd/*.profile.json</c>. Returns immediately; progress is
        ///     <c>artifacts/uma-civilian/zombie-twins.txt</c>, one line per body.
        /// </summary>
        public static string QueueZombieTwins(int atlasSize = CrowdAtlasDefault, string lookSettingsPath = null)
        {
            if (_zombieTwinEntries != null)
                return "refused: a zombie twin set is already baking; wait for zombie-twins.txt to stop growing.";

            var files = FindCivilianSidecars();
            if (files.Length == 0)
                return "refused: no civilian profile sidecars found in " + CrowdTargetFolder + ".";

            var look = LoadZombieLook(lookSettingsPath);
            var fallbackAtlas = atlasSize > 0 ? atlasSize : CrowdAtlasDefault;
            var entries = new List<ZombieTwinEntry>(files.Length);
            var skipped = new List<string>();

            for (var i = 0; i < files.Length; i++)
            {
                if (TryBuildTwin(files[i], fallbackAtlas, look, out var entry, out var error))
                    entries.Add(entry);
                else
                    skipped.Add(Path.GetFileName(files[i]) + ": " + error);
            }

            if (entries.Count == 0)
            {
                WriteSkippedZombieReport(skipped);
                return "refused: every civilian sidecar was skipped (" +
                       skipped.Count.ToString(CultureInfo.InvariantCulture) + "); first: " +
                       (skipped.Count > 0 ? skipped[0] : "none") + ".";
            }

            var started = EditorJobQueue.TryBegin(ZombieJobName, () => ArmZombieTwins(entries, skipped), out var jobError);
            return started
                ? "queued: " + entries.Count.ToString(CultureInfo.InvariantCulture) + " twin(s) -> " + ZombieTwinsFolder +
                  " (skipped " + skipped.Count.ToString(CultureInfo.InvariantCulture) + "; progress: " +
                  Path.Combine(OutputRelativeDir, ZombieReportFileName) + ")"
                : "refused: " + jobError;
        }

        // ------------------------------------------------------------------ enumeration

        private static string[] FindCivilianSidecars()
        {
            var folder = ProjectFolder(CrowdTargetFolder);
            if (!Directory.Exists(folder)) return Array.Empty<string>();

            var files = Directory.GetFiles(folder, "*" + SidecarSuffix);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            return files;
        }

        private static string ProjectFolder(string relative)
        {
            return Path.Combine(ProjectRoot, relative.Replace('/', Path.DirectorySeparatorChar));
        }

        private static UmaZombieLookParams LoadZombieLook(string lookSettingsPath)
        {
            if (string.IsNullOrEmpty(lookSettingsPath)) return new UmaZombieLookParams();

            var settings = AssetDatabase.LoadAssetAtPath<UmaZombieLookSettings>(lookSettingsPath);
            if (settings != null && settings.Look != null) return settings.Look;

            Debug.LogWarning("[UmaCivilianBaker] zombie look settings not found at " + lookSettingsPath +
                             "; using defaults.");
            return new UmaZombieLookParams();
        }

        private static bool TryBuildTwin(
            string file, int fallbackAtlas, UmaZombieLookParams look, out ZombieTwinEntry entry, out string error)
        {
            entry = null;
            error = null;

            string json;
            try
            {
                json = File.ReadAllText(file);
            }
            catch (Exception exception)
            {
                error = "could not read sidecar: " + exception.Message;
                return false;
            }

            if (!ZombieSidecarReader.TryRead(
                    json, JsonUtility.FromJson<CivilianSidecar>, out var sidecar, out error))
                return false;

            ZombieBakeSidecarDto dto;
            try
            {
                dto = JsonUtility.FromJson<ZombieBakeSidecarDto>(json);
            }
            catch (Exception exception)
            {
                error = "could not read the appearance profile: " + exception.Message;
                return false;
            }

            if (dto == null || dto.profile == null)
            {
                error = "the sidecar carries no CharacterAppearanceProfile.";
                return false;
            }

            var race = string.IsNullOrWhiteSpace(dto.race) ? sidecar.race : dto.race;
            if (string.IsNullOrWhiteSpace(race))
            {
                error = "the sidecar race is empty.";
                return false;
            }

            var atlas = dto.atlasSize > 0 ? dto.atlasSize : fallbackAtlas;
            var profile = dto.profile;
            profile.raceName = race;
            profile.Sanitize();

            var tag = new UmaZombieTag
            {
                Look = look,
                CivilianPrefabGuid = CivilianPrefabGuid(race, dto.seed),
                Sidecar = sidecar
            };

            var request = CivilianBakeRequest.Zombie(
                race, dto.seed, atlas, profile, ZombieTwinsFolder, ZombieNamePrefix, tag);
            request.ReportPath = Path.Combine(
                OutputDirectory, "zombie-bake-" + dto.seed.ToString(CultureInfo.InvariantCulture) + ".txt");

            entry = new ZombieTwinEntry
            {
                Request = request,
                SidecarPath = ZombieSidecarPath(race, dto.seed)
            };
            return true;
        }

        private static string CivilianPrefabGuid(string race, int seed)
        {
            var path = CrowdTargetFolder + "/" + CrowdNamePrefix + race + "_" +
                       seed.ToString(CultureInfo.InvariantCulture) + PrefabSuffix;
            return AssetDatabase.AssetPathToGUID(path);
        }

        private static string ZombieSidecarPath(string race, int seed)
        {
            return ZombieTwinsFolder + "/" + ZombieNamePrefix + race + "_" +
                   seed.ToString(CultureInfo.InvariantCulture) + ".zombie.json";
        }

        // ------------------------------------------------------------------ stepper

        private static EditorJobResult ArmZombieTwins(List<ZombieTwinEntry> entries, List<string> skipped)
        {
            _zombieTwinEntries = entries;
            _zombieTwinIndex = 0;
            _zombieTwinOk = 0;

            Directory.CreateDirectory(OutputDirectory);
            _zombieTwinReportPath = Path.Combine(OutputDirectory, ZombieReportFileName);
            File.WriteAllText(_zombieTwinReportPath, BuildZombieTwinHeader(entries, skipped), new UTF8Encoding(false));

            EditorApplication.update -= StepZombieTwins;
            EditorApplication.update += StepZombieTwins;

            return EditorJobResult.Success(
                "zombie twins armed: bodies=" + entries.Count.ToString(CultureInfo.InvariantCulture) +
                " skipped=" + skipped.Count.ToString(CultureInfo.InvariantCulture) + " report=" + _zombieTwinReportPath +
                "\nbaking one twin per editor update; do not queue another bake until zombie-twins.txt ends " +
                "with zombie-twins-complete");
        }

        private static string BuildZombieTwinHeader(List<ZombieTwinEntry> entries, List<string> skipped)
        {
            var builder = new StringBuilder();
            builder.AppendLine("UMA ZOMBIE TWINS");
            builder.AppendLine("unity=" + Application.unityVersion);
            builder.AppendLine("bodies=" + entries.Count.ToString(CultureInfo.InvariantCulture) +
                               " skipped=" + skipped.Count.ToString(CultureInfo.InvariantCulture) +
                               " target=" + ZombieTwinsFolder);
            builder.AppendLine("startedUtc=" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));

            for (var i = 0; i < skipped.Count; i++)
                builder.AppendLine("skipped " + skipped[i]);

            builder.AppendLine("--- one line per body ---");
            return builder.ToString();
        }

        // Even when every sidecar fails there is a report: the brief requires the failures to be
        // listed, and a refusal with no artifact would hide them.
        private static void WriteSkippedZombieReport(List<string> skipped)
        {
            try
            {
                Directory.CreateDirectory(OutputDirectory);
                var text = BuildZombieTwinHeader(new List<ZombieTwinEntry>(), skipped) +
                           "zombie-twins-complete bodies=0 ok=0 failed=0 catalog=not-run";
                File.WriteAllText(Path.Combine(OutputDirectory, ZombieReportFileName), text, new UTF8Encoding(false));
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[UmaCivilianBaker] could not write zombie twin report: " + exception.Message);
            }
        }

        /// <summary>Runs exactly one twin's bake, appends its line, then returns for the next update.</summary>
        private static void StepZombieTwins()
        {
            if (_zombieTwinEntries == null)
            {
                EditorApplication.update -= StepZombieTwins;
                return;
            }

            if (_zombieTwinIndex >= _zombieTwinEntries.Count)
            {
                FinishZombieTwins();
                return;
            }

            var entry = _zombieTwinEntries[_zombieTwinIndex];
            var summary = BakeTwin(entry);
            if (summary.Ok)
            {
                WriteTwinSidecar(entry);
                _zombieTwinOk++;
            }

            AppendZombieTwinLine(entry, summary);

            _zombieTwinIndex++;
            if (_zombieTwinIndex >= _zombieTwinEntries.Count) FinishZombieTwins();
        }

        private static CivilianBakeSummary BakeTwin(ZombieTwinEntry entry)
        {
            try
            {
                return BakeOne(entry.Request);
            }
            catch (Exception exception)
            {
                // One failed twin must never stop the set; the exception is that body's whole story.
                return CivilianBakeSummary.Fail(exception.GetType().Name + ": " + exception.Message);
            }
        }

        private static void WriteTwinSidecar(ZombieTwinEntry entry)
        {
            var tag = entry.Request.Tag as UmaZombieTag;
            if (tag == null || tag.Sidecar == null) return;

            WriteZombieSidecar(entry.Request, tag.Sidecar, tag);
        }

        private static void AppendZombieTwinLine(ZombieTwinEntry entry, CivilianBakeSummary summary)
        {
            var tag = entry.Request.Tag as UmaZombieTag;
            var line = string.Format(
                CultureInfo.InvariantCulture,
                "id={0} ok={1} materials={2} tris=[{3}] texMB={4:F2} assembly=\"{5}\" sidecar={6}",
                ZombieBodyId(entry.Request), summary.Ok, summary.Materials,
                TrisPerLod(tag != null ? tag.ValidationReport : null),
                summary.TextureBytes / 1048576f,
                tag != null && !string.IsNullOrEmpty(tag.ValidationReport)
                    ? tag.ValidationReport
                    : "(assembler not run)",
                entry.SidecarPath);

            AppendZombieReportLine(line);

            var progress = (_zombieTwinIndex + 1).ToString(CultureInfo.InvariantCulture) + "/" +
                           _zombieTwinEntries.Count.ToString(CultureInfo.InvariantCulture);
            if (summary.Ok)
                Debug.Log("[UmaCivilianBaker] zombie twin " + progress + " " + line);
            else
                Debug.LogWarning("[UmaCivilianBaker] zombie twin " + progress + " FAILED: " +
                                 (summary.Error ?? "unknown") + " " + line);
        }

        // The assembler's validation line already carries "tris=[...]", so reuse it rather than
        // recomputing LOD triangle counts a second time.
        private static string TrisPerLod(string report)
        {
            const string marker = "tris=[";
            if (string.IsNullOrEmpty(report)) return "none";

            var start = report.IndexOf(marker, StringComparison.Ordinal);
            if (start < 0) return "none";

            start += marker.Length;
            var end = report.IndexOf(']', start);
            return end > start ? report.Substring(start, end - start) : "none";
        }

        private static void AppendZombieReportLine(string line)
        {
            try
            {
                if (!string.IsNullOrEmpty(_zombieTwinReportPath))
                    File.AppendAllText(_zombieTwinReportPath, line + System.Environment.NewLine, new UTF8Encoding(false));
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[UmaCivilianBaker] could not append zombie twin line: " + exception.Message);
            }
        }

        private static void FinishZombieTwins()
        {
            EditorApplication.update -= StepZombieTwins;
            if (_zombieTwinEntries == null) return;

            var total = _zombieTwinEntries.Count;
            var failed = total - _zombieTwinOk;
            var catalog = RebuildZombieCatalogSafely();

            var line = "zombie-twins-complete bodies=" + total.ToString(CultureInfo.InvariantCulture) +
                       " ok=" + _zombieTwinOk.ToString(CultureInfo.InvariantCulture) +
                       " failed=" + failed.ToString(CultureInfo.InvariantCulture) +
                       " finishedUtc=" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) +
                       " catalog=" + catalog;
            AppendZombieReportLine(line);
            Debug.Log("[UmaCivilianBaker] " + line);

            _zombieTwinEntries = null;
            _zombieTwinIndex = 0;
            _zombieTwinOk = 0;
            _zombieTwinReportPath = null;
        }

        private static string RebuildZombieCatalogSafely()
        {
            try
            {
                return RebuildZombieCatalog();
            }
            catch (Exception exception)
            {
                return "FAILED: " + exception.GetType().Name + ": " + exception.Message;
            }
        }
    }
}
#endif
