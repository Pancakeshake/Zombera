// GodotZombieCrowdPerfGuard.cs — Zero-allocation D3D12 skeletal shadow-pass & distant animation
// governor for Tier-0 UMA zombie crowds and Tier-1 MultiMesh batches (W7-A1).
// Preserves 100% full-rate 60 Hz animation on all foreground/visible zombies (<= 32 m) while:
// (1) disabling secondary garment/hair/accessory shadow casting on all crowd zombies,
// (2) capping primary body shadow casters to the nearest 2-4 in-frustum zombies within 10 m
//     (relying on grounded Tier1ContactShadows + SSAO for outer horde members),
// (3) gating distant Tier-1 crowd MultiMesh directional shadows during active hordes, and
// (4) pausing strictly behind-camera (> 12 m) and staggering far (> 32 m) zombie AnimationPlayers.

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed class GodotZombieCrowdPerfGuard
    {
        private const int MaxTrackedSlots = 32;
        private const int MaxSecondaryMeshesPerSlot = 12;
        private const int MaxTier1ShadowBatches = 6;
        private const float MaxZombieShadowDistSq = 10.0f * 10.0f;
        private const float FullRateAnimDistSq = 32.0f * 32.0f;
        private const float BehindCamCullDistSq = 12.0f * 12.0f;
        private const float BehindCamDotThreshold = -0.35f;

        private struct CachedActorSlot
        {
            public Node3D Root;
            public Skeleton3D Skeleton;
            public AnimationPlayer Anim;
            public MeshInstance3D PrimaryBodyMesh;
            public MeshInstance3D[] SecondaryMeshes;
            public int SecondaryCount;
            public int LastSkelChildCount;
            public bool AnimPausedByGuard;
        }

        private struct ActiveZombieEntry
        {
            public int SlotIdx;
            public float DistSq;
            public bool InFront;
            public bool BehindFar;
        }

        private struct ActiveCivilianEntry
        {
            public int SlotIdx;
            public float DistSq;
        }

        private readonly CachedActorSlot[] _slots = new CachedActorSlot[MaxTrackedSlots];
        private readonly ActiveZombieEntry[] _zombieOrder = new ActiveZombieEntry[MaxTrackedSlots];
        private readonly ActiveCivilianEntry[] _civOrder = new ActiveCivilianEntry[MaxTrackedSlots];
        private readonly MultiMeshInstance3D[] _tier1CrowdBatches = new MultiMeshInstance3D[MaxTier1ShadowBatches];

        private Node3D _actorSystemRoot;
        private Node3D _tier0Host;
        private int _tier1BatchCount;
        private bool _tier1Resolved;
        private int _frameTick;

        public int LastActiveZombieCount { get; private set; }
        public int LastShadowCastingZombies { get; private set; }
        public int LastPausedOffscreenZombies { get; private set; }

        public void Initialize(Node3D actorSystemRoot)
        {
            _actorSystemRoot = actorSystemRoot;
            _tier0Host = null;
            _tier1BatchCount = 0;
            _tier1Resolved = false;
            _frameTick = 0;
            ResolveHierarchyNodes();
            var ok = RunSelfTest();
            GD.Print($"[ZombiePerfGuard] SelfTest={(ok ? "PASS" : "FAIL")} SmallCap={ComputeZombieShadowCap(4)} MedCap={ComputeZombieShadowCap(6)} DenseCap={ComputeZombieShadowCap(12)} Foreground60HzOk={ok}");
        }

        public static int ComputeZombieShadowCap(int activeZombieCount)
        {
            if (activeZombieCount <= 4) return 4;
            if (activeZombieCount <= 8) return 3;
            return 2;
        }

        public static bool ShouldKeepFullRateAnimation(float distSq, bool behindFar) =>
            distSq <= FullRateAnimDistSq && !behindFar;

        public static bool RunSelfTest()
        {
            var capsOk = ComputeZombieShadowCap(1) == 4
                && ComputeZombieShadowCap(4) == 4
                && ComputeZombieShadowCap(7) == 3
                && ComputeZombieShadowCap(12) == 2
                && ComputeZombieShadowCap(24) == 2;
            var fg60Ok = ShouldKeepFullRateAnimation(6.2f * 6.2f, behindFar: false)
                && ShouldKeepFullRateAnimation(28f * 28f, behindFar: false)
                && !ShouldKeepFullRateAnimation(15f * 15f, behindFar: true)
                && !ShouldKeepFullRateAnimation(38f * 38f, behindFar: false);
            return capsOk && fg60Ok;
        }

        public void ApplyPostSync(Camera3D cam, float focusX, float focusZ, int extraStressZombies)
        {
            _frameTick++;
            if (!EnsureHierarchyReady()) return;

            ResolveCameraFrame(cam, focusX, focusZ, out var camPos, out var camFwd, out var hasCam);
            var childCount = Math.Min(_tier0Host.GetChildCount(), MaxTrackedSlots);
            var zombieCount = 0;
            var civCount = 0;
            var visibleTier0 = 0;

            for (var i = 0; i < childCount; i++)
            {
                if (_tier0Host.GetChild(i) is not Node3D root) continue;
                ref var slot = ref _slots[i];
                SyncSlotCacheIfNeeded(ref slot, root);
                if (!root.Visible)
                {
                    slot.AnimPausedByGuard = false;
                    continue;
                }

                visibleTier0++;
                EvaluateActorRelativeToCamera(root.GlobalPosition, camPos, camFwd, hasCam, out var distSq, out var inFront, out var behindFar);
                if (IsZombieSlot(in slot))
                {
                    DisableAllSecondaryShadows(in slot);
                    _zombieOrder[zombieCount++] = new ActiveZombieEntry { SlotIdx = i, DistSq = distSq, InFront = inFront, BehindFar = behindFar };
                }
                else
                {
                    RestoreAnimationIfPaused(ref slot);
                    _civOrder[civCount++] = new ActiveCivilianEntry { SlotIdx = i, DistSq = distSq };
                }
            }

            ApplyZombieShadowAndAnimBudget(zombieCount);
            ApplyCivilianSecondaryShadowPolicy(civCount, zombieCount >= 4);
            SyncTier1CrowdShadows(zombieCount < 4 && visibleTier0 < 8 && extraStressZombies < 4);
            LastActiveZombieCount = zombieCount;
        }

        private bool EnsureHierarchyReady()
        {
            if (_tier0Host != null && GodotObject.IsInstanceValid(_tier0Host) && _tier1Resolved) return true;
            ResolveHierarchyNodes();
            return _tier0Host != null && GodotObject.IsInstanceValid(_tier0Host);
        }

        private void ResolveHierarchyNodes()
        {
            if (_actorSystemRoot == null || !GodotObject.IsInstanceValid(_actorSystemRoot)) return;
            var chars = _actorSystemRoot.GetNodeOrNull<Node3D>("RealCharacters");
            if (chars == null) return;
            _tier0Host = chars.GetNodeOrNull<Node3D>("Tier0SkinnedActors");
            if (_tier1Resolved) return;

            _tier1BatchCount = 0;
            TryTrackTier1Batch(chars, "Tier1Civilians");
            TryTrackTier1Batch(chars, "Tier1Zombies_A");
            TryTrackTier1Batch(chars, "Tier1Zombies_B");
            TryTrackTier1Batch(chars, "Tier1Zombies_C");
            _tier1Resolved = _tier1BatchCount > 0;
        }

        private void TryTrackTier1Batch(Node3D charsRoot, string nodeName)
        {
            if (_tier1BatchCount >= MaxTier1ShadowBatches) return;
            if (charsRoot.GetNodeOrNull<MultiMeshInstance3D>(nodeName) is { } mmi)
                _tier1CrowdBatches[_tier1BatchCount++] = mmi;
        }

        private static void ResolveCameraFrame(Camera3D cam, float focusX, float focusZ, out Vector3 camPos, out Vector3 camFwd, out bool hasCam)
        {
            if (cam != null && GodotObject.IsInstanceValid(cam))
            {
                camPos = cam.GlobalPosition;
                camFwd = -cam.GlobalTransform.Basis.Z;
                hasCam = true;
                return;
            }
            camPos = new Vector3(focusX, 0f, focusZ);
            camFwd = new Vector3(0f, 0f, -1f);
            hasCam = false;
        }

        private static void EvaluateActorRelativeToCamera(
            Vector3 actorPos, Vector3 camPos, Vector3 camFwd, bool hasCam,
            out float distSq, out bool inFront, out bool behindFar)
        {
            var dx = actorPos.X - camPos.X;
            var dz = actorPos.Z - camPos.Z;
            var dy = hasCam ? (actorPos.Y + 0.9f - camPos.Y) : 0f;
            distSq = dx * dx + dz * dz;
            if (!hasCam)
            {
                inFront = true;
                behindFar = false;
                return;
            }
            var d3Sq = distSq + dy * dy;
            if (d3Sq < 0.01f)
            {
                inFront = true;
                behindFar = false;
                return;
            }
            var dot = (dx * camFwd.X + dy * camFwd.Y + dz * camFwd.Z) / MathF.Sqrt(d3Sq);
            inFront = dot >= -0.15f;
            behindFar = distSq > BehindCamCullDistSq && dot < BehindCamDotThreshold;
        }

        private static void SyncSlotCacheIfNeeded(ref CachedActorSlot slot, Node3D root)
        {
            var sameRoot = slot.Root == root && slot.Skeleton != null && GodotObject.IsInstanceValid(slot.Skeleton);
            if (sameRoot && slot.Skeleton.GetChildCount() == slot.LastSkelChildCount) return;

            slot.Root = root;
            slot.Skeleton = GodotGlbMeshExtractor.FindFirst<Skeleton3D>(root);
            slot.Anim = GodotGlbMeshExtractor.FindFirst<AnimationPlayer>(root);
            slot.SecondaryMeshes ??= new MeshInstance3D[MaxSecondaryMeshesPerSlot];
            slot.PrimaryBodyMesh = null;
            slot.SecondaryCount = 0;
            slot.LastSkelChildCount = slot.Skeleton != null ? slot.Skeleton.GetChildCount() : -1;
            CollectSlotMeshes(root, ref slot);
        }

        private static void CollectSlotMeshes(Node node, ref CachedActorSlot slot)
        {
            if (node is MeshInstance3D mi)
            {
                if (mi.GIMode != GeometryInstance3D.GIModeEnum.Disabled)
                    mi.GIMode = GeometryInstance3D.GIModeEnum.Disabled;
                ClassifySlotMesh(mi, ref slot);
            }
            var count = node.GetChildCount();
            for (var i = 0; i < count; i++) CollectSlotMeshes(node.GetChild(i), ref slot);
        }

        private static void ClassifySlotMesh(MeshInstance3D mi, ref CachedActorSlot slot)
        {
            var name = mi.Name.ToString();
            var isSecondary = name.StartsWith("G_", StringComparison.OrdinalIgnoreCase)
                || IsMinorAccessoryMesh(name);
            if (!isSecondary && slot.PrimaryBodyMesh == null)
            {
                slot.PrimaryBodyMesh = mi;
                return;
            }
            if (slot.SecondaryCount < MaxSecondaryMeshesPerSlot)
                slot.SecondaryMeshes[slot.SecondaryCount++] = mi;
        }

        private static bool IsMinorAccessoryMesh(string name) =>
            name.Contains("Hair", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Beard", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Backpack", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Hand", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Foot", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Feet", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Eye", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Teeth", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Tongue", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Lash", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Brow", StringComparison.OrdinalIgnoreCase);

        private static bool IsZombieSlot(in CachedActorSlot slot) =>
            slot.PrimaryBodyMesh != null
            && GodotObject.IsInstanceValid(slot.PrimaryBodyMesh)
            && slot.PrimaryBodyMesh.MaterialOverride is ShaderMaterial;

        private static void DisableAllSecondaryShadows(in CachedActorSlot slot)
        {
            for (var i = 0; i < slot.SecondaryCount; i++)
            {
                var mi = slot.SecondaryMeshes[i];
                if (mi == null || !GodotObject.IsInstanceValid(mi)) continue;
                if (mi.CastShadow != GeometryInstance3D.ShadowCastingSetting.Off)
                    mi.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            }
        }

        private static void RestoreAnimationIfPaused(ref CachedActorSlot slot)
        {
            if (!slot.AnimPausedByGuard) return;
            slot.AnimPausedByGuard = false;
            if (slot.Anim != null && GodotObject.IsInstanceValid(slot.Anim) && !slot.Anim.Active)
                slot.Anim.Active = true;
        }

        private void ApplyZombieShadowAndAnimBudget(int zombieCount)
        {
            SortActiveZombiesByDistance(zombieCount);
            var shadowCap = ComputeZombieShadowCap(zombieCount);
            var shadowsUsed = 0;
            var pausedCount = 0;

            for (var i = 0; i < zombieCount; i++)
            {
                ref readonly var entry = ref _zombieOrder[i];
                ref var slot = ref _slots[entry.SlotIdx];
                var castBody = shadowsUsed < shadowCap && entry.DistSq <= MaxZombieShadowDistSq && entry.InFront;
                if (castBody) shadowsUsed++;

                SetBodyMeshShadow(slot.PrimaryBodyMesh, castBody);
                if (ApplyZombieAnimationCadence(ref slot, entry.SlotIdx, entry.DistSq, entry.BehindFar))
                    pausedCount++;
            }

            LastShadowCastingZombies = shadowsUsed;
            LastPausedOffscreenZombies = pausedCount;
        }

        private void SortActiveZombiesByDistance(int count)
        {
            for (var i = 1; i < count; i++)
            {
                var key = _zombieOrder[i];
                var j = i - 1;
                while (j >= 0 && _zombieOrder[j].DistSq > key.DistSq)
                {
                    _zombieOrder[j + 1] = _zombieOrder[j];
                    j--;
                }
                _zombieOrder[j + 1] = key;
            }
        }

        private static void SetBodyMeshShadow(MeshInstance3D body, bool castShadow)
        {
            if (body == null || !GodotObject.IsInstanceValid(body)) return;
            var desired = castShadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off;
            if (body.CastShadow != desired) body.CastShadow = desired;
        }

        private bool ApplyZombieAnimationCadence(ref CachedActorSlot slot, int slotIdx, float distSq, bool behindFar)
        {
            var anim = slot.Anim;
            if (anim == null || !GodotObject.IsInstanceValid(anim)) return false;

            if (ShouldKeepFullRateAnimation(distSq, behindFar))
            {
                if (slot.AnimPausedByGuard && !anim.Active) anim.Active = true;
                slot.AnimPausedByGuard = false;
                return false;
            }

            var wantActive = !behindFar && ((_frameTick + slotIdx) & 1) == 0;
            if (anim.Active != wantActive) anim.Active = wantActive;
            slot.AnimPausedByGuard = !wantActive;
            return !wantActive;
        }

        private void ApplyCivilianSecondaryShadowPolicy(int civCount, bool hordeActive)
        {
            for (var i = 0; i < civCount; i++)
            {
                ref readonly var entry = ref _civOrder[i];
                if (!hordeActive && entry.DistSq <= MaxZombieShadowDistSq) continue;
                DisableAllSecondaryShadows(in _slots[entry.SlotIdx]);
            }
        }

        private void SyncTier1CrowdShadows(bool enableShadows)
        {
            if (!_tier1Resolved) return;
            var mode = enableShadows ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off;
            for (var i = 0; i < _tier1BatchCount; i++)
            {
                var mmi = _tier1CrowdBatches[i];
                if (mmi != null && GodotObject.IsInstanceValid(mmi) && mmi.CastShadow != mode)
                    mmi.CastShadow = mode;
            }
        }
    }
}
