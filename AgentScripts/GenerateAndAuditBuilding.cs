using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using Zombera.BuildingSystem;
using Zombera.Editor;
using Object = UnityEngine.Object;

namespace AgentScripts
{
    /// <summary>
    /// Generates ONE building through the production generator, audits the SAVED prefab, then deletes it so
    /// the production catalogue is untouched.
    /// </summary>
    /// <remarks>
    ///     Two lessons are baked into how this reports, because both cost real time here.
    ///     <para>
    ///     FIRST, the live object graph can only say a component is PRESENT; it cannot say where it came
    ///     from. A component can be inherited from a nested prefab instance without appearing in the
    ///     building's own YAML at all, which is why this also reads the file and lists the nested
    ///     m_SourcePrefab guids.
    ///     </para>
    ///     <para>
    ///     SECOND, a removal is recorded as ONE entry in m_RemovedComponents keyed by the fileID of the
    ///     component in its SOURCE prefab. Counting block headers is therefore meaningless — the fileID has
    ///     to be matched against the source prefab's own components, which is what <see cref="ReportRemovals" />
    ///     does. It is how "Door was removed but its AudioSource was not" was finally established.
    ///     </para>
    /// </remarks>
    public static class GenerateAndAuditBuilding
    {
        private const string ThirdPartyDoorTypeName = "DoorScript.Door";

        public static void Run()
        {
            var sb = new StringBuilder();

            // Capture the props pass's own log so the interior/exterior door counts it reports can be
            // summarised. Those counts are the only observable proof that CollectDoorPositions now finds
            // interior doorways — the lists themselves live in private per-room context that does not
            // survive the call.
            var exteriorDoors = 0;
            var interiorDoors = 0;
            var roomsWithDoors = 0;
            var propsLines = 0;

            Application.logMessageReceived += (condition, stackTrace, type) =>
            {
                _ = stackTrace;
                _ = type;
                if (condition == null) return;
                if (condition.IndexOf("[Props] Room", StringComparison.Ordinal) < 0) return;

                propsLines++;

                var m = System.Text.RegularExpressions.Regex.Match(
                    condition, @"(\d+) exterior, (\d+) interior");
                if (!m.Success) return;

                var e = int.Parse(m.Groups[1].Value);
                var i = int.Parse(m.Groups[2].Value);
                exteriorDoors += e;
                interiorDoors += i;
                if (i > 0) roomsWithDoors++;
            };

            var settings = new GeneratorSettings
            {
                BuildingCategoryOverride = Zombera.World.City.CityDistrictType.Residential,
                UseManualGeneration = true,
                FloorCount = 1,
                GroundDoorCount = 1,
                FixedWidthCells = 5,
                FixedDepthCells = 5,
                MinRoomsPerFloor = 4,
                MaxRoomsPerFloor = 5,
                WindowChance = 0.6f,
                UseFixedRandomSeed = true,
                RandomSeed = 424242,
                GenerateProxyPrefab = false,
                RoomSettings = Load<RoomSettings>(
                    "Assets/02_Shared/ScriptableObjects/Buildings/Rooms/RoomSettings.asset"),
                KitConfig = Load<BuildingKitConfig>(
                    "Assets/02_Shared/ScriptableObjects/Buildings/BuildingKitConfig.asset")
            };

            sb.AppendLine("GenerateProxyPrefab requested = " + settings.GenerateProxyPrefab);

            var path = ModularSingleLevelHouseGeneratorTool.Generate(settings);
            sb.AppendLine("generated = " + (string.IsNullOrEmpty(path) ? "(FAILED)" : path));

            if (string.IsNullOrEmpty(path))
            {
                Write(sb);
                return;
            }

            // A proxy can still appear if the settings clone drops the flag, so record what actually happened.
            var proxySibling = path.Replace("Buildings_Modular_Complete", "Proxies/Buildings_Complete")
                                    .Replace(".prefab", "_Proxy.prefab");
            sb.AppendLine("proxy folder sibling exists = " + System.IO.File.Exists(proxySibling));

            // Re-read from disk: anything asserted from the in-memory hierarchy could be an artifact of
            // generation that never survived the save.
            AssetDatabase.Refresh();
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
            {
                sb.AppendLine("RELOAD FAILED");
                Write(sb);
                return;
            }

            AuditLiveObjectGraph(prefab, sb);
            ReportSavedFile(path, sb);

            sb.AppendLine();
            sb.AppendLine("=== props pass door clearances (from its own log) ===");
            sb.AppendLine("  rooms reporting a door clearance : " + propsLines);
            sb.AppendLine("  exterior door entries total      : " + exteriorDoors);
            sb.AppendLine("  INTERIOR doorway entries total   : " + interiorDoors);
            sb.AppendLine("  rooms with >=1 interior doorway  : " + roomsWithDoors);
            sb.AppendLine(interiorDoors > 0
                ? "  VERDICT: interior doorways ARE now collected - the clearance fix is live."
                : "  VERDICT: still zero interior doorways - fix is not reaching the props pass.");

            var rawOut = System.IO.Path.Combine(
                System.IO.Directory.GetCurrentDirectory(), "artifacts", "probe-building.prefab.txt");
            System.IO.File.Copy(path, rawOut, true);
            sb.AppendLine();
            sb.AppendLine("raw prefab copied to " + rawOut);

            sb.AppendLine();
            sb.AppendLine("cleanup: DeleteAsset(" + path + ") -> " + AssetDatabase.DeleteAsset(path));

            Write(sb);
        }

        // ── live graph ────────────────────────────────────────────────────────────

        private static void AuditLiveObjectGraph(GameObject prefab, StringBuilder sb)
        {
            sb.AppendLine();
            sb.AppendLine("=== live object graph: " + prefab.name + " ===");

            var controllers = prefab.GetComponentsInChildren<DoorController>(true);
            var healths = prefab.GetComponentsInChildren<DoorHealth>(true);
            var blockers = prefab.GetComponentsInChildren<DoorBlocker>(true);
            var obstacles = prefab.GetComponentsInChildren<NavMeshObstacle>(true);
            var windows = prefab.GetComponentsInChildren<BreakableWindow>(true);

            sb.AppendLine("DOORS  DoorController=" + controllers.Length + " DoorHealth=" + healths.Length
                          + " DoorBlocker=" + blockers.Length + " NavMeshObstacle=" + obstacles.Length);

            foreach (var controller in controllers)
                sb.AppendLine("  " + Path(controller.transform) + "  swingSign=" + controller.SwingSign);

            foreach (var obstacle in obstacles)
                sb.AppendLine("  obstacle on " + Path(obstacle.transform) + " shape=" + obstacle.shape
                              + " carving=" + obstacle.carving + " size=" + obstacle.size.ToString("F2")
                              + " center=" + obstacle.center.ToString("F2"));

            var thirdParty = 0;
            var audio = 0;
            foreach (var component in prefab.GetComponentsInChildren<Component>(true))
            {
                if (component == null) continue;
                if (component.GetType().FullName == ThirdPartyDoorTypeName) thirdParty++;
                if (component is AudioSource) audio++;
            }

            sb.AppendLine("  DoorScript.Door live count = " + thirdParty);
            sb.AppendLine("  AudioSource live count     = " + audio);

            sb.AppendLine();
            sb.AppendLine("WINDOWS  BreakableWindow=" + windows.Length);
            foreach (var window in windows)
            {
                var so = new SerializedObject(window);
                var collider = so.FindProperty("apertureCollider")?.objectReferenceValue as Collider;

                sb.AppendLine("  " + Path(window.transform));
                sb.AppendLine("      closedPane       = "
                              + Name(so.FindProperty("closedPane")?.objectReferenceValue));
                sb.AppendLine("      crackedPane      = "
                              + Name(so.FindProperty("crackedPanePrefab")?.objectReferenceValue));
                sb.AppendLine("      brokenPane       = "
                              + Name(so.FindProperty("brokenPanePrefab")?.objectReferenceValue));
                sb.AppendLine("      apertureCollider = "
                              + (collider == null
                                  ? "*** NULL — a broken window would NOT be enterable ***"
                                  : collider.GetType().Name + " on '" + Path(collider.transform)
                                    + "' enabled=" + collider.enabled));
            }
        }

        // ── saved file ────────────────────────────────────────────────────────────

        private static void ReportSavedFile(string path, StringBuilder sb)
        {
            sb.AppendLine();
            sb.AppendLine("=== saved file: " + path + " ===");

            var text = System.IO.File.ReadAllText(path);
            sb.AppendLine("  bytes = " + text.Length);

            // Which MonoBehaviour scripts the file actually references. A stripped third-party component
            // disappears from this table; a script that is merely "missing" would still appear as a guid.
            var scriptGuids = new Dictionary<string, int>();
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(
                         text, @"m_Script:\s*\{fileID:\s*\d+,\s*guid:\s*([0-9a-f]{32})"))
            {
                scriptGuids[m.Groups[1].Value] =
                    scriptGuids.TryGetValue(m.Groups[1].Value, out var n) ? n + 1 : 1;
            }

            sb.AppendLine("  distinct m_Script guids: " + scriptGuids.Count);
            foreach (var kv in scriptGuids)
            {
                var assetPath = AssetDatabase.GUIDToAssetPath(kv.Key);
                var script = AssetDatabase.LoadAssetAtPath<MonoScript>(assetPath);
                sb.AppendLine("    x" + kv.Value + "  "
                              + (script != null ? script.GetClass()?.FullName ?? "(no class)" : "(unresolved)")
                              + "   " + assetPath);
            }

            // A built-in component (AudioSource, NavMeshObstacle) has no m_Script guid, so it is invisible
            // to the table above. Counting its YAML class id is the only way to see it in the file.
            sb.AppendLine("  AudioSource YAML blocks (!u!82) stored directly: "
                          + System.Text.RegularExpressions.Regex.Matches(text, @"!u!82").Count);

            ReportRemovals(text, sb);
            ReportNestedSources(text, sb);
        }

        /// <summary>
        ///     Resolves each nested instance's m_RemovedComponents entry against its SOURCE prefab, so the
        ///     report names the component that was actually stripped instead of printing a bare fileID.
        /// </summary>
        private static void ReportRemovals(string text, StringBuilder sb)
        {
            sb.AppendLine();
            sb.AppendLine("  --- component removals, resolved against their source prefabs ---");

            var blockPattern = new System.Text.RegularExpressions.Regex(
                @"m_RemovedComponents:\n((?:  - \{fileID: -?\d+, guid: [0-9a-f]{32}, type: \d+\}\n)*)"
                + @"(?:  - \{fileID: -?\d+\}\n)*m_RemovedGameObjects: \[\]\n"
                + @"(?:[\s\S]{0,4000}?)m_SourcePrefab: \{fileID: 100100000, guid: ([0-9a-f]{32})");

            var found = 0;
            foreach (System.Text.RegularExpressions.Match m in blockPattern.Matches(text))
            {
                var entries = m.Groups[1].Value.Trim();
                if (entries.Length == 0) continue;

                found++;
                var sourceGuid = m.Groups[2].Value;
                var sourcePath = AssetDatabase.GUIDToAssetPath(sourceGuid);
                sb.AppendLine("    nested instance of " + sourcePath);

                var sourceText = string.IsNullOrEmpty(sourcePath) || !System.IO.File.Exists(sourcePath)
                    ? null
                    : System.IO.File.ReadAllText(sourcePath);

                foreach (System.Text.RegularExpressions.Match entry in System.Text.RegularExpressions.Regex.Matches(
                             entries, @"fileID: (-?\d+), guid: ([0-9a-f]{32})"))
                {
                    var fileId = entry.Groups[1].Value;
                    sb.AppendLine("      removed fileID " + fileId + " -> "
                                  + (sourceText == null
                                      ? "(source unreadable)"
                                      : DescribeFileId(sourceText, fileId)));
                }
            }

            if (found == 0)
                sb.AppendLine("    (none)");
        }

        /// <summary>Finds which YAML block in a source prefab owns a fileID and names its type.</summary>
        private static string DescribeFileId(string sourceText, string fileId)
        {
            var m = System.Text.RegularExpressions.Regex.Match(
                sourceText, @"--- !u!(\d+) &" + fileId + @"(?: stripped)?\r?\n(\w+):");
            if (!m.Success) return "(fileID not found in source)";

            var classId = m.Groups[1].Value;
            var typeName = m.Groups[2].Value;

            if (classId == "82") return "AudioSource";
            if (classId == "114") return "MonoBehaviour (a script component)";
            return typeName + " (class " + classId + ")";
        }

        private static void ReportNestedSources(string text, StringBuilder sb)
        {
            sb.AppendLine();
            sb.AppendLine("  --- nested source prefabs (which components are INHERITED, not stored here) ---");

            var guids = new Dictionary<string, int>();
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(
                         text, @"m_SourcePrefab: \{fileID: 100100000, guid: ([0-9a-f]{32})"))
            {
                guids[m.Groups[1].Value] = guids.TryGetValue(m.Groups[1].Value, out var n) ? n + 1 : 1;
            }

            foreach (var kv in guids)
            {
                var srcPath = AssetDatabase.GUIDToAssetPath(kv.Key);
                var carriesAudio = false;
                if (!string.IsNullOrEmpty(srcPath) && System.IO.File.Exists(srcPath))
                    carriesAudio = System.IO.File.ReadAllText(srcPath).Contains("!u!82");

                sb.AppendLine("    x" + kv.Value + "  " + srcPath + "  carriesAudioSource=" + carriesAudio);
            }
        }

        // ── helpers ───────────────────────────────────────────────────────────────

        private static string Path(Transform t)
        {
            var s = t.name;
            var p = t.parent;
            var depth = 0;
            while (p != null && depth++ < 6) { s = p.name + "/" + s; p = p.parent; }
            return s;
        }

        private static string Name(Object o) => o == null ? "(null)" : o.name;

        private static T Load<T>(string path) where T : Object => AssetDatabase.LoadAssetAtPath<T>(path);

        private static void Write(StringBuilder sb)
        {
            var outPath = System.IO.Path.Combine(
                System.IO.Directory.GetCurrentDirectory(), "artifacts", "generate-audit.txt");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outPath));
            System.IO.File.WriteAllText(outPath, sb.ToString());
            Debug.Log("[GenerateAndAuditBuilding] wrote " + outPath);
        }
    }
}
