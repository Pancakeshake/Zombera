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
        public const float HighlightRangeM = GodotWorldLootSystem.DefaultInteractRadiusM;
        private const float OpenLidAngleRad = 1.18f; // ~68 degrees hinged back

        private static readonly Aabb WorldBoundsAabb = new(new Vector3(-20000f, -500f, -20000f), new Vector3(40000f, 3000f, 40000f));
        private static readonly Color ColStandard = new(0.80f, 0.76f, 0.66f);
        private static readonly Color ColTools = new(0.76f, 0.50f, 0.28f);
        private static readonly Color ColMedical = new(0.24f, 0.66f, 0.54f);
        private static readonly Color ColHighValue = new(0.84f, 0.64f, 0.24f);
        private static readonly Color ColTheftWarn = new(0.76f, 0.24f, 0.26f);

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

            // R3-8 (#16 Box 1): Subtle small ground ring (OuterRadius <= 0.34, emission <= 0.18) shown ONLY for the single
            // nearest interactable container within 3.2 m; floating dark lid boxes hidden completely (VisibleInstanceCount=0).
            var rimMesh = new TorusMesh { InnerRadius = 0.24f, OuterRadius = 0.32f, Rings = 14, RingSegments = 6 };
            _rimMm = CreatePool(_root, "LootProximityRimMM", rimMesh, roughness: 0.42f, emission: 0.15f);

            var lidMesh = new BoxMesh { Size = new Vector3(0.54f, 0.05f, 0.38f) };
            _lidMm = CreatePool(_root, "LootContainerLidMM", lidMesh, roughness: 0.66f, emission: 0f);
        }

        public void MarkContainerOpened(string containerId)
        {
            if (!string.IsNullOrEmpty(containerId)) _openedOnce.Add(containerId);
        }

        public float GetLidAngleRad(string containerId) =>
            !string.IsNullOrEmpty(containerId) && _lidAngles.TryGetValue(containerId, out var a) ? a : 0f;

        public void Update(
            float dt, Vector3 focusPos, IReadOnlyList<WorldLootContainer> containers, string openContainerId,
            int playerBuildingIndex = -2)
        {
            if (containers == null || _rimMm == null || _lidMm == null) return;
            _shimmerClock += Math.Clamp(dt, 0f, 0.10f);

            var maxRangeSq = HighlightRangeM * HighlightRangeM;
            WorldLootContainer nearest = null;
            var nearestDistSq = maxRangeSq;
            var nearestIdx = -1;

            for (var i = 0; i < containers.Count; i++)
            {
                var c = containers[i];
                var isCurrentlyOpen = !string.IsNullOrEmpty(openContainerId) && c.Id == openContainerId;
                if (!isCurrentlyOpen && playerBuildingIndex != -2 && c.BuildingIndex >= 0 && c.BuildingIndex != playerBuildingIndex)
                    continue;
                var dx = c.WorldPos.X - focusPos.X;
                var dz = c.WorldPos.Z - focusPos.Z;
                var dSq = dx * dx + dz * dz;
                if (!isCurrentlyOpen && (dSq > maxRangeSq || MathF.Abs(c.WorldPos.Y - focusPos.Y) > 2.4f)) continue;

                var isEmpty = c.LootGenerated && (c.Container == null || c.Container.Contents.Count == 0);
                var wasOpened = _openedOnce.Contains(c.Id) || isCurrentlyOpen;
                var targetAngle = isCurrentlyOpen ? OpenLidAngleRad : (isEmpty ? 0.48f : (wasOpened ? 0.22f : 0f));
                var curAngle = _lidAngles.TryGetValue(c.Id, out var prev) ? prev : 0f;
                _lidAngles[c.Id] = Mathf.Lerp(curAngle, targetAngle, Math.Clamp(dt * 9f, 0.08f, 1f));

                if (!isEmpty && dSq <= nearestDistSq) { nearestDistSq = dSq; nearest = c; nearestIdx = i; }
            }

            var rimCount = 0;
            var shimmerCount = 0;
            if (nearest != null)
            {
                var isOpen = !string.IsNullOrEmpty(openContainerId) && nearest.Id == openContainerId;
                var wasOpened = _openedOnce.Contains(nearest.Id) || isOpen;
                var pulse = 0.78f + 0.22f * (0.5f + 0.5f * MathF.Sin(_shimmerClock * 3.1f + (nearestIdx & 31) * 0.7f));
                var intensity = isOpen ? 0.92f : (wasOpened ? 0.55f : Math.Clamp(pulse * 0.80f, 0.35f, 0.85f));
                UploadRimInstance(ref rimCount, nearest, ClassifyRarity(nearest), intensity, isOpen);
                if (!wasOpened) shimmerCount = 1;
            }

            VisibleRimCount = rimCount;
            VisibleLidCount = 0;
            ShimmeringUnopenedCount = shimmerCount;
            _rimMm.VisibleInstanceCount = rimCount;
            _lidMm.VisibleInstanceCount = 0;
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
            var scaleXZ = c.IsCorpse ? 1.05f : (isOpen ? 1.02f : 0.94f);
            var basis = Basis.FromScale(new Vector3(scaleXZ, 0.18f, scaleXZ));
            var pos = new Vector3(c.WorldPos.X, c.WorldPos.Y + 0.025f, c.WorldPos.Z);
            _rimMm.SetInstanceTransform(idx, new Transform3D(basis, pos));
            _rimMm.SetInstanceColor(idx, tinted.SrgbToLinear());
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
