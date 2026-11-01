// HouseWallBreachRules.cs
// The pure half of the house-wall breach host: the stable house key, the breached-edge set, the save payload and
// the per-tile batching of a house's breached edges.
//
// WHY THIS FILE HAS NO UnityEngine TYPES. Every decision the breach host makes that can be wrong silently is a
// decision about numbers: which house a wall belongs to, whether an edge is new, whether a saved hash still
// matches, and how many tiles a set of edges touches. A wrong tile group means the NavMesh is rebaked over the
// wrong tile, which looks like "the wall is still there" with no error. Keeping the maths here lets the offline
// NUnit host (artifacts/navmesh-fix/stage-br/tests) pin all of it without a scene, a NavMesh or an editor.
//
// THE KEY IS NOT HouseOwnershipStore.BuildStableKey. That existing key is "<x>:<y>:<z>|<archetype>" with all
// three axes quantised, and it is used by ownership/doors. The breach key agreed for this host is
// "<archetype>@<x>,<z>/<yawDegrees>" (x/z rounded to 0.1 m, yaw to 1 degree), so a wall breach survives the
// proxy<->full-building swap and a save reload without depending on the house's runtime registration id.
// Do not "unify" the two without a migration; see stage-br/report.md section 1.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Zombera.World.Building.Navigation
{
    /// <summary>One house's breached ground-storey plan edges plus the plan hash they were recorded against.</summary>
    public sealed class HouseWallBreachEntry
    {
        public string HouseKey = string.Empty;

        /// <summary><c>HousePlanAsset.SourceHash</c> at breach time; empty when the plan asset had none.</summary>
        public string SourceHash = string.Empty;

        /// <summary>Ascending, duplicate-free edge indices. Maintained by <see cref="HouseWallBreachRules.TryAddEdge" />.</summary>
        public readonly List<int> Edges = new(4);
    }

    /// <summary>One world-space XZ AABB to rebake, in plain floats so the offline host can build one.</summary>
    public struct HouseWallBreachBox
    {
        public float MinX;
        public float MinY;
        public float MinZ;
        public float MaxX;
        public float MaxY;
        public float MaxZ;
    }

    /// <summary>One tile's union of breached-edge boxes; the host submits exactly one rebake per entry.</summary>
    public struct HouseWallBreachTileBatch
    {
        public int TileX;
        public int TileZ;
        public float MinX;
        public float MinY;
        public float MinZ;
        public float MaxX;
        public float MaxY;
        public float MaxZ;
    }

    /// <summary>Pure key, edge-set, payload and tile-batching rules for <c>HouseWallBreachHost</c>.</summary>
    public static class HouseWallBreachRules
    {
        /// <summary>Version of the save-payload grammar. Different versions are refused, never guessed.</summary>
        public const int PayloadVersion = 1;

        /// <summary>First line of a save payload.</summary>
        public const string PayloadHeader = "house-wall-breach v1";

        /// <summary>
        ///     A single edge whose bounds span more tile cells than this is treated as a caller bug: it is baked
        ///     once as one box instead of allocating a batch per tile it nominally touches.
        /// </summary>
        public const int MaxTilesPerBox = 64;

        private const char FieldSeparator = '\t';
        private const char EdgeSeparator = ',';
        private const char KeyArchetypeSeparator = '@';
        private const char KeyPoseSeparator = '/';
        private const char KeyXzSeparator = ',';

        // ---------------------------------------------------------------- house key

        /// <summary>
        ///     "<c>archetype@x,z/yaw</c>" with x/z rounded to 0.1 m and yaw to 1 degree in [0,360).
        ///     Negative zero is normalised so the same house cannot produce two keys across a reload.
        /// </summary>
        public static string HouseKeyFor(string archetypeKey, float x, float z, float yawDegrees)
        {
            return (archetypeKey ?? string.Empty) + KeyArchetypeSeparator +
                   FormatCoordinate(x) + KeyXzSeparator + FormatCoordinate(z) + KeyPoseSeparator +
                   FormatYaw(yawDegrees);
        }

        /// <summary>Splits a key produced by <see cref="HouseKeyFor" />. The archetype may itself contain @ or /.</summary>
        public static bool TryParseHouseKey(
            string key, out string archetypeKey, out float x, out float z, out int yawDegrees)
        {
            archetypeKey = string.Empty;
            x = 0f;
            z = 0f;
            yawDegrees = 0;

            if (string.IsNullOrEmpty(key)) return false;

            // The separators are searched from the end: everything before the LAST '@' is the archetype, and the
            // yaw is after the LAST '/'. A prefab name that itself contains either character still parses.
            var at = key.LastIndexOf(KeyArchetypeSeparator);
            var slash = key.LastIndexOf(KeyPoseSeparator);
            if (at < 0 || slash <= at + 2 || slash >= key.Length - 1) return false;

            var pose = key.Substring(at + 1, slash - at - 1);
            var comma = pose.IndexOf(KeyXzSeparator);
            if (comma <= 0 || comma >= pose.Length - 1) return false;

            if (!float.TryParse(pose.Substring(0, comma), NumberStyles.Float, CultureInfo.InvariantCulture, out x))
                return false;
            if (!float.TryParse(pose.Substring(comma + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out z))
                return false;
            if (!int.TryParse(key.Substring(slash + 1), NumberStyles.Integer, CultureInfo.InvariantCulture,
                    out yawDegrees))
                return false;

            archetypeKey = key.Substring(0, at);
            return true;
        }

        private static string FormatCoordinate(float value)
        {
            var rounded = Math.Round((double)value, 1, MidpointRounding.AwayFromZero);
            if (rounded == 0d) rounded = 0d; // strips -0.0, which would otherwise format as "-0.0"
            return rounded.ToString("0.0", CultureInfo.InvariantCulture);
        }

        private static string FormatYaw(float yawDegrees)
        {
            var degrees = (int)Math.Round((double)yawDegrees, MidpointRounding.AwayFromZero);
            degrees %= 360;
            if (degrees < 0) degrees += 360;
            return degrees.ToString(CultureInfo.InvariantCulture);
        }

        // ---------------------------------------------------------------- edge set

        /// <summary>
        ///     Inserts <paramref name="edge" /> into an ascending set. Returns false when it was already present
        ///     (the dedupe the save and the re-apply both depend on) or out of range.
        /// </summary>
        public static bool TryAddEdge(List<int> edges, int edge)
        {
            if (edges == null || edge < 0) return false;

            for (var i = 0; i < edges.Count; i++)
            {
                if (edges[i] == edge) return false;
                if (edges[i] > edge)
                {
                    edges.Insert(i, edge);
                    return true;
                }
            }

            edges.Add(edge);
            return true;
        }

        /// <summary>
        ///     Removes every edge listed in <paramref name="remove" /> from the ascending set and returns how many
        ///     were dropped. Used when a loaded payload still names Window edges: a window is never a breach, so
        ///     those entries must not disable a plan-edge blocker. The set stays ascending and duplicate-free.
        /// </summary>
        public static int RemoveEdges(List<int> edges, IReadOnlyList<int> remove)
        {
            if (edges == null || edges.Count == 0 || remove == null || remove.Count == 0) return 0;

            var removed = 0;
            for (var i = edges.Count - 1; i >= 0; i--)
            {
                if (!Contains(remove, edges[i])) continue;
                edges.RemoveAt(i);
                removed++;
            }

            return removed;
        }

        private static bool Contains(IReadOnlyList<int> values, int value)
        {
            for (var i = 0; i < values.Count; i++)
                if (values[i] == value)
                    return true;

            return false;
        }

        // ---------------------------------------------------------------- save payload

        /// <summary>
        ///     Serialises every entry, sorted by house key so an unchanged world produces an unchanged payload.
        ///     Grammar: the header, then one line per house - key TAB sourceHash TAB edge,edge,...
        /// </summary>
        public static string Encode(IReadOnlyList<HouseWallBreachEntry> entries)
        {
            var builder = new StringBuilder(256);
            builder.Append(PayloadHeader).Append('\n');
            if (entries == null || entries.Count == 0) return builder.ToString();

            var sorted = new List<HouseWallBreachEntry>(entries.Count);
            for (var i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                if (entry != null && !string.IsNullOrEmpty(entry.HouseKey)) sorted.Add(entry);
            }

            sorted.Sort(CompareByHouseKey);
            for (var i = 0; i < sorted.Count; i++)
            {
                var entry = sorted[i];
                builder.Append(entry.HouseKey).Append(FieldSeparator)
                    .Append(entry.SourceHash ?? string.Empty).Append(FieldSeparator);
                AppendEdges(builder, entry.Edges);
                builder.Append('\n');
            }

            return builder.ToString();
        }

        /// <summary>
        ///     Parses a payload produced by <see cref="Encode" />. All-or-nothing: a malformed line clears
        ///     <paramref name="into" /> and reports the line, so a save can never half-restore a breach set.
        /// </summary>
        public static bool TryDecode(string payload, List<HouseWallBreachEntry> into, out string error)
        {
            error = null;
            if (into == null)
            {
                error = "destination list is null";
                return false;
            }

            into.Clear();
            if (string.IsNullOrEmpty(payload))
            {
                error = "payload is empty";
                return false;
            }

            return TryDecodeLines(payload.Split('\n'), into, out error);
        }

        private static bool TryDecodeLines(string[] lines, List<HouseWallBreachEntry> into, out string error)
        {
            error = null;
            var headerSeen = false;

            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (line.Length > 0 && line[line.Length - 1] == '\r') line = line.Substring(0, line.Length - 1);
                if (line.Length == 0) continue;

                if (headerSeen)
                {
                    if (TryDecodeLine(line, into, out error)) continue;

                    error = "line " + (i + 1) + ": " + error;
                    into.Clear();
                    return false;
                }

                if (!string.Equals(line, PayloadHeader, StringComparison.Ordinal))
                {
                    error = "line " + (i + 1) + ": unrecognised header '" + line + "'";
                    return false;
                }

                headerSeen = true;
            }

            if (headerSeen) return true;

            error = "payload has no header";
            return false;
        }

        private static bool TryDecodeLine(string line, List<HouseWallBreachEntry> into, out string error)
        {
            error = null;
            var parts = line.Split(FieldSeparator);
            if (parts.Length != 3)
            {
                error = "expected 3 tab-separated fields, got " + parts.Length;
                return false;
            }

            if (string.IsNullOrEmpty(parts[0]))
            {
                error = "empty house key";
                return false;
            }

            var entry = new HouseWallBreachEntry
            {
                HouseKey = parts[0],
                SourceHash = parts[1],
            };

            if (!TryParseEdges(parts[2], entry.Edges, out error)) return false;
            into.Add(entry);
            return true;
        }

        private static bool TryParseEdges(string text, List<int> into, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(text)) return true;

            var parts = text.Split(EdgeSeparator);
            for (var i = 0; i < parts.Length; i++)
            {
                if (!int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var edge) ||
                    edge < 0)
                {
                    error = "bad edge index '" + parts[i] + "'";
                    return false;
                }

                TryAddEdge(into, edge);
            }

            return true;
        }

        private static void AppendEdges(StringBuilder builder, List<int> edges)
        {
            if (edges == null) return;

            for (var i = 0; i < edges.Count; i++)
            {
                if (i > 0) builder.Append(EdgeSeparator);
                builder.Append(edges[i].ToString(CultureInfo.InvariantCulture));
            }
        }

        private static int CompareByHouseKey(HouseWallBreachEntry left, HouseWallBreachEntry right)
        {
            return string.CompareOrdinal(left.HouseKey, right.HouseKey);
        }

        // ---------------------------------------------------------------- source hash

        /// <summary>
        ///     A saved breach is stale only when both hashes are known and differ. An empty hash on either side
        ///     means "this asset never recorded one", so the breach is kept rather than silently dropped.
        /// </summary>
        public static bool IsSourceHashCurrent(string savedHash, string currentHash)
        {
            if (string.IsNullOrEmpty(savedHash) || string.IsNullOrEmpty(currentHash)) return true;
            return string.Equals(savedHash, currentHash, StringComparison.Ordinal);
        }

        // ---------------------------------------------------------------- tile batching

        /// <summary>
        ///     Groups breached-edge boxes into one union per tile, so a house with four breached walls in the
        ///     same tile costs ONE rebake, not four. A box that crosses (or reaches into) two tiles contributes
        ///     a clipped box to each, which is what keeps a seam wall open on both sides.
        /// </summary>
        /// <returns>The number of batches written to <paramref name="into" />.</returns>
        public static int BatchByTile(
            IReadOnlyList<HouseWallBreachBox> boxes,
            float tileOriginX, float tileOriginZ, float tileSizeMeters,
            List<HouseWallBreachTileBatch> into)
        {
            if (into == null) return 0;

            into.Clear();
            if (boxes == null || boxes.Count == 0) return 0;

            var validTiles = tileSizeMeters > 0f && IsFinite(tileOriginX) && IsFinite(tileOriginZ);
            for (var i = 0; i < boxes.Count; i++)
            {
                var box = boxes[i];
                if (!IsValidBox(box)) continue;

                if (!validTiles)
                {
                    AddOrMerge(into, 0, 0, box);
                    continue;
                }

                AddBoxToTiles(into, box, tileOriginX, tileOriginZ, tileSizeMeters);
            }

            return into.Count;
        }

        private static void AddBoxToTiles(
            List<HouseWallBreachTileBatch> into,
            HouseWallBreachBox box,
            float originX, float originZ, float tileSize)
        {
            var minTileX = FloorToTile(box.MinX, originX, tileSize);
            var maxTileX = FloorToTile(box.MaxX, originX, tileSize);
            var minTileZ = FloorToTile(box.MinZ, originZ, tileSize);
            var maxTileZ = FloorToTile(box.MaxZ, originZ, tileSize);

            var tiles = (long)(maxTileX - minTileX + 1) * (maxTileZ - minTileZ + 1);
            if (tiles <= 0 || tiles > MaxTilesPerBox)
            {
                // A degenerate or absurd span is one box in the tile holding its centre; never a loop of millions.
                AddOrMerge(into, FloorToTile((box.MinX + box.MaxX) * 0.5f, originX, tileSize),
                    FloorToTile((box.MinZ + box.MaxZ) * 0.5f, originZ, tileSize), box);
                return;
            }

            for (var x = minTileX; x <= maxTileX; x++)
            for (var z = minTileZ; z <= maxTileZ; z++)
            {
                var tileMinX = originX + x * tileSize;
                var tileMinZ = originZ + z * tileSize;
                var clipped = ClipToTile(box, tileMinX, tileMinZ, tileSize);
                if (clipped.HasValue) AddOrMerge(into, x, z, clipped.Value);
            }
        }

        private static HouseWallBreachBox? ClipToTile(
            HouseWallBreachBox box, float tileMinX, float tileMinZ, float tileSize)
        {
            var minX = Math.Max(box.MinX, tileMinX);
            var maxX = Math.Min(box.MaxX, tileMinX + tileSize);
            var minZ = Math.Max(box.MinZ, tileMinZ);
            var maxZ = Math.Min(box.MaxZ, tileMinZ + tileSize);
            if (maxX < minX || maxZ < minZ) return null;

            return new HouseWallBreachBox
            {
                MinX = minX,
                MinY = box.MinY,
                MinZ = minZ,
                MaxX = maxX,
                MaxY = box.MaxY,
                MaxZ = maxZ,
            };
        }

        private static void AddOrMerge(
            List<HouseWallBreachTileBatch> into, int tileX, int tileZ, HouseWallBreachBox box)
        {
            for (var i = 0; i < into.Count; i++)
            {
                var existing = into[i];
                if (existing.TileX != tileX || existing.TileZ != tileZ) continue;

                existing.MinX = Math.Min(existing.MinX, box.MinX);
                existing.MinY = Math.Min(existing.MinY, box.MinY);
                existing.MinZ = Math.Min(existing.MinZ, box.MinZ);
                existing.MaxX = Math.Max(existing.MaxX, box.MaxX);
                existing.MaxY = Math.Max(existing.MaxY, box.MaxY);
                existing.MaxZ = Math.Max(existing.MaxZ, box.MaxZ);
                into[i] = existing;
                return;
            }

            into.Add(new HouseWallBreachTileBatch
            {
                TileX = tileX,
                TileZ = tileZ,
                MinX = box.MinX,
                MinY = box.MinY,
                MinZ = box.MinZ,
                MaxX = box.MaxX,
                MaxY = box.MaxY,
                MaxZ = box.MaxZ,
            });
        }

        private static int FloorToTile(float value, float origin, float tileSize)
        {
            var tile = Math.Floor((value - origin) / (double)tileSize);
            if (tile < -1000000d) return -1000000;
            if (tile > 1000000d) return 1000000;
            return (int)tile;
        }

        private static bool IsValidBox(HouseWallBreachBox box)
        {
            // XZ area is required: the rebake planner refuses a box with none, and a default/empty box is what a
            // missing collider produces. Y may be flat - a wall box's Y is carried, never used to decide tiles.
            return IsFinite(box.MinX) && IsFinite(box.MinY) && IsFinite(box.MinZ)
                   && IsFinite(box.MaxX) && IsFinite(box.MaxY) && IsFinite(box.MaxZ)
                   && box.MaxX > box.MinX && box.MaxY >= box.MinY && box.MaxZ > box.MinZ;
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
