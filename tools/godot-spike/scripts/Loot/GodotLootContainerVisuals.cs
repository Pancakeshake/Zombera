// GodotLootContainerVisuals.cs — Lane A17: Grounded rarity-tinted rim highlight, gentle proximity
// shimmer on nearby unopened loot containers, and hinged lid-open / looted visual state feedback.
// Zero per-frame GC allocations, CastShadow=Off, and inline .SrgbToLinear() on all MultiMesh colors.

using System;
using System.Collections.Generic;
using Godot;
using Zombera.Inventory;

namespace Zombera.GodotSpike
{
    public enum LootVisualRarity : byte { Standard = 0, Tools = 1, Medical = 2, HighValue = 3, OwnedTheft = 4 }

    public sealed class GodotLootContainerVisuals
    {
        public const int MaxVisibleContainers = 64;
        public const float HighlightRangeM = 28f;
        private const float ShimmerPeakRangeM = 10f;
        private const float OpenLidAngleRad = 1.18f; // ~68 degrees hinged back

        private static readonly Aabb WorldBoundsAabb = new(new Vector3(-20000f, -500f, -20000f), new Vector3(40000f, 3000f, 40000f));
        private static readonly Color ColStandard = new(0.84f, 0.80f, 0.70f);
        private static readonly Color ColTools = new(0.78f, 0.49f, 0.27f);
        private static readonly Color ColMedical = new(0.24f, 0.68f, 0.56f);
        private static readonly Color ColHighValue = new(0.88f, 0.66f, 0.22f);
        private static readonly Color ColTheftWarn = new(0.85f, 0.18f, 0.23f);
        private static readonly Color ColLidClosed = new(0.30f, 0.28f, 0.25f);
        private static readonly Color ColLidOpen = new(0.46f, 0.42f, 0.36f);
        private static readonly Color ColLidEmpty = new(0.18f, 0.18f, 0.20f);

        private readonly Dictionary<string, float> _lidAngles = new(64, StringComparer.Ordinal);
        private readonly HashSet<string> _openedOnce = new(64, StringComparer.Ordinal);

        private Node3D _root;
        private MultiMesh _rimMm;
        private MultiMesh _lidMm;
        private float _shimmerClock;

        public int VisibleRimCount { get; private set; }
        public int VisibleLidCount { get; private set; }
        public int ShimmeringUnopenedCount { get; private set; }

        public void Initialize(Node3D host)
        {
            if (host == null || _root != null) return;
            _root = new Node3D { Name = "ZomberaLootContainerVisuals" };
            host.AddChild(_root);

            var rimMesh = new TorusMesh { InnerRadius = 0.44f, OuterRadius = 0.56f, Rings = 14, RingSegments = 6 };
            _rimMm = CreatePool(_root, "LootProximityRimMM", rimMesh, roughness: 0.28f, emission: 0.55f);

            var lidMesh = new BoxMesh { Size = new Vector3(0.62f, 0.06f, 0.44f) };
            _lidMm = CreatePool(_root, "LootContainerLidMM", lidMesh, roughness: 0.66f, emission: 0f);
        }

        public void MarkContainerOpened(string containerId)
        {
            if (!string.IsNullOrEmpty(containerId)) _openedOnce.Add(containerId);
        }

        public float GetLidAngleRad(string containerId) =>
            !string.IsNullOrEmpty(containerId) && _lidAngles.TryGetValue(containerId, out var a) ? a : 0f;

        public void Update(float dt, Vector3 focusPos, IReadOnlyList<WorldLootContainer> containers, string openContainerId)
        {
            if (containers == null || _rimMm == null || _lidMm == null) return;
            _shimmerClock += Math.Clamp(dt, 0f, 0.10f);

            var maxRangeSq = HighlightRangeM * HighlightRangeM;
            var rimCount = 0;
            var lidCount = 0;
            var shimmerCount = 0;

            for (var i = 0; i < containers.Count && lidCount < MaxVisibleContainers; i++)
            {
                var c = containers[i];
                var dx = c.WorldPos.X - focusPos.X;
                var dz = c.WorldPos.Z - focusPos.Z;
                var dSq = dx * dx + dz * dz;
                if (dSq > maxRangeSq) continue;

                var dist = MathF.Sqrt(dSq);
                var isEmpty = c.LootGenerated && (c.Container == null || c.Container.Contents.Count == 0);
                var isCurrentlyOpen = !string.IsNullOrEmpty(openContainerId) && c.Id == openContainerId;
                var wasOpened = _openedOnce.Contains(c.Id) || isCurrentlyOpen;
                var targetAngle = isCurrentlyOpen ? OpenLidAngleRad : (isEmpty ? 0.48f : (wasOpened ? 0.22f : 0f));

                var curAngle = _lidAngles.TryGetValue(c.Id, out var prev) ? prev : 0f;
                var nextAngle = Mathf.Lerp(curAngle, targetAngle, Math.Clamp(dt * 9f, 0.08f, 1f));
                _lidAngles[c.Id] = nextAngle;

                UploadLidInstance(ref lidCount, c, nextAngle, isCurrentlyOpen, isEmpty);

                if (!isEmpty && rimCount < MaxVisibleContainers)
                {
                    var rarity = ClassifyRarity(c);
                    var proximity = 1f - Math.Clamp((dist - ShimmerPeakRangeM) / (HighlightRangeM - ShimmerPeakRangeM), 0f, 1f);
                    var pulse = 0.76f + 0.24f * (0.5f + 0.5f * MathF.Sin(_shimmerClock * 3.1f + (i & 31) * 0.7f));
                    var boost = isCurrentlyOpen ? 1.15f : (wasOpened ? 0.65f : pulse);
                    var intensity = Math.Clamp(proximity * boost, 0.18f, 1.15f);
                    UploadRimInstance(ref rimCount, c, rarity, intensity, isCurrentlyOpen);
                    if (!wasOpened) shimmerCount++;
                }
            }

            VisibleRimCount = rimCount;
            VisibleLidCount = lidCount;
            ShimmeringUnopenedCount = shimmerCount;
            _rimMm.VisibleInstanceCount = rimCount;
            _lidMm.VisibleInstanceCount = lidCount;
        }

        public static LootVisualRarity ClassifyRarity(WorldLootContainer c)
        {
            if (c.TheftDecision.IsTheft) return LootVisualRarity.OwnedTheft;
            if (c.Kind == ContainerKind.MedicineCabinet) return LootVisualRarity.Medical;
            if (c.Kind == ContainerKind.Locker || c.CorpseIsMilitary) return LootVisualRarity.HighValue;
            if (c.Kind == ContainerKind.Workbench) return LootVisualRarity.Tools;
            return LootVisualRarity.Standard;
        }

        public static Color ColorForRarity(LootVisualRarity rarity) => rarity switch
        {
            LootVisualRarity.Medical => ColMedical,
            LootVisualRarity.HighValue => ColHighValue,
            LootVisualRarity.Tools => ColTools,
            LootVisualRarity.OwnedTheft => ColTheftWarn,
            _ => ColStandard
        };

        public void ClearContainerState(string containerId)
        {
            if (string.IsNullOrEmpty(containerId)) return;
            _lidAngles.Remove(containerId);
            _openedOnce.Remove(containerId);
        }

        private void UploadRimInstance(ref int idx, WorldLootContainer c, LootVisualRarity rarity, float intensity, bool isOpen)
        {
            var baseCol = ColorForRarity(rarity);
            var tinted = new Color(baseCol.R * intensity, baseCol.G * intensity, baseCol.B * intensity, 1f);
            var scaleXZ = c.IsCorpse ? 1.15f : (isOpen ? 1.08f : 0.96f + intensity * 0.06f);
            var basis = Basis.FromScale(new Vector3(scaleXZ, 0.24f, scaleXZ));
            var pos = new Vector3(c.WorldPos.X, c.WorldPos.Y + 0.035f, c.WorldPos.Z);
            _rimMm.SetInstanceTransform(idx, new Transform3D(basis, pos));
            _rimMm.SetInstanceColor(idx, tinted.SrgbToLinear());
            idx++;
        }

        private void UploadLidInstance(ref int idx, WorldLootContainer c, float lidAngleRad, bool isOpen, bool isEmpty)
        {
            if (c.IsCorpse) return;
            var lidHeight = c.Kind == ContainerKind.Locker ? 1.12f : (c.Kind == ContainerKind.MedicineCabinet ? 1.28f : 0.62f);
            var hingeShiftZ = -0.22f * MathF.Sin(lidAngleRad);
            var hingeLiftY = 0.22f * MathF.Sin(lidAngleRad);
            var basis = Basis.FromEuler(new Vector3(-lidAngleRad, 0f, 0f));
            var pos = new Vector3(c.WorldPos.X, c.WorldPos.Y + lidHeight + hingeLiftY, c.WorldPos.Z + hingeShiftZ);
            var col = isEmpty ? ColLidEmpty : (isOpen ? ColLidOpen : ColLidClosed);
            _lidMm.SetInstanceTransform(idx, new Transform3D(basis, pos));
            _lidMm.SetInstanceColor(idx, col.SrgbToLinear());
            idx++;
        }

        private static MultiMesh CreatePool(Node3D parent, string name, Mesh mesh, float roughness, float emission)
        {
            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                InstanceCount = MaxVisibleContainers,
                VisibleInstanceCount = 0,
                Mesh = mesh
            };
            RenderingServer.MultimeshSetCustomAabb(mm.GetRid(), WorldBoundsAabb);
            var mat = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = roughness, Metallic = 0.08f };
            if (emission > 0f)
            {
                mat.EmissionEnabled = true;
                mat.Emission = new Color(0.55f, 0.52f, 0.45f);
                mat.EmissionEnergyMultiplier = emission;
            }
            parent.AddChild(new MultiMeshInstance3D
            {
                Name = name, Multimesh = mm, CustomAabb = WorldBoundsAabb,
                ExtraCullMargin = 16384f, IgnoreOcclusionCulling = true,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = mat
            });
            return mm;
        }
    }
}
