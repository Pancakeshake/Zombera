// GodotInteriorPropLibrary.cs — Milestone G26: Lazy-loaded, disk-cached (.res via GodotGlbMeshExtractor)
// real game-ready interior prop library with per-prop-id batched MultiMeshInstance3D rendering.
// Preserves real PBR atlas textures, seats every mesh bottom flush at Y=0, and falls back cleanly
// when any .glb is absent.

using System;
using System.Collections.Generic;
using System.IO;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed class GodotInteriorPropLibrary
    {
        private static readonly Aabb WorldBoundsAabb = new(new Vector3(-20000f, -500f, -20000f), new Vector3(40000f, 3000f, 40000f));

        private sealed class PropBatch
        {
            public readonly string PropId;
            public readonly ArrayMesh Mesh;
            public readonly Aabb Bounds;
            public readonly MultiMesh MultiMesh;
            public readonly MultiMeshInstance3D Instance;
            public readonly List<float> FabricVariants = new();
            public readonly List<Transform3D> Pending = new(16);

            public PropBatch(string propId, ArrayMesh mesh, MultiMesh mm, MultiMeshInstance3D inst)
            {
                PropId = propId; Mesh = mesh; Bounds = mesh.GetAabb(); MultiMesh = mm; Instance = inst;
            }
        }

        private readonly Dictionary<string, string> _glbPaths = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, PropBatch> _batches = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _failedIds = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _warmupQueue = new(64);
        private int _warmupCursor;

        private Node3D _root;

        public int AvailableGlbCount => _glbPaths.Count;
        public int LoadedGlbTypeCount => _batches.Count;
        public int LastFlushedInstances { get; private set; }
        public int LastFlushedGlbTypes { get; private set; }
        public bool HasPendingWarmup => _warmupCursor < _warmupQueue.Count;

        public void Initialize(Node3D parent, string interiorPropsDir)
        {
            if (parent == null) return;
            _root = new Node3D { Name = "InteriorRealProps" };
            parent.AddChild(_root);
            _glbPaths.Clear();
            _batches.Clear();
            _failedIds.Clear();
            _warmupQueue.Clear();
            _warmupCursor = 0;

            if (!string.IsNullOrWhiteSpace(interiorPropsDir) && Directory.Exists(interiorPropsDir))
                foreach (var file in Directory.EnumerateFiles(interiorPropsDir, "*.glb", SearchOption.TopDirectoryOnly))
                    _glbPaths[Path.GetFileNameWithoutExtension(file)] = file;
            foreach (var id in CraftedPieces)
                _glbPaths[id] = $"res://assets/furniture_craft/{id}.res";
        }

        private static readonly HashSet<string> CraftedPieces = new(StringComparer.OrdinalIgnoreCase)
        {
            "shop-bread-display", "shop-dispensary-display", "shop-otc-gondola",
            "retail-chilled-counter", "retail-cellar-rack", "retail-periodicals", "retail-plant-bench", "retail-paint-mixer",
            "retail-garment-rail", "retail-post-counter", "retail-checkout-lane", "retail-coffee-island", "retail-diner-booth",
            "retail-deck-oven", "retail-wrapping-counter", "retail-draught-bar", "retail-alterations",
            "retail-service-pass", "retail-packing-line", "retail-produce-island",
            "home-pram-bay", "home-tenant-lockers", "home-mop-sink", "home-hot-water", "home-potting", "home-walk-in-robe",
            "home-yoga", "home-change-booth", "home-concierge", "home-scullery", "home-game-table", "home-drying-airer", "home-luggage-rack",
            "home-boot-bench", "home-mailboxes", "home-cycle-rack", "home-recycling", "home-pantry", "home-linen",
            "home-repair-bench", "home-easel", "home-upright-piano", "home-treadmill", "home-transfer-shower", "home-play-shelf",
            "home-hob", "home-shower", "home-washer", "home-worktop", "home-sink-cabinet",
            "furniture-storage-oakwardrobe",
            "furniture-storage-darkwoodwardrobe-008",
            "furniture-beds-bed04",
            "furniture-beds-bed05",
            "furniture-seating-trackarmsofa",
            "furniture-seating-greyfabricsofa-011",
            "furniture-seating-armchairwoodarm",
            "furniture-tables-cornerofficedesk",
            "shopfittings-storage-grocerygondolashelf",
            "supermarket-storage-baggedgoodsshelf",
            "supermarket-storage-beveragejarshelf",
            "supermarket-storage-assortedgoodsshelf",
            "supermarket-doors-singledoordisplaycooler",
            "shopfittings-appliances-multideckcanfridge",
            "civic-book-stack", "civic-reading-carrel", "civic-exam-couch", "civic-instrument-cart",
            "civic-cafe-pair", "civic-cinema-row", "civic-cinema-screen", "civic-activity-table",
        };
        static GodotInteriorPropLibrary()
        {
            foreach (var program in CivicProgram.All)
            {
                CraftedPieces.Add(program.Primary);
                if (program.Companion != null) CraftedPieces.Add(program.Companion);
                if (program.Seating != null) CraftedPieces.Add(program.Seating);
            }
        }

        private ShaderMaterial _craftMaterial;

        internal static bool IsCrafted(string id) => id != null && CraftedPieces.Contains(id);

        internal static bool HasFabricVariants(string id) => IsCrafted(id) &&
            (id.StartsWith("furniture-beds-", StringComparison.Ordinal) || id.StartsWith("furniture-seating-", StringComparison.Ordinal));

        public void RegisterWarmupPropIds(IEnumerable<string> propIds)
        {
            if (propIds == null || _glbPaths.Count == 0) return;
            var seen = new HashSet<string>(_warmupQueue, StringComparer.OrdinalIgnoreCase);
            foreach (var rawId in propIds)
            {
                if (string.IsNullOrWhiteSpace(rawId) || !_glbPaths.ContainsKey(rawId)) continue;
                if (seen.Add(rawId)) _warmupQueue.Add(rawId);
            }
        }

        // Amortized idle GLB pre-warmup (<= 1 cached prop mesh per idle frame, Visible=false => 0 draw calls outside).
        public bool WarmupOneBatch()
        {
            while (_warmupCursor < _warmupQueue.Count)
            {
                var id = _warmupQueue[_warmupCursor++];
                if (_batches.ContainsKey(id) || _failedIds.Contains(id)) continue;
                GetOrLoadBatch(id);
                return true;
            }
            return false;
        }

        public bool HasPropGlb(string propId) =>
            !string.IsNullOrWhiteSpace(propId) && _glbPaths.ContainsKey(propId) && !_failedIds.Contains(propId);

        public int CountMatchedCatalogDefs(IReadOnlyDictionary<string, GodotInteriorPropDef> defs)
        {
            if (defs == null || _glbPaths.Count == 0) return 0;
            var matched = 0;
            foreach (var kv in defs)
                if (HasPropGlb(kv.Value?.PropId)) matched++;
            return matched;
        }

        public void BeginBatch()
        {
            foreach (var batch in _batches.Values) { batch.Pending.Clear(); batch.FabricVariants.Clear(); }
        }

        internal Vector3 FittedSize(string id, Vector3 targetSize)
        {
            var batch = GetOrLoadBatch(id);
            return batch == null ? targetSize : batch.Bounds.Size * FittedScale(batch.Bounds, targetSize);
        }

        private static Vector3 FittedScale(Aabb aabb, Vector3 targetSize)
        {
            var mW = MathF.Max(0.04f, aabb.Size.X);
            var mH = MathF.Max(0.04f, aabb.Size.Y);
            var mD = MathF.Max(0.04f, aabb.Size.Z);

            var tgtX = targetSize.X > 0.05f ? targetSize.X : mW;
            var tgtY = targetSize.Y > 0.05f ? targetSize.Y : mH;
            var tgtZ = targetSize.Z > 0.05f ? targetSize.Z : mD;

            var rx = tgtX / mW;
            var ry = tgtY / mH;
            var rz = tgtZ / mD;
            var uniform = Math.Clamp(MathF.Min(rx, MathF.Min(ry, rz)), 0.38f, 1.65f);
            return new Vector3(
                Math.Clamp(rx, uniform * 0.88f, uniform * 1.18f),
                Math.Clamp(ry, uniform * 0.88f, uniform * 1.18f),
                Math.Clamp(rz, uniform * 0.88f, uniform * 1.18f));

        }

        public bool TryEnqueueProp(
            string propId, Vector3 floorWorldPos, Basis worldBasis, Vector3 targetSize, float propYawOffsetDeg = 0f, int roomVariant = -1)
        {
            if (string.IsNullOrWhiteSpace(propId)) return false;
            var batch = GetOrLoadBatch(propId);
            if (batch == null) return false;

            var rot = MathF.Abs(propYawOffsetDeg) > 0.01f
                ? worldBasis * Basis.FromEuler(new Vector3(0f, Mathf.DegToRad(propYawOffsetDeg), 0f))
                : worldBasis;

            var aabb = batch.Bounds;
            var scale = FittedScale(aabb, targetSize);
            var cx = aabb.Position.X + aabb.Size.X * 0.5f;
            var cz = aabb.Position.Z + aabb.Size.Z * 0.5f;
            var localShift = new Vector3(-cx * scale.X, -aabb.Position.Y * scale.Y, -cz * scale.Z);
            if (batch.MultiMesh.UseCustomData) batch.FabricVariants.Add(roomVariant < 0 ? 0f : 1f + roomVariant % 5);
            batch.Pending.Add(new Transform3D(rot * Basis.FromScale(scale), floorWorldPos + rot * localShift));
            return true;
        }

        public void FlushBatches(out int totalInstances, out int activeGlbTypes, bool allowPropShadows = true)
        {
            totalInstances = 0;
            activeGlbTypes = 0;
            foreach (var kv in _batches)
            {
                var b = kv.Value;
                var count = b.Pending.Count;
                if (count == 0)
                {
                    b.MultiMesh.VisibleInstanceCount = 0;
                    b.Instance.Visible = false;
                    continue;
                }

                if (count > b.MultiMesh.InstanceCount)
                {
                    b.MultiMesh.InstanceCount = Math.Max(count, b.MultiMesh.InstanceCount * 2);
                    RenderingServer.MultimeshSetCustomAabb(b.MultiMesh.GetRid(), WorldBoundsAabb);
                }
                for (var i = 0; i < count; i++)
                {
                    b.MultiMesh.SetInstanceTransform(i, b.Pending[i]);
                    if (b.MultiMesh.UseCustomData) b.MultiMesh.SetInstanceCustomData(i, new Color(b.FabricVariants[i], 0f, 0f, 0f));
                }
                b.MultiMesh.VisibleInstanceCount = count;
                b.Instance.CastShadow = allowPropShadows && b.Bounds.Size.Y >= 0.75f
                    ? GeometryInstance3D.ShadowCastingSetting.On
                    : GeometryInstance3D.ShadowCastingSetting.Off;
                b.Instance.Visible = true;
                totalInstances += count;
                activeGlbTypes++;
            }
            LastFlushedInstances = totalInstances;
            LastFlushedGlbTypes = activeGlbTypes;
        }

        public void ClearVisible()
        {
            foreach (var kv in _batches)
            {
                kv.Value.MultiMesh.VisibleInstanceCount = 0;
                kv.Value.Instance.Visible = false;
            }
            LastFlushedInstances = 0;
            LastFlushedGlbTypes = 0;
        }

        private PropBatch GetOrLoadBatch(string propId)
        {
            if (_batches.TryGetValue(propId, out var existing)) return existing;
            if (_failedIds.Contains(propId) || _root == null || !_glbPaths.TryGetValue(propId, out var path)) return null;

            var crafted = IsCrafted(propId);
            var mesh = crafted ? ResourceLoader.Load<ArrayMesh>(path) : GodotGlbMeshExtractor.ExtractMergedMesh(path, out _, out _, out _);
            if (mesh == null || mesh.GetSurfaceCount() == 0)
            {
                _failedIds.Add(propId);
                return null;
            }
            if (crafted)
            {
                _craftMaterial ??= ResourceLoader.Load<ShaderMaterial>("res://assets/furniture_craft/furniture.tres");
                mesh.SurfaceSetMaterial(0, _craftMaterial);
            }
            else SanitizeMeshMaterialsForGodot(mesh);

            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = false,
                UseCustomData = HasFabricVariants(propId),
                InstanceCount = 16,
                VisibleInstanceCount = 0,
                Mesh = mesh
            };
            RenderingServer.MultimeshSetCustomAabb(mm.GetRid(), WorldBoundsAabb);

            var inst = new MultiMeshInstance3D
            {
                Name = $"PropMM_{propId}",
                Multimesh = mm,
                CustomAabb = WorldBoundsAabb,
                ExtraCullMargin = 16384f,
                IgnoreOcclusionCulling = true,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Visible = false
            };
            _root.AddChild(inst);

            var batch = new PropBatch(propId, mesh, mm, inst);
            _batches[propId] = batch;
            return batch;
        }

        private static void SanitizeMeshMaterialsForGodot(ArrayMesh mesh)
        {
            for (var s = 0; s < mesh.GetSurfaceCount(); s++)
            {
                if (mesh.SurfaceGetMaterial(s) is not StandardMaterial3D sm) continue;
                var arrays = mesh.SurfaceGetArrays(s);
                var hasTangents = arrays != null && arrays.Count > (int)Mesh.ArrayType.Tangent
                    && arrays[(int)Mesh.ArrayType.Tangent].VariantType != Variant.Type.Nil;
                if (sm.NormalEnabled && !hasTangents) sm.NormalEnabled = false;
                if (sm.RoughnessTexture == null) sm.Roughness = Math.Clamp(sm.Roughness, 0.38f, 0.90f);
                sm.CullMode = BaseMaterial3D.CullModeEnum.Disabled;
            }
        }
    }
}
