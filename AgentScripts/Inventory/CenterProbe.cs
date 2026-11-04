using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using Zombera.Inventory;

namespace Zombera.AgentProbes
{
    /// <summary>
    ///     Body-centre slot probe (play mode, read-only). Takes no fixed home: it reads whichever houses are
    ///     loaded, because the home can change between sessions. <see cref="Run" /> reports containers per house,
    ///     the root-close pairs, centres that disagree with a fresh resolve, and whether the stored ids of an old
    ///     home still name the same kind of container.
    /// </summary>
    public static class CenterProbe
    {
        private const string OutFile = "artifacts/inventory-probe/center.txt";
        private const string OldHomeFile = "A:/Zombera/.claude/worktrees/inventory-storage-487385/artifacts/inventory/slot/a.txt";
        private const float CloseRootMetres = 0.03f;
        private const float StaleCenterMetres = 0.01f;
        private const float FarCenterMetres = 3f;
        private const float StackedHeightMetres = 1f;

        public static string Run()
        {
            var rows = Collect();
            var text = new StringBuilder();
            var perHouse = new SortedDictionary<string, int>(StringComparer.Ordinal);
            var failures = 0;
            var noRenderer = 0;
            foreach (var row in rows)
            {
                perHouse.TryGetValue(HouseKey(row.ContainerId), out var count);
                perHouse[HouseKey(row.ContainerId)] = count + 1;
                failures += CheckCenter(row, text, ref noRenderer);
            }

            foreach (var house in perHouse) text.Append("house\t").Append(house.Key).Append('\t').Append(house.Value).Append('\n');

            var pairs = 0;
            var pairsApart = 0;
            ReportClosePairs(rows, text, ref pairs, ref pairsApart);
            var kindsChanged = ReportOldHome(rows, text, out var oldStored, out var oldLoaded);

            var pass = rows.Count > 0 && failures == 0 && pairsApart == pairs && kindsChanged == 0;
            var summary = (pass ? "PASS" : "FAIL") + " containers=" + rows.Count + " houses=" + perHouse.Count +
                          " badCenters=" + failures + " noRenderer=" + noRenderer + " closePairs=" + pairs +
                          " pairsApart=" + pairsApart + " oldHomeStored=" + oldStored + " oldHomeLoaded=" + oldLoaded +
                          " oldHomeKindsChanged=" + kindsChanged + " playerOwned=" + PlayerOwnedHouses(rows);
            text.Insert(0, summary + "\n");
            File.WriteAllText(ResolveOutFile(), text.ToString(), new UTF8Encoding(false));
            return summary;
        }

        private static List<ContainerBehaviour> Collect()
        {
            var rows = new List<ContainerBehaviour>(ContainerBehaviour.Active.Count);
            foreach (var behaviour in ContainerBehaviour.Active)
            {
                if (behaviour != null && behaviour.IsRegistered) rows.Add(behaviour);
            }

            return rows;
        }

        private static int CheckCenter(ContainerBehaviour row, StringBuilder text, ref int noRenderer)
        {
            var hasRenderer = ContainerBehaviour.TryResolveWorldCenter(row.transform, out var fresh);
            if (!hasRenderer) noRenderer++;

            var stored = row.WorldCenter;
            var rootOffset = Flat(stored, row.transform.position);
            var stale = Flat(stored, fresh) > StaleCenterMetres;
            var far = rootOffset > FarCenterMetres;
            text.Append("c\t").Append(row.ContainerId).Append('\t').Append(row.Kind).Append("\trootOffset=")
                .Append(Num(rootOffset)).Append("\trenderer=").Append(hasRenderer ? '1' : '0').Append('\n');
            if (!stale && !far) return 0;

            text.Append("bad\t").Append(row.ContainerId).Append(stale ? "\tstale fresh=" + fresh : string.Empty)
                .Append(far ? "\tfar stored=" + stored : string.Empty).Append('\n');
            return 1;
        }

        private static void ReportClosePairs(List<ContainerBehaviour> rows, StringBuilder text, ref int pairs, ref int pairsApart)
        {
            for (var i = 0; i < rows.Count; i++)
            {
                for (var j = i + 1; j < rows.Count; j++)
                {
                    var rootGap = Flat(rows[i].transform.position, rows[j].transform.position);
                    if (rootGap > CloseRootMetres) continue;

                    var centerGap = Flat(rows[i].WorldCenter, rows[j].WorldCenter);
                    pairs++;
                    // A base and a wall cabinet can share a floor spot; height is what separates them.
                    var heightGap = Mathf.Abs(rows[i].WorldCenter.y - rows[j].WorldCenter.y);
                    if (centerGap > rootGap || heightGap > StackedHeightMetres) pairsApart++;
                    text.Append("pair\theight=").Append(Num(heightGap)).Append('\t').Append(rows[i].ContainerId).Append('\t').Append(rows[j].ContainerId)
                        .Append("\troots=").Append(Num(rootGap)).Append("\tcentres=").Append(Num(centerGap)).Append('\n');
                }
            }
        }

        // A save keeps the contents under the id, so an id that now names another kind would hand them to the wrong prop.
        private static int ReportOldHome(List<ContainerBehaviour> rows, StringBuilder text, out int stored, out int loaded)
        {
            stored = 0;
            loaded = 0;
            var changed = 0;
            if (!File.Exists(OldHomeFile)) return 0;

            var current = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var row in rows) current[row.ContainerId] = row.Kind.ToString();

            foreach (var line in File.ReadAllLines(OldHomeFile))
            {
                var fields = line.Split('\t');
                if (fields[0] != "c") continue;
                stored++;
                if (!current.TryGetValue(fields[1], out var kind)) continue;
                loaded++;
                if (kind == fields[2]) continue;
                changed++;
                text.Append("oldKind\t").Append(fields[1]).Append('\t').Append(fields[2]).Append("->").Append(kind).Append('\n');
            }

            return changed;
        }

        // The session's home is whichever house the player owns, so it needs no key from an earlier world.
        private static string PlayerOwnedHouses(List<ContainerBehaviour> rows)
        {
            var owned = new SortedDictionary<string, int>(StringComparer.Ordinal);
            foreach (var row in rows)
            {
                if (!row.Owner.ToString().StartsWith("Player", StringComparison.Ordinal)) continue;
                owned.TryGetValue(HouseKey(row.ContainerId), out var count);
                owned[HouseKey(row.ContainerId)] = count + 1;
            }

            var text = new StringBuilder();
            foreach (var house in owned) text.Append(house.Key).Append('=').Append(house.Value).Append(' ');
            return text.Length == 0 ? "none" : text.ToString().TrimEnd();
        }

        private static string HouseKey(string containerId)
        {
            var end = containerId.LastIndexOf(':');
            return end > 0 ? containerId.Substring(0, end) : containerId;
        }

        private static float Flat(Vector3 a, Vector3 b)
        {
            a.y = 0f;
            b.y = 0f;
            return Vector3.Distance(a, b);
        }

        private static string Num(float value) => value.ToString("F4", CultureInfo.InvariantCulture);

        private static string ResolveOutFile()
        {
            var path = Path.Combine(Directory.GetParent(Application.dataPath).FullName, OutFile);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            return path;
        }
    }
}
