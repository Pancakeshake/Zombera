// Layout kits share one instanced surface. COLOR and UV retain architectural metadata used by door
// and cutaway queries. UV2 selects the shared-library texture and identifies its architectural role.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Godot;

namespace Zombera.GodotSpike
{
    public readonly record struct KitDoorSlot(float LocalX, float MinY, float LocalZ, float OutX, float OutZ, float Width);

    public readonly record struct KitArchMeta(
        bool HasWallBounds, float WallMinX, float WallMaxX, float WallMinZ, float WallMaxZ, float WallMinY,
        KitDoorSlot[] ExteriorDoors);

    public sealed partial class GodotKitLibrary
    {
        private readonly string _dir;
        private readonly Dictionary<string, Mesh> _exterior = new();
        private readonly Dictionary<string, Mesh> _full = new();
        private readonly Dictionary<string, Mesh> _raw = new();
        private readonly Dictionary<int, KitArchMeta> _archMeta = new();
        internal KitExteriorDiskCache SavedExteriors { get; set; }

        public readonly List<KitEntry> Entries = new();
        internal readonly Dictionary<string, KitGroundFloor> GroundFloors;
        internal readonly string ArchitectureFingerprint;
        public readonly Dictionary<string, float> PlaceScale = new();

        public GodotKitLibrary(string indexPath)
        {
            _dir = Path.GetDirectoryName(indexPath) ?? "";
            GroundFloors = KitGroundFloor.Read(Path.Combine(_dir, "architecture.json"), out ArchitectureFingerprint);
            if (!File.Exists(indexPath)) return;
            using var doc = JsonDocument.Parse(File.ReadAllBytes(indexPath));
            foreach (var e in doc.RootElement.EnumerateArray())
            {
                var name = e.GetProperty("name").GetString();
                // Restored roof crowns can extend above an established lot-fitting datum while all occupied floors stay put.
                var fitHeight = e.TryGetProperty("placementHeight", out var fit) && fit.ValueKind == JsonValueKind.Number && fit.TryGetSingle(out float h) && h > 0f
                    ? h : Num(e, "height");
                Entries.Add(new KitEntry(name, Num(e, "width"), Num(e, "depth"), fitHeight, e.GetProperty("file").GetString()));
                PlaceScale[name] = e.TryGetProperty("placeScale", out var ps) && ps.ValueKind == JsonValueKind.Number ? ps.GetSingle() : 1f;
            }
        }

        public int Count => Entries.Count;

        public static ShaderMaterial CreateBuildingMaterial() =>
            (ShaderMaterial)GD.Load<ShaderMaterial>("res://assets/house_surfaces/building.tres").Duplicate();

        // Merged exterior: wall_int and stair surfaces dropped (building-lod.js exterior LOD).
        public Mesh Exterior(int kit) => Cached(_exterior, kit, true);

        // Merged full mesh with interior walls and stairs, for the roof cutaway.
        public Mesh Full(int kit) => Cached(_full, kit, false);

        // Wall bounds exclude roof eaves. New catalogs provide the exact threshold for each ground-floor entrance.
        public KitArchMeta GetArchMeta(int kit)
        {
            if (_archMeta.TryGetValue(kit, out var cached)) return cached;
            KitArchMeta meta;
            if ((uint)kit < (uint)Entries.Count && GroundFloors.TryGetValue(Entries[kit].Name, out var floor) &&
                floor?.Doors is { Length: > 0 } doors)
            {
                // Foundation-only lots need wall extrema and thresholds before they need any render mesh.
                if (!KitWallBounds.TryRead(Path.Combine(_dir, Entries[kit].File), out meta))
                    meta = ExtractArchMeta(Exterior(kit));
                meta = meta with { ExteriorDoors = Array.ConvertAll(doors,
                    d => new KitDoorSlot(d.X, d.Y, d.Z, d.Nx, d.Nz, d.Width)) };
            }
            else meta = ExtractArchMeta(Exterior(kit));
            _archMeta[kit] = meta;
            return meta;
        }

        // The registered cliff-kit's untextured stone slot uses the shared bedrock surface.
        public Mesh Raw(string name)
        {
            if (_raw.TryGetValue(name, out var m)) return m;
            var i = Entries.FindIndex(e => e.Name == name);
            var mesh = i < 0 ? null : LoadGlbMesh(Path.Combine(_dir, Entries[i].File));
            if (name.StartsWith("SM_Rock_", StringComparison.Ordinal) || name.StartsWith("SM_Shore_", StringComparison.Ordinal))
                ApplyNaturalRockSurface(mesh);
            return _raw[name] = mesh;
        }

        private Mesh Cached(Dictionary<string, Mesh> cache, int kit, bool exteriorOnly)
        {
            if (kit < 0 || kit >= Entries.Count) return null;
            var name = Entries[kit].Name;
            if (cache.TryGetValue(name, out var m)) return m;
            string savePath = null;
            if (exteriorOnly && SavedExteriors?.Load(Path.Combine(_dir, Entries[kit].File), name, out savePath) is { } saved)
                return cache[name] = saved;
            var raw = Raw(name);
            GroundFloors.TryGetValue(name, out var floor);
            var mesh = raw == null ? null : MergeSlots(raw, name, exteriorOnly, floor?.Signs, floor);
            if (savePath != null) SavedExteriors.Save(savePath, mesh);
            if (!exteriorOnly && mesh != null && floor != null)
                KitGroundFloor.ByMesh.Add(mesh, floor);
            return cache[name] = mesh;
        }

        private static float Num(JsonElement e, string key) =>
            e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetSingle() : 1f;

        private static Mesh LoadGlbMesh(string path)
        {
            if (!File.Exists(path)) return null;
            var gltf = new GltfDocument();
            var state = new GltfState();
            if (gltf.AppendFromFile(path, state) != Error.Ok) return null;
            var root = gltf.GenerateScene(state);
            var mi = FindMesh(root);
            var mesh = mi?.Mesh;
            root.Free();
            return mesh;
        }

        private static MeshInstance3D FindMesh(Node n)
        {
            if (n is MeshInstance3D mi) return mi;
            foreach (var c in n.GetChildren())
            {
                var hit = FindMesh(c);
                if (hit != null) return hit;
            }
            return null;
        }

        // Numeric order follows the shared house surface array. Zero in UV2.x means an unbound surface.
        internal enum Finish { Plaster, Brick, Stucco, Concrete, WoodFloor, TinRoof, ClayRoof, SlateRoof,
            WeatheredWood, Deck, Glass, PaintedMetal, PaintedBoards, Tile, Galvanised, FlatPaint, CorrugatedSheet,
            Laminate, ConcreteFloor, SmoothMetal }

        internal static Finish WallFinish(string name) => name switch
        {
            "house-cottage" or "house-farm-manager" or "house-r1e" or "house-annex-flat" => Finish.PaintedBoards,
            "house-tiny" or "barn" or "garden-shed" => Finish.WeatheredWood,
            "house-fibro" => Finish.FlatPaint,
            "house-duplex" or "house-home-office" or "house-workers-cottage" or "semi-detached-pair" or
            "terrace-row" or "townhouse-row-five" or "townhouse-row-six" or "apartment-2" or
            "apartment-court-seven" or "apartment-l-block" or "ambulance-station" or "bakery" or
            "bottle-shop" or "bus-depot-office" or "butcher" or "community-hall" or "corner-shop" or
            "drive-through-food" or "garden-centre" or "kindergarten" or "motel" or "neighbourhood-bar" or
            "newsagent" or "nightclub" or "print-works" or "pub" or "substation-building" or "town-hall" => Finish.Brick,
            "warehouse" or "factory" or "packing-shed" or "shed" or "carport-store" or "cold-store" or
            "recycling-shed" or "grain-store" or "garage-workshop" => Finish.Galvanised,
            "multistorey-carpark" or "prison" or "office-tower" or "skyscraper" or "water-treatment" => Finish.Concrete,
            _ when name.StartsWith("apartment", StringComparison.Ordinal) => Finish.Concrete,
            _ => Finish.Plaster
        };

        private static Finish RoofFinish(string name) => name switch
        {
            "house-corner-townhouse" or "house-courtyard" or "townhouse-row-six" => Finish.FlatPaint,
            "house-duplex" or "house-ranch" or "house-meeting-family" or "semi-detached-pair" or
            "townhouse-row-five" or "house-bungalow" => Finish.ClayRoof,
            "house-workers-cottage" or "terrace-row" or "church" => Finish.SlateRoof,
            "barn" or "garden-shed" or "shed" => Finish.TinRoof,
            "carport-store" or "train-station" or "townhouse-row-three" or "community-hall" or
            "garden-centre" or "grain-store" or "kindergarten" or "packing-shed" => Finish.CorrugatedSheet,
            _ when name.StartsWith("house-", StringComparison.Ordinal) => Finish.CorrugatedSheet,
            _ => Finish.FlatPaint
        };

        // These indices identify sRGB swatches from Shared_Surface_Library/palette.json in the shader.
        private enum Paint { FromKit, Cream, PaleBlue, White, Terracotta, DarkBrick, Sage, Charcoal, GreyGreen, Greige, FiredClay }

        private static Paint FinishPaint(string name, int role, Finish finish) => (role, finish) switch
        {
            (3, Finish.ClayRoof) => Paint.FiredClay,
            (3, Finish.CorrugatedSheet) when name is "house-farmhouse" or "house-r1e" => Paint.GreyGreen,
            (3, Finish.CorrugatedSheet or Finish.SlateRoof or Finish.FlatPaint) => Paint.Charcoal,
            (1, Finish.PaintedBoards) when name == "house-r1e" => Paint.PaleBlue,
            (1, Finish.PaintedBoards) when name == "house-farm-manager" => Paint.Sage,
            (1, Finish.PaintedBoards) => Paint.Cream,
            (1, Finish.Brick) when name is "ambulance-station" or "motel" => Paint.Cream,
            (1, Finish.Brick) when name is "house-workers-cottage" or "nightclub" => Paint.White,
            (1, Finish.Brick) when name is "bottle-shop" or "neighbourhood-bar" or "pub" => Paint.DarkBrick,
            (1, Finish.Brick) => Paint.Terracotta,
            (7, Finish.FlatPaint) => Paint.Greige,
            _ => Paint.FromKit
        };

        private static Vector2 SurfaceKey(string name, string slot)
        {
            bool home = name.StartsWith("house-", StringComparison.Ordinal) || name.StartsWith("townhouse-", StringComparison.Ordinal)
                || name is "semi-detached-pair" or "terrace-row";
            (Finish finish, int role) = slot switch
            {
                "KitSlot_wall" => (WallFinish(name), 1),
                "KitSlot_wall_int" => (name is "town-hall" or "courthouse" ? Finish.Stucco : Finish.Plaster, 2),
                "KitSlot_roof" => (RoofFinish(name), 3),
                "KitSlot_canopy" => (Finish.CorrugatedSheet, 3),
                "KitSlot_floor" => (FloorFinish(name, home), 4),
                "KitSlot_door" or "KitSlot_door_ext" when name is "house-cottage" or "house-workers-cottage" or
                    "house-farm-manager" or "house-duplex" or "semi-detached-pair" or "terrace-row" or
                    "house-home-office" or "house-two-storey" => (Finish.Laminate, 5),
                "KitSlot_door" or "KitSlot_door_ext" => (Finish.FlatPaint, 5),
                "KitSlot_door_steel_ext" => (Finish.Galvanised, 5),
                "KitSlot_door_int" => (Finish.Laminate, 11),
                "KitSlot_door_steel_int" => (Finish.FlatPaint, 11),
                "KitSlot_door_hardware_int" => (Finish.Galvanised, 12),
                "KitSlot_door_casing_int" => (Finish.FlatPaint, 13),
                "KitSlot_door_hardware_ext" => (Finish.Galvanised, 14),
                "KitSlot_service_kickplate_ext" => (Finish.SmoothMetal, 14),
                "KitSlot_door_frit_ext" or "KitSlot_door_frit_edge_ext" => (Finish.FlatPaint, 14),
                "KitSlot_door_casing_ext" => (Finish.FlatPaint, 15),
                "KitSlot_door_glass_int" => (Finish.Glass, 16),
                "KitSlot_door_glass_ext" => (Finish.Glass, 17),
                "KitSlot_frame" => (Finish.FlatPaint, 6),
                "KitSlot_trim" => (home ? Finish.FlatPaint : Finish.Galvanised, 7),
                "KitSlot_stair" => (home ? Finish.Deck : Finish.Concrete, 8),
                "KitSlot_handrail_int" => (Finish.Galvanised, 8),
                "KitSlot_glass" => (Finish.Glass, 9),
                "KitSlot_lod_window" => (Finish.Glass, 19),
                "KitSlot_ground" => (Finish.Concrete, 10),
                "KitSlot_rainwater" => (Finish.Galvanised, 7),
                "KitSlot_flashing" => (Finish.Galvanised, 7),
                "KitSlot_sill" => (Finish.Concrete, 7),
                "KitSlot_corner_board" or "KitSlot_verandah_beam" => (Finish.FlatPaint, 7),
                "KitSlot_garage_channel" or "KitSlot_wall_extract" => (Finish.Galvanised, 7),
                "KitSlot_letterplate_ext" => (Finish.SmoothMetal, 14),
                "KitSlot_exit_bar_ext" => (Finish.SmoothMetal, 14),
                "KitSlot_rooflight_glass" or "KitSlot_ticket_glass" => (Finish.Glass, 17),
                "KitSlot_rooflight_shaft" => (Finish.Plaster, 2),
                "KitSlot_folding_line" or "KitSlot_cycle_stand" or "KitSlot_cashpoint" or "KitSlot_ticket_wicket" or
                    "KitSlot_dock_head" or "KitSlot_wash_reel" or "KitSlot_rooflight_curb" => (Finish.Galvanised, 7),
                "KitSlot_timber_shutter" or "KitSlot_verandah_balustrade" => (Finish.FlatPaint, 6),
                "KitSlot_waiting_bench" => (Finish.WeatheredWood, 7),
                "KitSlot_civic_portal" => (Finish.Concrete, 7),
                "KitSlot_line_cord" or "KitSlot_equipment_chars" or "KitSlot_bench_iron" or "KitSlot_dock_shelter" or
                    "KitSlot_wash_hose" => (Finish.FlatPaint, 6),
                "KitSlot_window_hood" or "KitSlot_post_shoe" or "KitSlot_roof_flue" or "KitSlot_trolley_rail" or
                    "KitSlot_plant_louvre" => (Finish.Galvanised, 7),
                "KitSlot_meter_cupboard" or "KitSlot_boot_scraper" or "KitSlot_bay_bollard" or
                    "KitSlot_bollard_band" or "KitSlot_condenser" or "KitSlot_condenser_well" or
                    "KitSlot_condenser_rotor" or "KitSlot_fire_inlet" => (Finish.FlatPaint, 6),
                "KitSlot_dock_fender" => (Finish.WeatheredWood, 7),
                "KitSlot_attic_vent" => (Finish.PaintedMetal, 6),
                "KitSlot_entry_enamel" => (Finish.PaintedMetal, 6),
                "KitSlot_entry_diffuser" => (Finish.Glass, 20),
                "KitSlot_shopfront" => (Finish.Galvanised, 6),
                "KitSlot_signboard" => (Finish.FlatPaint, 7),
                _ => default
            };
            int variant = role == 19 ? DistantSash(name) : (int)FinishPaint(name, role, finish);
            return role == 0 ? Vector2.Zero : new Vector2((int)finish + 1, role + variant / 32f);
        }

        private static Finish FloorFinish(string name, bool home) => name switch
        {
            "multistorey-carpark" or "barn" or "shed" or "carport-store" or "cold-store" or "warehouse" or
            "factory" or "recycling-shed" or "council-depot" or "garage-workshop" or "packing-shed" or
            "substation-building" or "self-storage" or "water-treatment" or "grain-store" => Finish.ConcreteFloor,
            "house-cottage" or "house-farmhouse" or "house-r1e" or "house-workers-cottage" or "garden-shed" => Finish.WoodFloor,
            _ => home ? Finish.Laminate : Finish.Tile
        };

        private static ArrayMesh MergeSlots(Mesh src, string name, bool exteriorOnly, KitSignFace[] signs, KitGroundFloor floor = null)
        {
            var verts = new List<Vector3>();
            var normals = new List<Vector3>();
            var colors = new List<Color>();
            var uvs = new List<Vector2>();
            var surfaceKeys = new List<Vector2>();
            var indices = new List<int>();
            for (var s = 0; s < src.GetSurfaceCount(); s++)
            {
                var mat = src.SurfaceGetMaterial(s);
                var slot = mat?.ResourceName ?? "";
                if (exteriorOnly && (slot.EndsWith("_int", StringComparison.Ordinal) || slot == "KitSlot_stair")) continue;
                // Lift KitSlot_roof +0.045 m so flat roof membranes never Z-fight against coplanar KitSlot_wall/floor caps.
                float yBias = slot is "KitSlot_roof" or "KitSlot_roof_flue" or "KitSlot_rooflight_curb" or "KitSlot_rooflight_glass" ? 0.045f : 0f;
                AppendSurface(src.SurfaceGetArrays(s), mat as BaseMaterial3D, SurfaceKey(name, slot), yBias, verts, normals, colors, uvs, surfaceKeys, indices);
            }
            var notices = KitDoorNotices.Build(floor, exteriorOnly, verts, normals, surfaceKeys, indices);
            foreach (var notice in notices) KitDoorNotices.Append(notice, verts, normals, uvs, colors, surfaceKeys, indices);
            if (signs != null)
                foreach (var sign in signs) StorefrontLettering.Append(sign, name, verts, normals, colors, uvs, surfaceKeys, indices);
            if (!exteriorOnly && floor != null) KitLandingGraphics.Append(floor, verts, normals, colors, uvs, surfaceKeys, indices);
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = verts.ToArray();
            arrays[(int)Mesh.ArrayType.Normal] = normals.ToArray();
            arrays[(int)Mesh.ArrayType.Color] = colors.ToArray();
            arrays[(int)Mesh.ArrayType.TexUV] = uvs.ToArray();
            arrays[(int)Mesh.ArrayType.TexUV2] = surfaceKeys.ToArray();
            arrays[(int)Mesh.ArrayType.Index] = indices.ToArray();
            var mesh = new ArrayMesh();
            if (verts.Count > 0) mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            return mesh;
        }

        private static void AppendSurface(Godot.Collections.Array a, BaseMaterial3D mat, Vector2 surfaceKey, float yBias, List<Vector3> verts,
            List<Vector3> normals, List<Color> colors, List<Vector2> uvs, List<Vector2> surfaceKeys, List<int> indices)
        {
            var v = a[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var n = a[(int)Mesh.ArrayType.Normal].AsVector3Array();
            var idx = a[(int)Mesh.ArrayType.Index].AsInt32Array();
            var albedo = (mat?.AlbedoColor ?? Colors.Gray).SrgbToLinear(); // shader ALBEDO is linear
            var col = new Color(albedo.R, albedo.G, albedo.B, Mathf.RoundToInt(surfaceKey.Y) == 1 ? 1f : 0f);
            var rm = new Vector2(mat?.Roughness ?? 0.85f, mat?.Metallic ?? 0f);
            var apertureUv = Mathf.RoundToInt(surfaceKey.Y) == 19 ? a[(int)Mesh.ArrayType.TexUV].AsVector2Array() : null;
            var baseIndex = verts.Count;
            if (yBias != 0f)
                for (var i = 0; i < v.Length; i++) verts.Add(new Vector3(v[i].X, v[i].Y + yBias, v[i].Z));
            else
                verts.AddRange(v);
            for (var i = 0; i < v.Length; i++)
            {
                normals.Add(n.Length == v.Length ? n[i] : Vector3.Up);
                colors.Add(col);
                uvs.Add(apertureUv == null ? rm : apertureUv[i]);
                surfaceKeys.Add(surfaceKey);
            }
            if (idx.Length == 0) { for (var i = 0; i < v.Length; i++) indices.Add(baseIndex + i); return; }
            foreach (var i in idx) indices.Add(baseIndex + i);
        }

        private static KitArchMeta ExtractArchMeta(Mesh mesh)
        {
            if (mesh == null || mesh.GetSurfaceCount() <= 0)
                return new KitArchMeta(false, 0f, 0f, 0f, 0f, 0f, Array.Empty<KitDoorSlot>());
            var arrays = mesh.SurfaceGetArrays(0);
            if (arrays == null || arrays.Count <= (int)Mesh.ArrayType.TexUV)
                return new KitArchMeta(false, 0f, 0f, 0f, 0f, 0f, Array.Empty<KitDoorSlot>());
            var verts = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var cols = arrays[(int)Mesh.ArrayType.Color].AsColorArray();
            var uvs = arrays[(int)Mesh.ArrayType.TexUV].AsVector2Array();
            var keys = arrays[(int)Mesh.ArrayType.TexUV2].VariantType == Variant.Type.PackedVector2Array
                ? arrays[(int)Mesh.ArrayType.TexUV2].AsVector2Array() : null;
            if (verts == null || cols == null || uvs == null || verts.Length != cols.Length)
                return new KitArchMeta(false, 0f, 0f, 0f, 0f, 0f, Array.Empty<KitDoorSlot>());

            float wMinX = float.MaxValue, wMaxX = float.MinValue;
            float wMinZ = float.MaxValue, wMaxZ = float.MinValue, wMinY = float.MaxValue;
            var hasWall = false;
            var doorPts = new List<Vector3>(32);

            for (var i = 0; i < verts.Length; i++)
            {
                var v = verts[i];
                var c = cols[i];
                if (c.A > 0.5f)
                {
                    hasWall = true;
                    if (v.X < wMinX) wMinX = v.X;
                    if (v.X > wMaxX) wMaxX = v.X;
                    if (v.Z < wMinZ) wMinZ = v.Z;
                    if (v.Z > wMaxZ) wMaxZ = v.Z;
                    if (v.Y < wMinY) wMinY = v.Y;
                }
                else if (v.Y >= -0.10f && v.Y <= 1.0f && IsDoorVertex(keys, i, c, uvs[i]))
                {
                    doorPts.Add(v);
                }
            }
            if (!hasWall)
                return new KitArchMeta(false, 0f, 0f, 0f, 0f, 0f, Array.Empty<KitDoorSlot>());

            var doors = ClusterExteriorDoors(doorPts, wMinX, wMaxX, wMinZ, wMaxZ);
            return new KitArchMeta(true, wMinX, wMaxX, wMinZ, wMaxZ, wMinY, doors);
        }

        private static bool IsDoorVertex(Vector2[] keys, int index, Color color, Vector2 pbr) =>
            keys != null ? Mathf.RoundToInt(keys[index].Y) == 5 :
            pbr.X > 0.60f && color.R > 0.008f && color.R < 0.28f && color.R > color.G * 1.75f && color.R > color.B * 2.5f;

        private static KitDoorSlot[] ClusterExteriorDoors(
            List<Vector3> pts, float wMinX, float wMaxX, float wMinZ, float wMaxZ)
        {
            if (pts.Count == 0) return Array.Empty<KitDoorSlot>();
            const float wallTol = 0.42f;
            var ext = new List<(Vector3 P, int Side)>(pts.Count);
            for (var i = 0; i < pts.Count; i++)
            {
                var p = pts[i];
                int side = ClosestExteriorWallSide(p.X, p.Z, wMinX, wMaxX, wMinZ, wMaxZ, wallTol);
                if (side >= 0) ext.Add((p, side));
            }
            if (ext.Count == 0) return Array.Empty<KitDoorSlot>();

            var used = new bool[ext.Count];
            var result = new List<KitDoorSlot>(4);
            for (var i = 0; i < ext.Count && result.Count < 4; i++)
            {
                if (used[i]) continue;
                int side = ext[i].Side;
                float minX = ext[i].P.X, maxX = ext[i].P.X;
                float minZ = ext[i].P.Z, maxZ = ext[i].P.Z, minY = ext[i].P.Y;
                used[i] = true;
                for (var j = i + 1; j < ext.Count; j++)
                {
                    if (used[j] || ext[j].Side != side) continue;
                    var q = ext[j].P;
                    float distAlong = side < 2 ? MathF.Abs(q.Z - (minZ + maxZ) * 0.5f) : MathF.Abs(q.X - (minX + maxX) * 0.5f);
                    if (distAlong > 1.85f) continue;
                    used[j] = true;
                    if (q.X < minX) minX = q.X;
                    if (q.X > maxX) maxX = q.X;
                    if (q.Z < minZ) minZ = q.Z;
                    if (q.Z > maxZ) maxZ = q.Z;
                    if (q.Y < minY) minY = q.Y;
                }
                float width = Math.Clamp(side < 2 ? (maxZ - minZ) : (maxX - minX), 0.90f, 2.20f);
                result.Add(side switch
                {
                    0 => new KitDoorSlot(wMinX, minY, (minZ + maxZ) * 0.5f, -1f, 0f, width),
                    1 => new KitDoorSlot(wMaxX, minY, (minZ + maxZ) * 0.5f, 1f, 0f, width),
                    2 => new KitDoorSlot((minX + maxX) * 0.5f, minY, wMinZ, 0f, -1f, width),
                    _ => new KitDoorSlot((minX + maxX) * 0.5f, minY, wMaxZ, 0f, 1f, width),
                });
            }
            return result.ToArray();
        }

        private static int ClosestExteriorWallSide(
            float x, float z, float wMinX, float wMaxX, float wMinZ, float wMaxZ, float tol)
        {
            float d0 = MathF.Abs(x - wMinX), d1 = MathF.Abs(x - wMaxX);
            float d2 = MathF.Abs(z - wMinZ), d3 = MathF.Abs(z - wMaxZ);
            float best = d0; int side = 0;
            if (d1 < best) { best = d1; side = 1; }
            if (d2 < best) { best = d2; side = 2; }
            if (d3 < best) { best = d3; side = 3; }
            return best <= tol ? side : -1;
        }
    }
}
