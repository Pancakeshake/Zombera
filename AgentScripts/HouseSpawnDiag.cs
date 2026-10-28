// Read-only PLAY-MODE diagnostic for "house spawn unavailable (no houses)": why does HouseRegistry hold no house near
// the player spawn? Reports the registry count, every HouseIdentity in the loaded scenes (active / with plan), the
// nearest houses to the player, and the nearest placed buildings (street-facing markers / proxy swaps) with whether
// each carries a HouseIdentity. One bounded pass of FindObjectsByType; writes one text file, changes nothing.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using Zombera.Characters;
using Zombera.Interiors;
using Zombera.World.City;
using Zombera.World.City.Interiors;

namespace AgentScripts
{
    public static class HouseSpawnDiag
    {
        private const string OutPath = @"A:\Zombera\artifacts\house-interior\apply\diag-houses.txt";
        private const int ListCount = 8;

        public static string Run()
        {
            var sb = new StringBuilder();
            var player = FindPlayer();
            var centre = player != null ? player.position : Vector3.zero;
            sb.AppendLine("utc=" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
            sb.AppendLine("isPlaying=" + Application.isPlaying + " player=" + (player != null ? player.name : "<none>") +
                          " pos=" + centre.ToString("F1"));
            sb.AppendLine("HouseRegistry.HouseCount=" + HouseRegistry.HouseCount);

            var near = new HouseHandle[Mathf.Max(16, HouseRegistry.HouseCount)];
            sb.AppendLine("FindHousesNear(120m)=" + HouseRegistry.FindHousesNear(centre, 120f, near) +
                          " FindHousesNear(1000m)=" + HouseRegistry.FindHousesNear(centre, 1000f, near));

            ReportIdentities(sb, centre);
            ReportMarkers(sb, centre);
            ReportProxySwaps(sb, centre);
            ReportTypeCounts(sb, "RoadGameplayService", "CityPrefabRoadNetworkBuilder", "WorldBuildingMaterializer",
                "TrafficSystem", "CivilianCrowdSystem");
            sb.AppendLine("loaded scenes: " + LoadedScenes());

            var text = sb.ToString();
            File.WriteAllText(OutPath, text);
            return text.Length > 1800 ? text.Substring(0, 1800) + "..." : text;
        }

        private static Transform FindPlayer()
        {
            var units = UnityEngine.Object.FindObjectsByType<UnitController>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            for (var i = 0; i < units.Length; i++)
                if (units[i] != null && units[i].Role == UnitRole.Player) return units[i].transform;
            return null;
        }

        private static void ReportIdentities(StringBuilder sb, Vector3 centre)
        {
            var all = UnityEngine.Object.FindObjectsByType<HouseIdentity>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            int active = 0, withPlan = 0;
            var rows = new List<(float d, string s)>();
            foreach (var h in all)
            {
                if (h.isActiveAndEnabled) active++;
                if (h.Plan != null && h.Plan.Plan != null) withPlan++;
                var d = FlatDistance(h.transform.position, centre);
                rows.Add((d, Fmt(d) + "  active=" + h.isActiveAndEnabled + " plan=" + (h.Plan != null) + "  " + Path(h.transform)));
            }

            sb.AppendLine("HouseIdentity total=" + all.Length + " activeAndEnabled=" + active + " withPlanData=" + withPlan);
            AppendNearest(sb, "nearest HouseIdentity", rows);
        }

        private static void ReportMarkers(StringBuilder sb, Vector3 centre)
        {
            var all = UnityEngine.Object.FindObjectsByType<CityBuildingStreetFacingMarker>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            var withHouse = 0;
            var rows = new List<(float d, string s)>();
            foreach (var m in all)
            {
                var has = m.GetComponentInParent<HouseIdentity>(true) != null || m.GetComponentInChildren<HouseIdentity>(true) != null;
                if (has) withHouse++;
                var d = FlatDistance(m.transform.position, centre);
                rows.Add((d, Fmt(d) + "  house=" + has + " active=" + m.gameObject.activeInHierarchy + "  " + Path(m.transform)));
            }

            sb.AppendLine("StreetFacingMarker total=" + all.Length + " withHouseIdentity=" + withHouse);
            AppendNearest(sb, "nearest placed buildings (markers)", rows);
        }

        private static void ReportProxySwaps(StringBuilder sb, Vector3 centre)
        {
            var all = UnityEngine.Object.FindObjectsByType<StreamedCityBuildingProxySwap>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            var rows = new List<(float d, string s)>();
            foreach (var p in all)
            {
                var d = FlatDistance(p.transform.position, centre);
                var has = p.GetComponentInParent<HouseIdentity>(true) != null || p.GetComponentInChildren<HouseIdentity>(true) != null;
                rows.Add((d, Fmt(d) + "  house=" + has + "  " + Path(p.transform)));
            }

            sb.AppendLine("StreamedCityBuildingProxySwap total=" + all.Length);
            AppendNearest(sb, "nearest proxy swaps", rows);
        }

        /// <summary>For GrandPlan: do the city's road objects exist in this world at all? Types resolved by name.</summary>
        private static void ReportTypeCounts(StringBuilder sb, params string[] typeNames)
        {
            sb.AppendLine("-- runtime type counts (include inactive) --");
            foreach (var name in typeNames)
            {
                var type = FindType(name);
                if (type == null)
                {
                    sb.AppendLine("  " + name + ": TYPE NOT FOUND");
                    continue;
                }

                var found = UnityEngine.Object.FindObjectsByType(type, FindObjectsInactive.Include, FindObjectsSortMode.None);
                var activeCount = 0;
                foreach (var o in found)
                    if (o is Behaviour b && b.isActiveAndEnabled) activeCount++;
                sb.AppendLine("  " + type.FullName + ": total=" + found.Length + " activeAndEnabled=" + activeCount);
            }
        }

        private static Type FindType(string name)
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] types;
                try { types = asm.GetTypes(); }
                catch (System.Reflection.ReflectionTypeLoadException e) { types = e.Types; }

                foreach (var t in types)
                    if (t != null && t.Name == name && typeof(UnityEngine.Object).IsAssignableFrom(t)) return t;
            }

            return null;
        }

        private static string LoadedScenes()
        {
            var parts = new List<string>();
            for (var i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
            {
                var s = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                parts.Add(s.name + "(roots=" + (s.isLoaded ? s.rootCount : -1) + ")");
            }

            return string.Join(", ", parts);
        }

        private static void AppendNearest(StringBuilder sb, string title, List<(float d, string s)> rows)
        {
            rows.Sort((a, b) => a.d.CompareTo(b.d));
            sb.AppendLine("-- " + title + " --");
            for (var i = 0; i < rows.Count && i < ListCount; i++) sb.AppendLine("  " + rows[i].s);
        }

        private static float FlatDistance(Vector3 a, Vector3 b)
        {
            var dx = a.x - b.x;
            var dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        private static string Fmt(float d) => d.ToString("0.0", CultureInfo.InvariantCulture).PadLeft(8) + " m";

        private static string Path(Transform t)
        {
            var path = t.name;
            for (var p = t.parent; p != null; p = p.parent) path = p.name + "/" + path;
            return path + " [" + t.gameObject.scene.name + "]";
        }
    }
}
