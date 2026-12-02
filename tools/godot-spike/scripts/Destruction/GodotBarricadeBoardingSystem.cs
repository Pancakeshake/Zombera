// GodotBarricadeBoardingSystem.cs — Lane L16: Layered 1..4 wood/metal window & door barricade
// boarding with progressive zombie siege damage states (Intact -> Chipped -> Splintered -> Broken)
// and live Jolt StaticBody3D colliders that disable upon breach. MultiMesh rendering & pooled
// wood-splinter debris live in GodotBarricadeBoardingSystem.Vfx.cs.

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public enum BarricadeMaterialKind : byte { WoodPlank, ReinforcedMetal }

    public enum BarricadeOpeningKind : byte { DoorEntry, WindowWest, WindowEast, WindowNorth }

    public enum BarricadeDamageStage : byte { Intact, Chipped, Splintered, Broken }

    public readonly record struct BarricadeDamageResult(
        int BarricadeId, int PreviousPlanks, int RemainingPlanks, BarricadeDamageStage OuterPlankStage,
        int PlanksBrokenThisHit, int SplintersSpawned, bool Breached, float RemainingHp);

    public sealed partial class GodotBarricadeBoardingSystem
    {
        public const int MaxBarricades = 48;
        public const int MaxPlanksPerOpening = 4;
        public const int MaxSplinters = 160;
        public const float WoodHpPerPlank = 40f;
        public const float MetalHpPerPlank = 85f;

        private struct BarricadeSlot
        {
            public bool Active;
            public int BuildingIndex;
            public BarricadeOpeningKind Opening;
            public BarricadeMaterialKind Material;
            public Vector3 Center;
            public float YawRad;
            public float Width;
            public float Height;
            public int InstalledPlanks;
            public float Hp;
            public float MaxHp;
            public StaticBody3D Body;
            public CollisionShape3D Collider;
        }

        private readonly BarricadeSlot[] _slots = new BarricadeSlot[MaxBarricades];
        private Node3D _root;
        private Func<float, float, float> _sampleGroundY;
        private bool _boardsDirty, _splintersDirty;

        public int ActiveBarricadeCount { get; private set; }
        public int ActiveWoodPlankInstances => _woodMm?.VisibleInstanceCount ?? 0;
        public int ActiveMetalPlankInstances => _metalMm?.VisibleInstanceCount ?? 0;
        public int ActiveFastenerInstances => _fastenerMm?.VisibleInstanceCount ?? 0;
        public int ActiveSplinterCount { get; private set; }
        public int SettledSplinterCount { get; private set; }
        public int TotalSplintersSpawned { get; private set; }
        public bool AllVfxShadowless => IsOff(_fastenerNode) && IsOff(_splinterNode);

        public void Initialize(Node3D parent, Func<float, float, float> sampleGroundY)
        {
            _sampleGroundY = sampleGroundY;
            if (parent == null || _root != null) return;
            _root = new Node3D { Name = "DestructionBarricadeBoardings" };
            parent.AddChild(_root);
            InitializeVfxBatches();
        }

        public int BoardOpening(
            int buildingIndex, BarricadeOpeningKind opening, Vector3 worldCenter, float yawRad,
            float openingWidth, float openingHeight, int plankCount, BarricadeMaterialKind material = BarricadeMaterialKind.WoodPlank)
        {
            var clampedPlanks = Math.Clamp(plankCount, 1, MaxPlanksPerOpening);
            var existingId = FindSlotByBuildingOpening(buildingIndex, opening);
            var slotId = existingId >= 0 ? existingId : AllocateSlot();
            if (slotId < 0) return -1;

            var maxHp = GetHpPerPlank(material) * clampedPlanks;
            ref var slot = ref _slots[slotId];
            var wasActive = slot.Active;
            slot.Active = true;
            slot.BuildingIndex = buildingIndex;
            slot.Opening = opening;
            slot.Material = material;
            slot.Center = worldCenter;
            slot.YawRad = yawRad;
            slot.Width = Math.Clamp(openingWidth, 0.9f, 3.2f);
            slot.Height = Math.Clamp(openingHeight, 0.9f, 2.6f);
            slot.InstalledPlanks = clampedPlanks;
            slot.MaxHp = maxHp;
            slot.Hp = maxHp;
            if (!wasActive) ActiveBarricadeCount++;

            EnsureSlotCollider(ref slot, slotId);
            _boardsDirty = true;
            UploadBoards();
            return slotId;
        }

        public BarricadeDamageResult DamageBarricade(int barricadeId, float damage, BuildingDamageSource source = BuildingDamageSource.ZombieMelee)
        {
            if (barricadeId < 0 || barricadeId >= MaxBarricades || !_slots[barricadeId].Active || damage <= 0f)
                return new BarricadeDamageResult(barricadeId, 0, 0, BarricadeDamageStage.Broken, 0, 0, true, 0f);

            ref var slot = ref _slots[barricadeId];
            var prevPlanks = ComputeActivePlanks(in slot);
            if (prevPlanks <= 0)
                return new BarricadeDamageResult(barricadeId, 0, 0, BarricadeDamageStage.Broken, 0, 0, true, 0f);

            var mult = ComputeDamageMultiplier(slot.Material, source);
            slot.Hp = MathF.Max(0f, slot.Hp - damage * mult);
            var remPlanks = ComputeActivePlanks(in slot);
            var broken = Math.Max(0, prevPlanks - remPlanks);
            var outerStage = ComputeOuterPlankStage(in slot, remPlanks);
            var breached = remPlanks == 0;

            if (slot.Collider != null && GodotObject.IsInstanceValid(slot.Collider))
                slot.Collider.Disabled = breached;

            var splinterCount = broken > 0 ? Math.Min(20, 9 + broken * 5) : (outerStage == BarricadeDamageStage.Splintered ? 7 : 4);
            SpawnSplinterBurst(in slot, prevPlanks - 1, splinterCount, broken > 0);
            _boardsDirty = true;
            UploadBoards();
            UploadSplinters();

            return new BarricadeDamageResult(barricadeId, prevPlanks, remPlanks, outerStage, broken, splinterCount, breached, slot.Hp);
        }

        public bool TryDamageBuildingBarricade(
            int buildingIndex, BarricadeOpeningKind opening, float damage, BuildingDamageSource source, out BarricadeDamageResult result)
        {
            var id = FindSlotByBuildingOpening(buildingIndex, opening);
            if (id < 0 || ComputeActivePlanks(in _slots[id]) <= 0) { result = default; return false; }
            result = DamageBarricade(id, damage, source);
            return true;
        }

        public bool TryGetBarricadeStatus(int barricadeId, out int activePlanks, out BarricadeDamageStage outerStage, out bool colliderDisabled, out float hp)
        {
            if (barricadeId < 0 || barricadeId >= MaxBarricades || !_slots[barricadeId].Active)
            {
                activePlanks = 0; outerStage = BarricadeDamageStage.Broken; colliderDisabled = true; hp = 0f;
                return false;
            }
            ref var s = ref _slots[barricadeId];
            activePlanks = ComputeActivePlanks(in s);
            outerStage = ComputeOuterPlankStage(in s, activePlanks);
            colliderDisabled = s.Collider == null || !GodotObject.IsInstanceValid(s.Collider) || s.Collider.Disabled;
            hp = s.Hp;
            return true;
        }

        public bool TryGetBarricadePositionAndMaterial(int barricadeId, out Vector3 center, out bool isMetal)
        {
            if (barricadeId < 0 || barricadeId >= MaxBarricades || !_slots[barricadeId].Active)
            {
                center = Vector3.Zero; isMetal = false;
                return false;
            }
            center = _slots[barricadeId].Center;
            isMetal = _slots[barricadeId].Material == BarricadeMaterialKind.ReinforcedMetal;
            return true;
        }

        public void Update(float dt)
        {
            if (dt <= 0f) return;
            StepSplinters(Math.Clamp(dt, 0.005f, 0.10f));
            if (_boardsDirty) UploadBoards();
            if (_splintersDirty) UploadSplinters();
        }

        public void Clear()
        {
            for (var i = 0; i < MaxBarricades; i++)
            {
                if (_slots[i].Body != null && GodotObject.IsInstanceValid(_slots[i].Body))
                    _slots[i].Body.QueueFree();
                _slots[i] = default;
            }
            ActiveBarricadeCount = 0;
            ClearVfxState();
        }

        private void EnsureSlotCollider(ref BarricadeSlot slot, int slotId)
        {
            if (_root == null) return;
            if (slot.Body == null || !GodotObject.IsInstanceValid(slot.Body))
            {
                slot.Body = new StaticBody3D { Name = $"BarricadeCol_{slotId}", CollisionLayer = 1, CollisionMask = 1 };
                slot.Collider = new CollisionShape3D { Name = "Shape" };
                slot.Body.AddChild(slot.Collider);
                _root.AddChild(slot.Body);
            }
            slot.Body.Transform = new Transform3D(Basis.FromEuler(new Vector3(0f, slot.YawRad, 0f)), slot.Center);
            slot.Collider.Shape = new BoxShape3D { Size = new Vector3(slot.Width + 0.14f, slot.Height, 0.22f) };
            slot.Collider.Disabled = ComputeActivePlanks(in slot) <= 0;
        }

        private int FindSlotByBuildingOpening(int buildingIndex, BarricadeOpeningKind opening)
        {
            for (var i = 0; i < MaxBarricades; i++)
                if (_slots[i].Active && _slots[i].BuildingIndex == buildingIndex && _slots[i].Opening == opening)
                    return i;
            return -1;
        }

        private int AllocateSlot()
        {
            for (var i = 0; i < MaxBarricades; i++) if (!_slots[i].Active) return i;
            for (var i = 0; i < MaxBarricades; i++) if (ComputeActivePlanks(in _slots[i]) <= 0) return i;
            return -1;
        }

        private static float GetHpPerPlank(BarricadeMaterialKind m) =>
            m == BarricadeMaterialKind.ReinforcedMetal ? MetalHpPerPlank : WoodHpPerPlank;

        private static int ComputeActivePlanks(in BarricadeSlot s) =>
            s.Hp <= 0.01f ? 0 : Math.Clamp((int)MathF.Ceiling(s.Hp / GetHpPerPlank(s.Material)), 0, s.InstalledPlanks);

        private static BarricadeDamageStage ComputeOuterPlankStage(in BarricadeSlot s, int activePlanks)
        {
            if (activePlanks <= 0) return BarricadeDamageStage.Broken;
            var per = GetHpPerPlank(s.Material);
            var ratio = Math.Clamp((s.Hp - (activePlanks - 1) * per) / per, 0f, 1f);
            if (ratio >= 0.70f) return BarricadeDamageStage.Intact;
            return ratio >= 0.35f ? BarricadeDamageStage.Chipped : BarricadeDamageStage.Splintered;
        }

        private static float ComputeDamageMultiplier(BarricadeMaterialKind mat, BuildingDamageSource src)
        {
            if (mat == BarricadeMaterialKind.ReinforcedMetal)
                return src switch { BuildingDamageSource.Explosive => 1.65f, BuildingDamageSource.VehicleRam => 1.45f, BuildingDamageSource.Fire => 0.30f, _ => 0.58f };
            return src switch { BuildingDamageSource.Explosive => 2.20f, BuildingDamageSource.Fire => 1.75f, BuildingDamageSource.ZombieMelee => 1.00f, _ => 1.10f };
        }
    }
}
