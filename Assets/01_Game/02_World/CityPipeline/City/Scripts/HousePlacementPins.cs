// Read side of the placement pin table. Every placement caller measures a modular house through
// CityBuildingPrefabFootprintUtility.TryMeasureFootprint and asks CityBuildingRoadFacingUtility for
// its door yaw, so pinning those two entry points covers callers that do not exist yet. Names with
// no pin measure exactly as before. Loading is editor-only: a player build never reads the table,
// and StreamedCityCatalog's serialized footprints stay the runtime source of truth.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace Zombera.World.City
{
    public static class HousePlacementPins
    {
        public const string PinAssetPath =
            "Assets/02_Shared/Prefabs/Building/house-placement-pins.json";
        public const string PinRelativePath =
            "02_Shared/Prefabs/Building/house-placement-pins.json";
        /// <summary>
        ///     Hard stop for <see cref="VerifyParity" />: half a millimetre. Pins hold footprints and yaw
        ///     bit-exact, and the live/pin difference is only float recombination of the same rect (measured
        ///     sub-micrometre at house scale). The placed-bounds route feeds fit tests whose tolerances are
        ///     0.1 m (lot) and 0.05 m (overlap), two orders of magnitude above this, and the before-save
        ///     building compare is the real proof; 0.0005 m stops a wrong rect or matrix term without
        ///     pretending float equality can be bit-exact.
        /// </summary>
        public const float ParityStopMeters = 0.0005f;
        private static Zombera.Interiors.HousePlacementPinTable _table;
        private static bool _loadAttempted;
        private static bool _captureBypass;
        private static readonly HashSet<string> _applied = new(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> _missingModular = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>True while <see cref="Capture" /> measures: read paths return live bounds.</summary>
        public static bool IsCaptureBypass => _captureBypass;

        /// <summary>Starts a build's counting window; the summary is logged once, at the end.</summary>
        public static void BeginBuild()
        {
            _applied.Clear();
            _missingModular.Clear();
        }

        /// <summary>Logs applied/missing counts once per build. Editor-only and no per-frame cost.</summary>
        public static void LogBuildSummary()
        {
#if UNITY_EDITOR
            if (!_loadAttempted)
                return;

            var entries = _table != null ? _table.Entries.Count : 0;
            Debug.Log("[HousePlacementPins] pins applied=" + _applied.Count
                      + " modularNamesWithoutPin=" + _missingModular.Count
                      + " entries=" + entries);
            if (_missingModular.Count > 0)
            {
                var names = string.Join(", ", _missingModular);
                Debug.LogWarning("[HousePlacementPins] modular prefabs without a pin (measured live): "
                                 + names);
            }
#endif
        }

        /// <summary>Pinned source or proxy footprint for <paramref name="prefab" />, when one exists.</summary>
        public static bool TryApplyFootprint(GameObject prefab, out BuildingFootprintInfo info)
        {
            info = BuildingFootprintInfo.Invalid;
            if (prefab == null || _captureBypass || !TryGetTable())
                return false;

            if (!_table.TryGetForPrefab(prefab.name, out var pin, out var isProxy))
            {
                NoteMissing(prefab.name);
                return false;
            }

            return TryCreateInfo(pin, isProxy, out info);
        }

        /// <summary>
        ///     Pinned footprint for a placed instance. <paramref name="sourcePrefabForPin" /> is the prefab
        ///     that was actually instantiated (source OR proxy): it is authoritative when supplied, so a proxy
        ///     instance always answers with the PROXY rect regardless of renames. With no prefab (decoration
        ///     scatter), the instance's own name decides, after stripping Unity's "(Clone)" suffix. Everything
        ///     unpinned returns false so the caller measures live; a modular house name with no pin is counted
        ///     in the build summary instead of disappearing silently.
        /// </summary>
        public static bool TryGetPlacedFootprint(
            GameObject instance, GameObject sourcePrefabForPin, out BuildingFootprintInfo info)
        {
            info = BuildingFootprintInfo.Invalid;
            if (instance == null || _captureBypass || !TryGetTable())
                return false;

            var placedName = Zombera.Interiors.HousePlacementPinTable.NormalizePlacedName(instance.name);

            // The instantiated prefab is the only caller-supplied fact about source vs proxy; trust it first.
            if (sourcePrefabForPin != null)
            {
                var prefabName =
                    Zombera.Interiors.HousePlacementPinTable.NormalizePlacedName(sourcePrefabForPin.name);
                if (_table.TryGetForPrefab(prefabName, out var prefabPin, out var prefabIsProxy))
                    return TryCreateInfo(prefabPin, prefabIsProxy, out info);
            }

            if (_table.TryGetForPrefab(placedName, out var pin, out var isProxy))
                return TryCreateInfo(pin, isProxy, out info);

            NoteMissing(placedName);
            return false;
        }

        /// <summary>
        ///     Pinned rectangle transformed by the instance's real local-to-world XZ affine. This is the
        ///     only pinned placement measurement: it never walks renderers.
        /// </summary>
        public static bool TryComputePinnedBoundsXZ(
            GameObject instance, Zombera.Interiors.HousePlacementPin pin, bool useProxy, out Rect boundsXZ)
        {
            boundsXZ = default;
            if (instance == null || pin == null)
                return false;

            var footprint = useProxy ? pin.Proxy : pin.Source;
            var matrix = instance.transform.localToWorldMatrix;
            if (!Zombera.Interiors.HousePlacementPinBoundsXZ.TryCompute(
                    footprint.WidthMeters,
                    footprint.DepthMeters,
                    footprint.CenterOffsetX,
                    footprint.CenterOffsetZ,
                    matrix.m00,
                    matrix.m02,
                    matrix.m03,
                    matrix.m20,
                    matrix.m22,
                    matrix.m23,
                    out var minX,
                    out var minZ,
                    out var maxX,
                    out var maxZ))
                return false;

            boundsXZ = Rect.MinMaxRect(minX, minZ, maxX, maxZ);
            return boundsXZ.width > 0.01f && boundsXZ.height > 0.01f;
        }

        private static bool TryCreateInfo(
            Zombera.Interiors.HousePlacementPin pin, bool isProxy, out BuildingFootprintInfo info)
        {
            var footprint = isProxy ? pin.Proxy : pin.Source;
            info = new BuildingFootprintInfo
            {
                WidthMeters = footprint.WidthMeters,
                DepthMeters = footprint.DepthMeters,
                CenterOffsetXZ = new Vector2(footprint.CenterOffsetX, footprint.CenterOffsetZ),
                IsValid = footprint.WidthMeters > 0.01f && footprint.DepthMeters > 0.01f
            };
            if (info.IsValid)
                _applied.Add(pin.Name);
            return info.IsValid;
        }

        /// <summary>Pinned door yaw for a source or proxy prefab name, when one exists.</summary>
        public static bool TryGetDoorYaw(string prefabName, out float yawDegrees)
        {
            yawDegrees = 0f;
            if (_captureBypass || !TryGetTable())
                return false;

            if (!_table.TryGetForPrefab(prefabName, out var pin, out _))
            {
                NoteMissing(prefabName);
                return false;
            }

            yawDegrees = pin.DoorYawDegrees;
            _applied.Add(pin.Name);
            return true;
        }

        /// <summary>The loaded table, or null when the file is absent/invalid. Editor-only load.</summary>
        public static Zombera.Interiors.HousePlacementPinTable Table
        {
            get
            {
                TryGetTable();
                return _table;
            }
        }

        public static bool TryLoad(out string error)
        {
            _loadAttempted = true;
            _table = null;
#if UNITY_EDITOR
            try
            {
                var path = Path.Combine(Application.dataPath, PinRelativePath);
                if (!File.Exists(path))
                {
                    error = "pin table not found: " + PinAssetPath;
                    return false;
                }

                _table = Zombera.Interiors.HousePlacementPinTable.Parse(File.ReadAllText(path));
                error = null;
                return true;
            }
            catch (Exception exception)
            {
                error = "pin table unreadable: " + exception.Message;
                return false;
            }
#else
            error = "pins are editor-only";
            return false;
#endif
        }

        public static void Reload()
        {
            _loadAttempted = false;
            _table = null;
            TryGetTable();
        }

        private static bool TryGetTable()
        {
            if (!_loadAttempted)
            {
                var loaded = TryLoad(out var error);
#if UNITY_EDITOR
                if (!loaded)
                    Debug.LogWarning("[HousePlacementPins] " + error + " - measuring live bounds.");
#endif
            }

            return _table != null;
        }

        private static void NoteMissing(string prefabName)
        {
            if (!Zombera.Interiors.HousePlacementPinTable.IsModularHouseName(prefabName))
                return;

            if (_missingModular.Add(prefabName))
            {
                // A missing modular pin must never look like a normal live measurement: this is the
                // one path that can still move a roofed house, so name it loudly and once.
                Debug.LogWarning("[HousePlacementPins] no pin for '" + prefabName
                                 + "' - that house is measured from live renderer bounds.");
            }
        }

        // ── Capture (editor only) ───────────────────────────────────────

#if UNITY_EDITOR
        /// <summary>
        ///     Captures one entry per prefab under the modular output folder using the SAME measure calls
        ///     placement uses, with pins bypassed. Refuses an existing file unless <paramref name="force" />.
        ///     Run in the slot BEFORE regeneration; the offline seed in this overlay is replaced by it.
        /// </summary>
        public static string Capture(bool force = false)
        {
            const string sourceFolder =
                "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete";
            const string proxyFolder = "Assets/02_Shared/Proxies/Buildings_Complete";

            var target = Path.Combine(Application.dataPath, PinRelativePath);
            if (Zombera.Interiors.HousePlacementPinPolicy.ShouldRefuseCapture(File.Exists(target), force))
                return "REFUSED: " + PinAssetPath + " exists (pass force=true to replace it)";

            if (!UnityEditor.AssetDatabase.IsValidFolder(sourceFolder))
                return "REFUSED: source folder missing: " + sourceFolder;

            var proxies = LoadProxyMap(proxyFolder);
            var guids = UnityEditor.AssetDatabase.FindAssets("t:Prefab", new[] { sourceFolder });
            var paths = new List<string>(guids.Length);
            for (var i = 0; i < guids.Length; i++)
            {
                var path = UnityEditor.AssetDatabase.GUIDToAssetPath(guids[i]);
                if (!string.IsNullOrWhiteSpace(path) &&
                    !path.Replace('\\', '/').StartsWith(
                        sourceFolder + "/Proxies/", StringComparison.OrdinalIgnoreCase))
                    paths.Add(path);
            }
            paths.Sort(StringComparer.OrdinalIgnoreCase);

            var table = new Zombera.Interiors.HousePlacementPinTable
            {
                BaseSha = "captured-from-worktree",
                CaptureSource = "unity-editor-capture:" + DateTime.UtcNow.ToString("o")
            };

            _captureBypass = true;
            CityBuildingPrefabFootprintUtility.ClearFootprintCache();
            var captured = 0;
            try
            {
                for (var i = 0; i < paths.Count; i++)
                {
                    var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(paths[i]);
                    if (prefab == null ||
                        !CityBuildingPrefabFootprintUtility.TryMeasureFootprint(prefab, out var source))
                        continue;

                    proxies.TryGetValue(prefab.name, out var proxyPrefab);
                    var proxy = source;
                    if (proxyPrefab != null)
                        CityBuildingPrefabFootprintUtility.TryMeasureFootprint(proxyPrefab, out proxy);

                    table.Add(new Zombera.Interiors.HousePlacementPin
                    {
                        Name = prefab.name,
                        ProxyName = proxyPrefab != null ? proxyPrefab.name : string.Empty,
                        DoorYawDegrees = CityBuildingRoadFacingUtility.GetDoorYawOffset(prefab, 0f, source),
                        Source = ToPin(source),
                        Proxy = ToPin(proxy)
                    });
                    captured++;
                }
            }
            finally
            {
                _captureBypass = false;
                CityBuildingPrefabFootprintUtility.ClearFootprintCache();
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target) ?? ".");
            File.WriteAllText(target, table.ToJson(), new System.Text.UTF8Encoding(false));
            UnityEditor.AssetDatabase.ImportAsset(PinAssetPath);
            Reload();
            return "captured " + captured + " house pin(s) -> " + PinAssetPath
                   + " | " + VerifyParity();
        }

        /// <summary>
        ///     Slot gate, run on the UNCHANGED prefabs immediately after <see cref="Capture" /> and before
        ///     regeneration. The body lives in <see cref="HousePlacementParity" /> so this file stays below
        ///     the 500-line rule; the return-line formats are unchanged.
        /// </summary>
        public static string VerifyParity() => HousePlacementParity.Verify();

        private static Zombera.Interiors.HousePlacementPinFootprint ToPin(BuildingFootprintInfo info) =>
            new()
            {
                WidthMeters = info.WidthMeters,
                DepthMeters = info.DepthMeters,
                CenterOffsetX = info.CenterOffsetXZ.x,
                CenterOffsetZ = info.CenterOffsetXZ.y
            };

        internal static Dictionary<string, GameObject> LoadProxyMap(string proxyFolder)
        {
            var map = new Dictionary<string, GameObject>(StringComparer.OrdinalIgnoreCase);
            if (!UnityEditor.AssetDatabase.IsValidFolder(proxyFolder))
                return map;

            var guids = UnityEditor.AssetDatabase.FindAssets("t:Prefab", new[] { proxyFolder });
            for (var i = 0; i < guids.Length; i++)
            {
                var path = UnityEditor.AssetDatabase.GUIDToAssetPath(guids[i]);
                var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab != null &&
                    CityBuildingPrefabNaming.TryParseSourceNameFromProxyPrefabName(
                        prefab.name, out var sourceName))
                    map[sourceName] = prefab;
            }

            return map;
        }
#endif
    }
}
