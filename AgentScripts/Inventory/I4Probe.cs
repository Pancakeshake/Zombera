using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using Zombera.Inventory;
using Zombera.Interaction;

namespace Zombera.AgentProbes
{
    /// <summary>
    ///     I4 slot probe. <see cref="Snapshot" /> writes every registered container plus per-kind legacy
    ///     coverage and the registered interaction providers; <see cref="Compare" /> checks a stream-out/in
    ///     pair. <c>run_script</c> passes no arguments, so use the parameterless entries:
    ///     <code>
    /// unity command run_script --project-path A:\Zombera --file AgentScripts/Inventory/I4Probe.cs --entry Zombera.AgentProbes.I4Probe.SnapshotA
    /// unity command run_script --project-path A:\Zombera --file AgentScripts/Inventory/I4Probe.cs --entry Zombera.AgentProbes.I4Probe.SnapshotB
    /// unity command run_script --project-path A:\Zombera --file AgentScripts/Inventory/I4Probe.cs --entry Zombera.AgentProbes.I4Probe.CompareAB
    ///     </code>
    /// </summary>
    public static class I4Probe
    {
        private const string OutDir = "artifacts/inventory-probe";

        [Serializable]
        public sealed class SnapshotData
        {
            public string label;
            public string takenUtc;
            public int containerCount;
            public ContainerRow[] containers;
            public KindRow[] kinds;
            public ProviderRow[] providers;
            public int legacyActive;
            public int legacyRegistered;
        }

        [Serializable]
        public sealed class ContainerRow
        {
            public string id;
            public string kind;
            public float x;
            public float y;
            public float z;
            public string owner;
            public bool touched;
        }

        [Serializable]
        public sealed class KindRow
        {
            public string kind;
            public int registered;
            public int legacyActive;
            public int legacyRegistered;
        }

        [Serializable]
        public sealed class ProviderRow
        {
            public string kind;
            public int priority;
            public string type;
        }

        [Serializable]
        public sealed class CompareData
        {
            public string first;
            public string second;
            public bool pass;
            public bool sameIds;
            public bool samePositions;
            public bool coverageEqual;
            public bool containerProvider;
            public string[] mismatches;
        }

        /// <summary>Parameterless entry: <see cref="Snapshot" /> with label <c>a</c>.</summary>
        public static string SnapshotA() => Snapshot("a");

        /// <summary>Parameterless entry: <see cref="Snapshot" /> with label <c>b</c>.</summary>
        public static string SnapshotB() => Snapshot("b");

        /// <summary>Parameterless entry: <see cref="Compare" /> of snapshots <c>a</c> and <c>b</c>.</summary>
        public static string CompareAB() => Compare("a", "b");

        /// <summary>Writes one snapshot and returns its path.</summary>
        public static string Snapshot(string label)
        {
            var snapshot = BuildSnapshot(label);
            var path = Path.Combine(ResolveOutDir(), SafeName(label) + ".txt");
            File.WriteAllText(path, WriteSnapshotText(snapshot), new UTF8Encoding(false));
            Debug.Log("[I4Probe] snapshot -> " + path + " (" + snapshot.containerCount + " container(s))");
            return path;
        }

        /// <summary>Compares two saved snapshots and writes <c>compare-&lt;a&gt;-&lt;b&gt;.txt</c>.</summary>
        public static string Compare(string firstLabel, string secondLabel)
        {
            var first = Load(firstLabel);
            var second = Load(secondLabel);
            var mismatches = new List<string>(8);

            var sameIds = SameIds(first, second, mismatches);
            var samePositions = SamePositions(first, second, mismatches);
            var coverageEqual = CoverageEqual(first, second, mismatches);
            var containerProvider = HasContainerProvider(first) && HasContainerProvider(second);

            if (!containerProvider) mismatches.Add("missing a 'container' provider at priority 200");

            var result = new CompareData
            {
                first = firstLabel,
                second = secondLabel,
                pass = sameIds && samePositions && coverageEqual && containerProvider,
                sameIds = sameIds,
                samePositions = samePositions,
                coverageEqual = coverageEqual,
                containerProvider = containerProvider,
                mismatches = mismatches.ToArray()
            };

            var path = Path.Combine(ResolveOutDir(), "compare-" + SafeName(firstLabel) + "-" +
                                                     SafeName(secondLabel) + ".txt");
            File.WriteAllText(path, WriteCompareText(result), new UTF8Encoding(false));
            Debug.Log("[I4Probe] compare -> " + path + " pass=" + result.pass);
            return path;
        }

        private static SnapshotData BuildSnapshot(string label)
        {
            var registry = InventoryRuntime.Registry;
            var kindCounts = new Dictionary<ContainerKind, int>();
            var legacyActive = new Dictionary<ContainerKind, int>();
            var legacyRegistered = new Dictionary<ContainerKind, int>();
            var rows = new List<ContainerRow>(registry.Count);

            foreach (var record in registry.All)
            {
                rows.Add(new ContainerRow
                {
                    id = record.ContainerId,
                    kind = record.Kind.ToString(),
                    x = record.Position.X,
                    y = record.Position.Y,
                    z = record.Position.Z,
                    owner = record.Owner.ToString(),
                    touched = record.Touched
                });
            }

            InventoryWorld.CopyKindCounts(kindCounts);

            var active = LootContainer.Active;
            var activeCount = 0;
            var registeredCount = 0;
            for (var i = 0; i < active.Count; i++)
            {
                var legacy = active[i];
                if (legacy == null) continue;
                activeCount++;

                var registered = registry.TryGet(legacy.ContainerId, out var record);
                var kind = registered ? record.Kind : legacy.Kind;
                Increment(legacyActive, kind);
                if (registered)
                {
                    registeredCount++;
                    Increment(legacyRegistered, kind);
                }
            }

            return new SnapshotData
            {
                label = label,
                takenUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                containerCount = rows.Count,
                containers = rows.ToArray(),
                kinds = BuildKindRows(kindCounts, legacyActive, legacyRegistered),
                providers = BuildProviderRows(),
                legacyActive = activeCount,
                legacyRegistered = registeredCount
            };
        }

        private static KindRow[] BuildKindRows(
            Dictionary<ContainerKind, int> registered,
            Dictionary<ContainerKind, int> legacyActive,
            Dictionary<ContainerKind, int> legacyRegistered)
        {
            var kinds = new List<ContainerKind>();
            foreach (ContainerKind kind in Enum.GetValues(typeof(ContainerKind)))
            {
                if (registered.ContainsKey(kind) || legacyActive.ContainsKey(kind))
                {
                    kinds.Add(kind);
                }
            }

            kinds.Sort();
            var rows = new KindRow[kinds.Count];
            for (var i = 0; i < kinds.Count; i++)
            {
                var kind = kinds[i];
                registered.TryGetValue(kind, out var recordCount);
                legacyActive.TryGetValue(kind, out var activeCount);
                legacyRegistered.TryGetValue(kind, out var registeredLegacy);
                rows[i] = new KindRow
                {
                    kind = kind.ToString(),
                    registered = recordCount,
                    legacyActive = activeCount,
                    legacyRegistered = registeredLegacy
                };
            }

            return rows;
        }

        private static ProviderRow[] BuildProviderRows()
        {
            var field = typeof(InteractionTargetRegistry).GetField(
                "Providers",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            var providers = field != null
                ? field.GetValue(null) as IInteractionTargetProvider[]
                : null;
            if (providers == null) return Array.Empty<ProviderRow>();

            var rows = new List<ProviderRow>(providers.Length);
            for (var i = 0; i < providers.Length; i++)
            {
                var provider = providers[i];
                if (provider == null) continue;
                rows.Add(new ProviderRow
                {
                    kind = provider.Kind,
                    priority = provider.Priority,
                    type = provider.GetType().Name
                });
            }

            return rows.ToArray();
        }

        private static bool SameIds(SnapshotData first, SnapshotData second, List<string> mismatches)
        {
            var a = new HashSet<string>(StringComparer.Ordinal);
            var b = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < first.containers.Length; i++) a.Add(first.containers[i].id);
            for (var i = 0; i < second.containers.Length; i++) b.Add(second.containers[i].id);

            var same = a.SetEquals(b);
            if (!same) mismatches.Add("registered id sets differ: " + a.Count + " vs " + b.Count);
            return same;
        }

        // Keyed by id: some containers sit within 1 cm of each other, so a position key collides and its winner
        // depends on registration order, which differs between sessions.
        private static bool SamePositions(SnapshotData first, SnapshotData second, List<string> mismatches)
        {
            var positionById = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var i = 0; i < first.containers.Length; i++)
            {
                positionById[first.containers[i].id] = PositionKey(first.containers[i]);
            }

            var same = true;
            for (var i = 0; i < second.containers.Length; i++)
            {
                var row = second.containers[i];
                if (!positionById.TryGetValue(row.id, out var expected)) continue;
                var actual = PositionKey(row);
                if (string.Equals(expected, actual, StringComparison.Ordinal)) continue;
                same = false;
                mismatches.Add("position changed: " + row.id + " " + expected + " -> " + actual);
            }

            return same;
        }

        private static bool CoverageEqual(SnapshotData first, SnapshotData second, List<string> mismatches)
        {
            var byKind = new Dictionary<string, KindRow>(StringComparer.Ordinal);
            for (var i = 0; i < first.kinds.Length; i++) byKind[first.kinds[i].kind] = first.kinds[i];

            var same = true;
            for (var i = 0; i < second.kinds.Length; i++)
            {
                var b = second.kinds[i];
                if (!byKind.TryGetValue(b.kind, out var a)) continue;
                if (a.legacyActive == b.legacyActive && a.legacyRegistered == b.legacyRegistered) continue;
                same = false;
                mismatches.Add("legacy coverage changed for " + b.kind + ": active " + a.legacyActive +
                               "->" + b.legacyActive + ", registered " + a.legacyRegistered + "->" +
                               b.legacyRegistered);
            }

            return same;
        }

        private static bool HasContainerProvider(SnapshotData snapshot)
        {
            for (var i = 0; i < snapshot.providers.Length; i++)
            {
                var provider = snapshot.providers[i];
                if (string.Equals(provider.kind, "container", StringComparison.Ordinal) &&
                    provider.priority == 200)
                {
                    return true;
                }
            }

            return false;
        }

        private static SnapshotData Load(string label)
        {
            var path = Path.Combine(ResolveOutDir(), SafeName(label) + ".txt");
            if (!File.Exists(path)) throw new FileNotFoundException("Missing snapshot: " + path);
            return ReadSnapshotText(File.ReadAllLines(path));
        }

        // Plain text, not JsonUtility: under run_script these types live in an in-memory assembly and
        // JsonUtility writes only their scalar fields, so the row arrays vanished from the file and
        // Compare then threw on null rows.
        private static string WriteSnapshotText(SnapshotData data)
        {
            var text = new StringBuilder();
            AppendRow(text, "meta", data.label, data.takenUtc, Int(data.containerCount), Int(data.legacyActive),
                Int(data.legacyRegistered));
            foreach (var row in data.containers)
                AppendRow(text, "c", row.id, row.kind, Num(row.x), Num(row.y), Num(row.z), row.owner,
                    row.touched ? "1" : "0");
            foreach (var row in data.kinds)
                AppendRow(text, "k", row.kind, Int(row.registered), Int(row.legacyActive), Int(row.legacyRegistered));
            foreach (var row in data.providers)
                AppendRow(text, "p", row.kind, Int(row.priority), row.type);
            return text.ToString();
        }

        private static SnapshotData ReadSnapshotText(string[] lines)
        {
            var data = new SnapshotData();
            var containers = new List<ContainerRow>();
            var kinds = new List<KindRow>();
            var providers = new List<ProviderRow>();
            foreach (var line in lines)
            {
                var f = line.Split('\t');
                switch (f[0])
                {
                    case "meta":
                        data.label = f[1];
                        data.takenUtc = f[2];
                        data.containerCount = ParseInt(f[3]);
                        data.legacyActive = ParseInt(f[4]);
                        data.legacyRegistered = ParseInt(f[5]);
                        break;
                    case "c":
                        containers.Add(new ContainerRow
                        {
                            id = f[1], kind = f[2], x = ParseNum(f[3]), y = ParseNum(f[4]), z = ParseNum(f[5]),
                            owner = f[6], touched = f[7] == "1"
                        });
                        break;
                    case "k":
                        kinds.Add(new KindRow
                        {
                            kind = f[1], registered = ParseInt(f[2]), legacyActive = ParseInt(f[3]),
                            legacyRegistered = ParseInt(f[4])
                        });
                        break;
                    case "p":
                        providers.Add(new ProviderRow { kind = f[1], priority = ParseInt(f[2]), type = f[3] });
                        break;
                }
            }

            data.containers = containers.ToArray();
            data.kinds = kinds.ToArray();
            data.providers = providers.ToArray();
            return data;
        }

        private static string WriteCompareText(CompareData result)
        {
            var text = new StringBuilder();
            AppendRow(text, "compare", result.first, result.second);
            AppendRow(text, "pass", result.pass ? "1" : "0");
            AppendRow(text, "sameIds", result.sameIds ? "1" : "0");
            AppendRow(text, "samePositions", result.samePositions ? "1" : "0");
            AppendRow(text, "coverageEqual", result.coverageEqual ? "1" : "0");
            AppendRow(text, "containerProvider", result.containerProvider ? "1" : "0");
            foreach (var mismatch in result.mismatches) AppendRow(text, "mismatch", mismatch);
            return text.ToString();
        }

        private static void AppendRow(StringBuilder text, params string[] fields)
        {
            for (var i = 0; i < fields.Length; i++)
            {
                if (i > 0) text.Append('\t');
                text.Append((fields[i] ?? string.Empty).Replace('\t', ' ').Replace('\n', ' '));
            }

            text.Append('\n');
        }

        private static string Int(int value) => value.ToString(CultureInfo.InvariantCulture);
        private static string Num(float value) => value.ToString("R", CultureInfo.InvariantCulture);
        private static int ParseInt(string value) => int.Parse(value, CultureInfo.InvariantCulture);
        private static float ParseNum(string value) => float.Parse(value, CultureInfo.InvariantCulture);

        private static string PositionKey(ContainerRow row)
        {
            return row.x.ToString("F2", CultureInfo.InvariantCulture) + "," +
                   row.y.ToString("F2", CultureInfo.InvariantCulture) + "," +
                   row.z.ToString("F2", CultureInfo.InvariantCulture);
        }

        private static void Increment(Dictionary<ContainerKind, int> counts, ContainerKind kind)
        {
            counts.TryGetValue(kind, out var count);
            counts[kind] = count + 1;
        }

        private static string ResolveOutDir()
        {
            var root = Directory.GetParent(Application.dataPath);
            var path = Path.Combine(root != null ? root.FullName : Application.dataPath, OutDir);
            Directory.CreateDirectory(path);
            return path;
        }

        private static string SafeName(string label)
        {
            var builder = new StringBuilder(label ?? "run");
            for (var i = 0; i < builder.Length; i++)
            {
                var c = builder[i];
                if (!char.IsLetterOrDigit(c) && c != '-' && c != '_') builder[i] = '_';
            }

            return builder.Length == 0 ? "run" : builder.ToString();
        }
    }
}
