#if UNITY_EDITOR
// c3-build-check-probe.cs — NavMesh c3 slot: exercise the player-build tile-cache gate against copies outside Assets.
//
// Entry point: C3BuildCheckProbe.Run()   (plain run_script; no EditorJobQueue - it only reads small folders)
// Output:      artifacts/navmesh-fix/c3-build-check.txt
//
// WHAT IT DOES, in order:
//   1. resolves the settings hash exactly as the gate and NavMeshCacheSettingsHashTests do (inactive probe object);
//   2. calls NavMeshTileCacheBuildCheck.RunCheck on the REAL cache folder + real Library manifest folder (expect PASS);
//   3. copies the real folder's expected-generation tile files and the real manifest to
//      artifacts/navmesh-fix/c3-check-scratch/ (outside Assets; the real folder is only ever read);
//   4. runs the same internal method on four variants, each carrying exactly ONE defect:
//        v1-empty-folder          empty cache folder, no manifest     -> must name "no tile_*"
//        v2-missing-tile          one tile file deleted                -> must name the missing asset
//        v3-tile-ticks-changed    one tile's last-write time changed   -> must name the ticks mismatch
//        v4-incomplete-last-pass  manifest lastPassComplete=false      -> must name the incomplete pass
//   5. writes the report and returns RESULT=met|unmet.
//
// WHY THE SCRATCH BASE MANIFEST MAY BE SYNTHESISED. The real manifest is used verbatim when it parses AND every
// entry's file still has the recorded length and last-write ticks; otherwise the base manifest is built from the
// copied files (fingerprint 0, complete last pass). That keeps each variant's defect the only defect the gate can
// report, instead of inheriting an already-stale real manifest. The real manifest is always copied verbatim to
// scratch/real-manifest.json, and the report says which source the base manifest came from.
//
// THE INTERNAL METHOD IS CALLED BY REFLECTION. RunCheck is internal to Zombera.Editor on purpose (the gate's public
// surface is the preprocess callback); run_script compiles into another assembly, so reflection is how a slot probe
// calls it without widening the product API. It is a call, not a copy of the logic.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;
using Zombera.Editor;
using Zombera.World;

public static class C3BuildCheckProbe
{
    private const string ReportRelativePath = "artifacts/navmesh-fix/c3-build-check.txt";
    private const string ScratchRelativePath = "artifacts/navmesh-fix/c3-check-scratch";
    private const string ManifestFolderName = "ZomberaNavMeshTileCache";
    private const string ManifestFilePrefix = "fingerprints-";

    private static readonly StringBuilder Details = new();

    [Serializable]
    private sealed class ProbeEntry
    {
        public string file;
        public string fingerprint;
        public long length;
        public long lastWriteUtcTicks;
    }

    [Serializable]
    private sealed class ProbeManifest
    {
        public List<ProbeEntry> entries = new();
        public bool lastPassComplete;
        public string lastPassUtc;
        public string lastPassSummary;
    }

    public static string Run()
    {
        Details.Clear();
        Details.AppendLine("job=navmesh c3 player-build tile-cache gate probe");
        Details.AppendLine("utc=" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));

        try
        {
            var projectRoot = ResolveProjectRoot();
            var cacheFolder = Path.Combine(projectRoot, StreamingNavMeshTileService.NavMeshCacheFolderPath);
            var manifestFolder = Path.Combine(projectRoot, "Library", ManifestFolderName);
            var expectedHash = ResolveExpectedHash();
            var hash = expectedHash.ToString("x8", CultureInfo.InvariantCulture);

            Details.AppendLine("projectRoot=" + projectRoot);
            Details.AppendLine("cacheFolder=" + cacheFolder);
            Details.AppendLine("manifestFolder=" + manifestFolder);
            Details.AppendLine("expectedHash=" + hash);

            // ---- 1. the real cache -----------------------------------------------------------------------------
            var realProblems = InvokeRunCheck(cacheFolder, manifestFolder, expectedHash, out var realWarning);
            Details.AppendLine();
            AppendResult("REAL", realProblems, realWarning);
            var realPass = realProblems.Count == 0;

            // ---- 2. scratch base: the expected-generation files + a current manifest ---------------------------
            var scratchRoot = Path.Combine(projectRoot, ScratchRelativePath);
            RecreateDirectory(scratchRoot);

            var baseCache = Path.Combine(scratchRoot, "base", "cache");
            Directory.CreateDirectory(baseCache);
            var copiedTiles = CopyExpectedHashTiles(cacheFolder, baseCache, hash);

            var realManifestPath = Path.Combine(manifestFolder, ManifestFilePrefix + hash + ".json");
            var manifestSource = "real manifest";
            ProbeManifest manifest;
            if (File.Exists(realManifestPath))
            {
                File.Copy(realManifestPath, Path.Combine(scratchRoot, "real-manifest.json"), true);
                manifest = TryReadManifest(realManifestPath);
            }
            else
            {
                manifest = null;
            }

            var baseManifestFolder = Path.Combine(scratchRoot, "base", "manifest");
            Directory.CreateDirectory(baseManifestFolder);
            var baseManifestPath = Path.Combine(baseManifestFolder, ManifestFilePrefix + hash + ".json");

            // SLOT FIX: JsonUtility drops a List<custom class> declared in a run_script (in-memory) assembly - measured,
            // ToJson wrote {"flag":true} and FromJson read 0 entries - so this probe can neither verify nor rewrite
            // entries through ProbeManifest. A REAL manifest is therefore copied VERBATIM (File.Copy keeps last-write
            // ticks, so its entries match the copied tiles) and v4 edits its text; the gate parses it in Zombera.Editor.
            if (File.Exists(realManifestPath))
            {
                File.Copy(realManifestPath, baseManifestPath, true);
                manifestSource = "real manifest (verbatim copy)";
            }
            else
            {
                manifest = SynthesizeManifest(baseCache);
                manifestSource = "synthesised (no real manifest) - entries are LOST by JsonUtility here, so v2/v3 cannot fail";
                WriteManifest(baseManifestPath, manifest);
            }

            if (manifest == null) manifest = new ProbeManifest();

            Details.AppendLine();
            Details.AppendLine("scratchRoot=" + scratchRoot);
            Details.AppendLine("copiedExpectedHashTiles=" + copiedTiles);
            Details.AppendLine("baseManifestSource=" + manifestSource);
            Details.AppendLine("baseManifestEntries=" + System.Text.RegularExpressions.Regex.Matches(
                File.ReadAllText(baseManifestPath), "\"file\"\\s*:").Count + " (counted in the JSON text)");

            // ---- 3. four single-defect variants ----------------------------------------------------------------
            var v1Cache = Path.Combine(scratchRoot, "v1-empty-folder", "cache");
            var v1Manifest = Path.Combine(scratchRoot, "v1-empty-folder", "manifest");
            Directory.CreateDirectory(v1Cache);
            Directory.CreateDirectory(v1Manifest);
            var v1Problems = InvokeRunCheck(v1Cache, v1Manifest, expectedHash, out var v1Warning);
            AppendVariant("v1-empty-folder", v1Problems, v1Warning, "no tile_");

            var victim = PickVictim(manifest, baseCache);
            if (victim == null) throw new InvalidOperationException("scratch base holds no tile file to perturb");

            var v2 = PrepareVariant(scratchRoot, "v2-missing-tile", expectedHash, baseManifestPath);
            File.Delete(Path.Combine(v2.Cache, victim));
            var v2Problems = InvokeRunCheck(v2.Cache, v2.Manifest, expectedHash, out var v2Warning);
            AppendVariant("v2-missing-tile", v2Problems, v2Warning, "asset file is missing");

            var v3 = PrepareVariant(scratchRoot, "v3-tile-ticks-changed", expectedHash, baseManifestPath);
            var victimPath = Path.Combine(v3.Cache, victim);
            var recordedTicks = FindEntry(manifest, victim)?.lastWriteUtcTicks ?? File.GetLastWriteTimeUtc(victimPath).Ticks;
            File.SetLastWriteTimeUtc(victimPath, new DateTime(recordedTicks + TimeSpan.TicksPerHour, DateTimeKind.Utc));
            var v3Problems = InvokeRunCheck(v3.Cache, v3.Manifest, expectedHash, out var v3Warning);
            AppendVariant("v3-tile-ticks-changed", v3Problems, v3Warning, "last-write UTC ticks");

            var v4 = PrepareVariant(scratchRoot, "v4-incomplete-last-pass", expectedHash, baseManifestPath);
            var v4Path = Path.Combine(v4.Manifest, ManifestFilePrefix + hash + ".json");
            var v4Text = File.ReadAllText(v4Path);
            var v4Edited = System.Text.RegularExpressions.Regex.Replace(
                v4Text, "\"lastPassComplete\"\\s*:\\s*true", "\"lastPassComplete\": false");
            if (v4Edited == v4Text) throw new InvalidOperationException("v4: no lastPassComplete=true to flip in the copied manifest");
            File.WriteAllText(v4Path, v4Edited);
            var v4Problems = InvokeRunCheck(v4.Cache, v4.Manifest, expectedHash, out var v4Warning);
            AppendVariant("v4-incomplete-last-pass", v4Problems, v4Warning, "incomplete");

            // ---- 4. verdict -----------------------------------------------------------------------------------
            var met = realPass
                      && ProblemsContain(v1Problems, "no tile_")
                      && ProblemsContain(v2Problems, "asset file is missing")
                      && ProblemsContain(v3Problems, "last-write UTC ticks")
                      && ProblemsContain(v4Problems, "incomplete");

            Details.AppendLine();
            Details.AppendLine("v1NamesNoTiles=" + ProblemsContain(v1Problems, "no tile_"));
            Details.AppendLine("v2NamesMissingAsset=" + ProblemsContain(v2Problems, "asset file is missing"));
            Details.AppendLine("v3NamesTicks=" + ProblemsContain(v3Problems, "last-write UTC ticks"));
            Details.AppendLine("v4NamesIncompletePass=" + ProblemsContain(v4Problems, "incomplete"));
            Details.AppendLine("realPass=" + realPass);
            Details.AppendLine("RESULT=" + (met ? "met" : "unmet"));
            SaveReport(projectRoot);

            return "C3 BUILD CHECK PROBE: RESULT=" + (met ? "met" : "unmet") + " realPass=" + realPass +
                   " -> " + ReportRelativePath;
        }
        catch (Exception exception)
        {
            Details.AppendLine();
            Details.AppendLine("EXCEPTION=" + exception.GetType().Name + ": " + exception.Message);
            Details.AppendLine(exception.StackTrace);
            Details.AppendLine("RESULT=failed");
            try
            {
                SaveReport(ResolveProjectRoot());
            }
            catch
            {
                // The report is best-effort on the failure path; the returned string still carries the exception.
            }

            return "C3 BUILD CHECK PROBE FAILED: " + exception.GetType().Name + ": " + exception.Message;
        }
    }

    private static string ResolveProjectRoot()
    {
        var parent = Directory.GetParent(Application.dataPath);
        return parent != null ? parent.FullName : Application.dataPath;
    }

    /// <summary>The hash exactly as the gate and NavMeshCacheSettingsHashTests compute it: inactive probe object.</summary>
    private static int ResolveExpectedHash()
    {
        GameObject root = null;
        try
        {
            root = new GameObject("navmesh-c3-build-check-probe");
            root.SetActive(false);
            var service = root.AddComponent<StreamingNavMeshTileService>();
            return service.ResolveNavMeshCacheSettingsHashForDiagnostics();
        }
        finally
        {
            if (root != null) UnityEngine.Object.DestroyImmediate(root);
        }
    }

    /// <summary>Calls the gate's internal RunCheck. Reflection only because run_script is a different assembly.</summary>
    private static List<string> InvokeRunCheck(
        string cacheFolder, string manifestFolder, int expectedHash, out string warning)
    {
        var method = typeof(NavMeshTileCacheBuildCheck).GetMethod(
            "RunCheck", BindingFlags.Static | BindingFlags.NonPublic);
        if (method == null) throw new MissingMethodException("NavMeshTileCacheBuildCheck.RunCheck");

        var arguments = new object[] { cacheFolder, manifestFolder, expectedHash, null };
        var problems = (List<string>)method.Invoke(null, arguments);
        warning = arguments[3] as string;
        return problems;
    }

    private static int CopyExpectedHashTiles(string cacheFolder, string destination, string hash)
    {
        if (!Directory.Exists(cacheFolder)) return 0;

        var suffix = "_" + hash + ".asset";
        var files = Directory.GetFiles(cacheFolder, "tile_*.asset");
        var copied = 0;
        for (var i = 0; i < files.Length; i++)
        {
            var name = Path.GetFileName(files[i]);
            if (!name.StartsWith("tile_", StringComparison.Ordinal)) continue;
            if (!name.EndsWith(suffix, StringComparison.Ordinal)) continue;
            File.Copy(files[i], Path.Combine(destination, name), true);
            copied++;
        }

        return copied;
    }

    private static ProbeManifest TryReadManifest(string path)
    {
        try
        {
            var manifest = JsonUtility.FromJson<ProbeManifest>(File.ReadAllText(path));
            return manifest != null && manifest.entries != null ? manifest : null;
        }
        catch (Exception exception)
        {
            Details.AppendLine("warn=could not read '" + path + "': " + exception.GetType().Name + ": " + exception.Message);
            return null;
        }
    }

    /// <summary>True when every manifest entry's copied file still has the recorded length and last-write ticks.</summary>
    private static bool ManifestVerifies(ProbeManifest manifest, string cacheFolder)
    {
        if (manifest == null || manifest.entries == null || manifest.entries.Count == 0) return false;

        for (var i = 0; i < manifest.entries.Count; i++)
        {
            var entry = manifest.entries[i];
            if (entry == null || string.IsNullOrEmpty(entry.file)) return false;

            var file = new FileInfo(Path.Combine(cacheFolder, entry.file));
            if (!file.Exists || file.Length != entry.length) return false;
            if (file.LastWriteTimeUtc.Ticks != entry.lastWriteUtcTicks) return false;
        }

        return true;
    }

    private static ProbeManifest SynthesizeManifest(string cacheFolder)
    {
        var manifest = new ProbeManifest
        {
            lastPassComplete = true,
            lastPassUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
            lastPassSummary = "synthesised by c3-build-check-probe from the copied tile files"
        };

        var files = Directory.GetFiles(cacheFolder, "tile_*.asset");
        Array.Sort(files, StringComparer.Ordinal);
        for (var i = 0; i < files.Length; i++)
        {
            var file = new FileInfo(files[i]);
            manifest.entries.Add(new ProbeEntry
            {
                file = file.Name,
                fingerprint = "0000000000000000",
                length = file.Length,
                lastWriteUtcTicks = file.LastWriteTimeUtc.Ticks
            });
        }

        return manifest;
    }

    /// <summary>Copies the base cache + manifest into one variant folder, so a variant can mutate its own copy.</summary>
    private static (string Cache, string Manifest) PrepareVariant(
        string scratchRoot, string name, int expectedHash, string baseManifestPath)
    {
        var root = Path.Combine(scratchRoot, name);
        var cache = Path.Combine(root, "cache");
        var manifestFolder = Path.Combine(root, "manifest");
        Directory.CreateDirectory(cache);
        Directory.CreateDirectory(manifestFolder);

        var baseCache = Path.Combine(scratchRoot, "base", "cache");
        var files = Directory.GetFiles(baseCache, "*.asset");
        for (var i = 0; i < files.Length; i++)
            File.Copy(files[i], Path.Combine(cache, Path.GetFileName(files[i])), true);

        var fileName = ManifestFilePrefix + expectedHash.ToString("x8", CultureInfo.InvariantCulture) + ".json";
        File.Copy(baseManifestPath, Path.Combine(manifestFolder, fileName), true);
        return (cache, manifestFolder);
    }

    private static string PickVictim(ProbeManifest manifest, string cacheFolder)
    {
        for (var i = 0; i < manifest.entries.Count; i++)
        {
            var entry = manifest.entries[i];
            if (entry == null || string.IsNullOrEmpty(entry.file)) continue;
            if (File.Exists(Path.Combine(cacheFolder, entry.file))) return entry.file;
        }

        var files = Directory.GetFiles(cacheFolder, "*.asset");
        return files.Length > 0 ? Path.GetFileName(files[0]) : null;
    }

    private static ProbeEntry FindEntry(ProbeManifest manifest, string fileName)
    {
        for (var i = 0; i < manifest.entries.Count; i++)
        {
            var entry = manifest.entries[i];
            if (entry != null && string.Equals(entry.file, fileName, StringComparison.Ordinal)) return entry;
        }

        return null;
    }

    private static void WriteManifest(string path, ProbeManifest manifest) =>
        File.WriteAllText(path, JsonUtility.ToJson(manifest, true));

    private static void RecreateDirectory(string path)
    {
        if (Directory.Exists(path)) Directory.Delete(path, true);
        Directory.CreateDirectory(path);
    }

    private static bool ProblemsContain(List<string> problems, string fragment)
    {
        for (var i = 0; i < problems.Count; i++)
        {
            if (problems[i].IndexOf(fragment, StringComparison.Ordinal) >= 0) return true;
        }

        return false;
    }

    private static void AppendResult(string label, List<string> problems, string warning)
    {
        Details.AppendLine(label + " problems=" + problems.Count + " pass=" + (problems.Count == 0));
        Details.AppendLine(label + " warning=" + (warning ?? string.Empty));
        for (var i = 0; i < problems.Count; i++) Details.AppendLine(label + " problem: " + problems[i]);
    }

    private static void AppendVariant(string name, List<string> problems, string warning, string expectedFragment)
    {
        Details.AppendLine();
        Details.AppendLine("VARIANT " + name + " problems=" + problems.Count + " pass=" + (problems.Count == 0));
        Details.AppendLine("VARIANT " + name + " warning=" + (warning ?? string.Empty));
        for (var i = 0; i < problems.Count; i++) Details.AppendLine("VARIANT " + name + " problem: " + problems[i]);
        Details.AppendLine("VARIANT " + name + " namesExpectedProblem=" + ProblemsContain(problems, expectedFragment));
    }

    private static void SaveReport(string projectRoot)
    {
        var path = Path.Combine(projectRoot, ReportRelativePath);
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        File.WriteAllText(path, Details.ToString());
    }
}
#endif
