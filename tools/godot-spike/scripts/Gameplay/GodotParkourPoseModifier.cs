// GodotParkourPoseModifier.cs — Zero-alloc Godot 4.7 SkeletonModifier3D driving expressive
// procedural parkour poses on PlayerRoot's Skeleton3D (ordered after UmaBodyDnaSkeletonModifier):
// One-Hand Vault, Two-Hand Pull-Over Mantle, Utility Pole Climb, and Skill/Stamina Fail Stumble,
// plus WorldSolidPropIndex (24m spatial grid) and stateless obstacle/probability rules.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Godot;

namespace Zombera.GodotSpike
{
    public enum ParkourKind : byte { None = 0, OneHandVault = 1, TwoHandPullOver = 2, PoleClimb = 3, FailStumble = 4 }

    public readonly struct WorldObstacleCircle
    {
        public readonly float X, Z, RadiusM, HeightM;
        public readonly bool IsClimbablePole;
        public readonly byte Kind; // 0=Generic, 1=UtilityPole, 2=StreetLamp, 3=Tree, 4=Boulder, 5=Furniture/Sign/Dumpster
        public WorldObstacleCircle(float x, float z, float radiusM, float heightM, bool isClimbablePole, byte kind)
        { X = x; Z = z; RadiusM = radiusM; HeightM = heightM; IsClimbablePole = isClimbablePole; Kind = kind; }
    }

    public readonly record struct ParkourAndSolidWorldSelfTestResult(
        bool Pass, bool PoleBlockOk, bool GuardRailAutoVaultOk, bool SkillFailGateOk, bool PoleClimbOk,
        int SolidObstaclesIndexed, int GuardRailsIndexed, int ClimbablePolesIndexed, string Summary)
    {
        public string FormatSmokeLine() =>
            $"[ParkourAndSolidWorld] SelfTest={(Pass ? "PASS" : "FAIL")} PoleBlockOk={PoleBlockOk} " +
            $"GuardRailAutoVaultOk={GuardRailAutoVaultOk} SkillFailGateOk={SkillFailGateOk} PoleClimbOk={PoleClimbOk} " +
            $"Solid={SolidObstaclesIndexed} GuardRails={GuardRailsIndexed} Poles={ClimbablePolesIndexed} ({Summary})";
    }

    public static class ParkourObstacleRules
    {
        private static readonly string[] SolidMultiMeshExcludes =
        {
            "shadow", "fog", "wire", "cable", "lens", "globe", "paint", "stripe", "marking", "arrow",
            "curb", "sidewalk", "road", "terrain", "grass", "water", "ocean", "rain", "blood", "corpse",
            "decal", "spray", "stump", "limb", "ragdoll", "ring", "marker", "beacon", "chevron", "tracer",
            "flash", "smoke", "fire", "building", "roof", "wall", "room", "window", "door", "car", "veh",
            "svp_", "mil_", "zombie", "ped", "crowd", "tier1", "armor", "boat", "ripple", "splash",
            "shrub", "bush", "weed", "flower", "fern", "signsandguardrails", "streetmastsandpoles"
        };

        public static float ComputeSuccessChance(float heightM, bool isGuardRail, int agi, int str, float stamina)
        {
            if (isGuardRail || heightM <= 0.95f) return stamina < 5f ? 0f : Math.Clamp(0.98f + (agi - 1) * 0.01f, 0.98f, 1f);
            if (heightM <= 1.35f)
            {
                var baseC = Math.Clamp(0.85f + (agi - 1) * 0.0375f, 0.85f, 1f);
                if (stamina < 10f) return 0.12f;
                return stamina < 20f ? baseC * Math.Clamp(stamina / 20f, 0.25f, 1f) : baseC;
            }
            if (stamina < 15f) return 0f;
            var eff = agi * 0.6f + str * 0.4f;
            var tallBase = Math.Clamp(eff <= 5f ? 0.55f + MathF.Max(0f, eff - 1f) * 0.075f : 0.85f + MathF.Max(0f, eff - 5f) * 0.030f, 0.55f, 1f);
            if (stamina < 25f) tallBase *= 0.55f + 0.45f * ((stamina - 15f) / 10f);
            return Math.Clamp(tallBase, 0f, 1f);
        }

        public static bool TryClassifyPlacementItem(string prefab, byte defaultKind, float avgScale, out float radius, out float height, out bool isPole, out byte kind)
        {
            var s = Math.Clamp(avgScale, 0.4f, 3.0f); var n = prefab ?? "";
            isPole = false; kind = defaultKind; radius = 0.34f; height = 1.2f;
            if (HasAnyToken(n, "shrub", "bush", "grass", "weed", "fern", "flower", "hedge")) return false;
            if (defaultKind == 1 || HasAnyToken(n, "powerpole", "utilitypole", "traffic_signal", "signal")) { radius = 0.24f; height = 7.5f; isPole = true; kind = 1; return true; }
            if (defaultKind == 2 || HasAnyToken(n, "lamp", "lightpole")) { radius = 0.20f; height = 6.2f; isPole = true; kind = 2; return true; }
            if (TryClassifyStreetPropToken(n, out radius, out height)) { kind = 5; return true; }
            if (defaultKind == 3 || HasAnyToken(n, "tree", "pine", "gum", "palm", "oak", "birch", "maple", "cedar", "spruce", "euc")) { radius = Math.Clamp(0.32f * s, 0.24f, 0.72f); height = 8.0f; kind = 3; return true; }
            if (defaultKind == 4 || HasAnyToken(n, "boulder", "rock", "reef", "platform", "shelf")) { radius = Math.Clamp(0.75f * s, 0.42f, 2.20f); height = 1.6f; kind = 4; return true; }
            return true;
        }

        private static bool TryClassifyStreetPropToken(string n, out float radius, out float height)
        {
            radius = 0.34f; height = 1.2f;
            if (HasAnyToken(n, "bench")) { radius = 0.62f; height = 0.85f; return true; }
            if (HasAnyToken(n, "dumpster", "skip", "container")) { radius = 1.05f; height = 1.45f; return true; }
            if (HasAnyToken(n, "hydrant")) { radius = 0.24f; height = 0.78f; return true; }
            if (HasAnyToken(n, "mailbox")) { radius = 0.26f; height = 1.15f; return true; }
            if (HasAnyToken(n, "dustbin", "trash", "bin", "crate", "barrel")) { radius = 0.36f; height = 1.05f; return true; }
            if (HasAnyToken(n, "sign")) { radius = 0.15f; height = 2.6f; return true; }
            return false;
        }

        public static bool TryClassifyMultiMeshNode(string name, out byte kind, out bool isPole, out bool isGuardRail, out float rad, out float h)
        {
            kind = 0; isPole = false; isGuardRail = false; rad = 0.45f; h = 1.4f;
            if (string.IsNullOrEmpty(name)) return false;
            if (HasAnyToken(name, "guardrail", "guard_rail", "crashbarrier", "roadrail") && !name.Equals("SignsAndGuardrails", StringComparison.OrdinalIgnoreCase)) { isGuardRail = true; h = 0.85f; return true; }
            for (var i = 0; i < SolidMultiMeshExcludes.Length; i++) if (name.Contains(SolidMultiMeshExcludes[i], StringComparison.OrdinalIgnoreCase)) return false;
            if (HasAnyToken(name, "pole", "lamp", "mast", "floodlight", "signal")) { kind = 1; isPole = true; rad = 0.24f; h = 7.5f; return true; }
            if (HasAnyToken(name, "tree", "pine", "gum", "palm", "oak", "birch", "maple", "cedar", "spruce", "conifer", "broadleaf", "euc")) { kind = 3; rad = 0.34f; h = 8.0f; return true; }
            if (HasAnyToken(name, "boulder", "rock", "stone")) { kind = 4; rad = 0.65f; h = 1.6f; return true; }
            if (HasAnyToken(name, "dumpster", "skip", "container", "shelter")) { kind = 5; rad = 1.05f; h = 1.6f; return true; }
            if (HasAnyToken(name, "hydrant", "mailbox", "bench", "trash", "bin", "crate", "woodbox", "alleyclutter", "roadblock", "barrier", "cone", "tire", "utilitybox", "hvac", "streetfurniture", "shopsidewalkprops", "campdressing", "perimeterfence", "streetprop", "bollard", "barrel", "pallet", "sign"))
            { kind = 5; rad = HasAnyToken(name, "cone", "hydrant", "mailbox", "sign") ? 0.24f : 0.50f; h = 1.15f; return true; }
            return false;
        }

        public static Vector2 ComputeSegmentNormal(in WorldCollisionSegment seg) { float dx = seg.Bx - seg.Ax, dz = seg.Bz - seg.Az, invL = 1f / MathF.Max(0.01f, MathF.Sqrt(dx * dx + dz * dz)); return new Vector2(-dz * invL, dx * invL); }
        public static bool HasAnyToken(string s, params string[] tokens) { if (string.IsNullOrEmpty(s)) return false; for (var i = 0; i < tokens.Length; i++) if (s.Contains(tokens[i], StringComparison.OrdinalIgnoreCase)) return true; return false; }
    }

    public sealed class WorldSolidPropIndex
    {
        private const float CellM = 24f;
        private static readonly (string File, byte DefaultKind)[] PlacementFiles =
        {
            ("placements-power-lines.json", 1), ("placements-poles.json", 1), ("placements-street-lamps.json", 2),
            ("placements-traffic-lights.json", 1), ("placements-street-signs.json", 5), ("placements-street-furniture.json", 5),
            ("placements-props.json", 5), ("placements-city-trees.json", 3), ("placements-trees.json", 3),
            ("placements-parks.json", 3), ("placements-water-surfaces-rocks.json", 4)
        };

        private readonly List<WorldObstacleCircle> _circles = new(4096);
        private readonly Dictionary<long, List<int>> _grid = new(512);
        private readonly List<int> _queryScratch = new(64);
        private readonly HashSet<int> _seenScratch = new(64);
        private readonly Dictionary<ulong, ulong> _mmSigs = new(64);

        public int Count => _circles.Count;
        public int ClimbablePoleCount { get; private set; }
        public void Clear() { _circles.Clear(); _grid.Clear(); _mmSigs.Clear(); ClimbablePoleCount = 0; }
        public bool CheckOrUpdateMultiMeshSig(ulong nodeId, ulong sig) { if (_mmSigs.TryGetValue(nodeId, out var prev) && prev == sig) return false; _mmSigs[nodeId] = sig; return true; }

        private void AddToGrid(int idx, float x, float z, float pad)
        {
            int minGx = (int)MathF.Floor((x - pad) / CellM), maxGx = (int)MathF.Floor((x + pad) / CellM);
            int minGz = (int)MathF.Floor((z - pad) / CellM), maxGz = (int)MathF.Floor((z + pad) / CellM);
            for (var gx = minGx; gx <= maxGx; gx++)
                for (var gz = minGz; gz <= maxGz; gz++)
                { var key = ((long)gx << 32) | (uint)gz; if (!_grid.TryGetValue(key, out var list)) { list = new List<int>(8); _grid[key] = list; } list.Add(idx); }
        }

        public void Add(WorldObstacleCircle c, bool deduplicate)
        {
            if (c.RadiusM < 0.06f || !float.IsFinite(c.X) || !float.IsFinite(c.Z)) return;
            if (deduplicate && HasNearby(c.X, c.Z, 0.35f, c.IsClimbablePole)) return;
            var idx = _circles.Count; _circles.Add(c);
            if (c.IsClimbablePole) ClimbablePoleCount++;
            AddToGrid(idx, c.X, c.Z, c.RadiusM + 0.1f);
        }

        private bool HasNearby(float x, float z, float tolM, bool requirePoleMatch)
        {
            if (!_grid.TryGetValue(((long)(int)MathF.Floor(x / CellM) << 32) | (uint)(int)MathF.Floor(z / CellM), out var bucket)) return false;
            var tol2 = tolM * tolM;
            for (var i = 0; i < bucket.Count; i++) { var c = _circles[bucket[i]]; if (requirePoleMatch && !c.IsClimbablePole) continue; float dx = c.X - x, dz = c.Z - z; if (dx * dx + dz * dz <= tol2) return true; }
            return false;
        }

        private void QueryNearby(Vector2 centerXZ, float radiusM)
        {
            _queryScratch.Clear(); _seenScratch.Clear();
            int minGx = (int)MathF.Floor((centerXZ.X - radiusM) / CellM), maxGx = (int)MathF.Floor((centerXZ.X + radiusM) / CellM);
            int minGz = (int)MathF.Floor((centerXZ.Y - radiusM) / CellM), maxGz = (int)MathF.Floor((centerXZ.Y + radiusM) / CellM);
            for (var gx = minGx; gx <= maxGx; gx++)
                for (var gz = minGz; gz <= maxGz; gz++)
                    if (_grid.TryGetValue(((long)gx << 32) | (uint)gz, out var bucket)) for (var i = 0; i < bucket.Count; i++) if (_seenScratch.Add(bucket[i])) _queryScratch.Add(bucket[i]);
        }

        public void LoadPlacementFiles(string sceneJsonPath, Action<WorldCollisionSegment> addGuardRail)
        {
            if (string.IsNullOrWhiteSpace(sceneJsonPath)) return;
            var pDir = Path.Combine(Path.GetDirectoryName(sceneJsonPath) ?? "", "placements");
            if (!Directory.Exists(pDir)) return;
            for (var i = 0; i < PlacementFiles.Length; i++) LoadItemsFile(pDir, PlacementFiles[i].File, PlacementFiles[i].DefaultKind);
            LoadGuardRailFile(pDir, "placements-guardrails.json", addGuardRail);
            LoadGuardRailFile(pDir, "placements-guard-rails.json", addGuardRail);
        }

        private void LoadItemsFile(string pDir, string fileName, byte defaultKind)
        {
            var fp = Path.Combine(pDir, fileName);
            if (!File.Exists(fp)) return;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllBytes(fp));
                if (!doc.RootElement.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array) return;
                foreach (var it in items.EnumerateArray())
                {
                    if (!it.TryGetProperty("x", out var xe) || !it.TryGetProperty("z", out var ze)) continue;
                    var prefab = it.TryGetProperty("prefab", out var pf) && pf.ValueKind == JsonValueKind.String ? pf.GetString()
                        : (it.TryGetProperty("kind", out var kd) && kd.ValueKind == JsonValueKind.String ? kd.GetString() : "");
                    var sx = it.TryGetProperty("sx", out var sxe) && sxe.ValueKind == JsonValueKind.Number ? sxe.GetSingle() : 1f;
                    var sz = it.TryGetProperty("sz", out var sze) && sze.ValueKind == JsonValueKind.Number ? sze.GetSingle() : sx;
                    if (ParkourObstacleRules.TryClassifyPlacementItem(prefab, defaultKind, (MathF.Abs(sx) + MathF.Abs(sz)) * 0.5f, out var r, out var h, out var isPole, out var kind))
                        Add(new WorldObstacleCircle(xe.GetSingle(), ze.GetSingle(), r, h, isPole, kind), deduplicate: false);
                }
            }
            catch (Exception ex) { GD.PrintErr($"[COLLISION] prop load skipped ({fileName}): {ex.Message}"); }
        }

        private static void LoadGuardRailFile(string pDir, string fileName, Action<WorldCollisionSegment> addGuardRail)
        {
            var fp = Path.Combine(pDir, fileName);
            if (!File.Exists(fp) || addGuardRail == null) return;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllBytes(fp));
                if (!doc.RootElement.TryGetProperty("polylines", out var lines) || lines.ValueKind != JsonValueKind.Array) return;
                foreach (var line in lines.EnumerateArray())
                {
                    if (!line.TryGetProperty("points", out var pts) || pts.ValueKind != JsonValueKind.Array) continue;
                    bool hasPrev = false; float px = 0f, pz = 0f;
                    foreach (var pt in pts.EnumerateArray())
                    {
                        if (pt.GetArrayLength() < 3) continue;
                        float x = pt[0].GetSingle(), z = pt[2].GetSingle();
                        if (hasPrev && (x - px) * (x - px) + (z - pz) * (z - pz) > 0.04f) addGuardRail(new WorldCollisionSegment(px, pz, x, z, 0.85f, true, 0.14f, isGuardRail: true));
                        px = x; pz = z; hasPrev = true;
                    }
                }
            }
            catch { /* optional guard-rail placement file */ }
        }

        public void ResolveCirclePushout(ref Vector2 pos, Vector2 moveDir, float playerRadius, float playerY, int ignoredPoleIdx)
        {
            if (_circles.Count == 0) return;
            QueryNearby(pos, playerRadius + 2.5f);
            for (var i = 0; i < _queryScratch.Count; i++)
            {
                var idx = _queryScratch[i];
                if (idx == ignoredPoleIdx) continue;
                var c = _circles[idx];
                if (playerY >= c.HeightM + 0.15f) continue;
                var minDist = playerRadius + c.RadiusM;
                float dx = pos.X - c.X, dz = pos.Y - c.Z, d2 = dx * dx + dz * dz;
                if (d2 >= minDist * minDist) continue;
                if (d2 < 1e-6f) pos -= (moveDir.LengthSquared() > 1e-4f ? moveDir : Vector2.Right) * minDist;
                else { var invD = 1f / MathF.Sqrt(d2); pos = new Vector2(c.X + dx * invD * minDist, c.Z + dz * invD * minDist); }
            }
        }

        public bool TryFindClimbablePoleAhead(Vector2 posXZ, Vector2 fwdXZ, float rangeM, out int hitIdx, out WorldObstacleCircle hitPole)
        {
            hitIdx = -1; hitPole = default;
            if (_circles.Count == 0) return false;
            QueryNearby(posXZ, rangeM + 1.2f);
            var bestDist = rangeM;
            for (var i = 0; i < _queryScratch.Count; i++)
            {
                var idx = _queryScratch[i]; var c = _circles[idx];
                if (!c.IsClimbablePole) continue;
                var toPole = new Vector2(c.X - posXZ.X, c.Z - posXZ.Y); var dist = toPole.Length();
                if (dist > bestDist + c.RadiusM || dist < 0.05f || (toPole / dist).Dot(fwdXZ) < 0.45f) continue;
                bestDist = dist; hitIdx = idx; hitPole = c;
            }
            return hitIdx >= 0;
        }
    }

    public sealed partial class UmaParkourPoseModifier : SkeletonModifier3D
    {
        public const string ModifierNodeName = "UmaParkourPoseModifier";
        private struct IdempotentRot { public Quaternion LastWritten, LastDelta; public bool HasLast; }

        private int _hips = -1, _spine = -1, _spine1 = -1, _head = -1;
        private int _lSh = -1, _lArm = -1, _lFore = -1, _lHand = -1, _rSh = -1, _rArm = -1, _rFore = -1, _rHand = -1;
        private int _lUpLeg = -1, _lLeg = -1, _lFoot = -1, _rUpLeg = -1, _rLeg = -1, _rFoot = -1;
        private Vector3 _actorLeft = Vector3.Right, _actorUp = Vector3.Up, _actorFwd = Vector3.Back;
        private float _m2s = 1f, _phase01, _blendWeight, _climbCycle;
        private bool _cacheDirty = true, _useLeftHand = true, _hasLastHips;
        private ParkourKind _kind = ParkourKind.None;
        private Vector3 _lastWrittenHips, _lastHipsDelta;
        private IdempotentRot _hipsRot, _spineRot, _spine1Rot, _lHandRot, _rHandRot;

        public ParkourKind ActiveKind => _kind;
        public int LastBonesModified { get; private set; }

        public static UmaParkourPoseModifier EnsureAttached(Node3D playerRoot)
        {
            if (playerRoot == null || !GodotObject.IsInstanceValid(playerRoot)) return null;
            var skel = GodotGlbMeshExtractor.FindFirst<Skeleton3D>(playerRoot);
            if (skel == null || !GodotObject.IsInstanceValid(skel)) return null;
            var mod = skel.GetNodeOrNull<UmaParkourPoseModifier>(ModifierNodeName);
            if (mod == null) { mod = new UmaParkourPoseModifier { Name = ModifierNodeName, Active = true, Influence = 1f }; skel.AddChild(mod); }
            var dna = skel.GetNodeOrNull<Node>(GodotCharacterDnaApplier.ModifierNodeName);
            if (dna != null) { var target = Math.Min(dna.GetIndex() + 1, skel.GetChildCount() - 1); if (mod.GetIndex() != target) skel.MoveChild(mod, target); }
            return mod;
        }

        public void SetParkourPose(ParkourKind kind, float phase01, bool useLeftHand, float blendWeight, float climbCycle = 0f)
        { _kind = kind; _phase01 = Math.Clamp(phase01, 0f, 1f); _useLeftHand = useLeftHand; _blendWeight = Math.Clamp(blendWeight, 0f, 1f); _climbCycle = climbCycle; }

        public void ClearParkourPose() { _kind = ParkourKind.None; _phase01 = 0f; _blendWeight = 0f; _climbCycle = 0f; }
        public override void _SkeletonChanged(Skeleton3D oldSkeleton, Skeleton3D newSkeleton) => _cacheDirty = true;

        public override void _ProcessModificationWithDelta(double delta)
        {
            var skel = GetSkeleton();
            if (skel == null) return;
            if (_cacheDirty) RebuildBoneCache(skel);
            var w = Math.Clamp(_blendWeight * Influence, 0f, 1f);
            if (_kind == ParkourKind.None || w <= 0.001f) { UnwindResidualOffsets(skel); LastBonesModified = 0; return; }
            LastBonesModified = _kind switch
            {
                ParkourKind.OneHandVault => ApplyOneHandVault(skel, _phase01, _useLeftHand, w),
                ParkourKind.TwoHandPullOver => ApplyTwoHandPullOver(skel, _phase01, w),
                ParkourKind.PoleClimb => ApplyPoleClimb(skel, _climbCycle, w),
                ParkourKind.FailStumble => ApplyFailStumble(skel, _phase01, w),
                _ => 0
            };
        }

        private int ApplyOneHandVault(Skeleton3D skel, float t, bool useLeft, float w)
        {
            var s = useLeft ? 1f : -1f; var arc = MathF.Sin(t * MathF.PI);
            var plantW = w * SmoothPulse(t, 0.04f, 0.16f, 0.72f, 0.94f);
            var legW = w * SmoothPulse(t, 0.12f, 0.28f, 0.74f, 0.95f);
            var count = ApplyHipsShift(skel, _actorUp * (0.06f * arc * w))
                + ApplyTorsoEuler(skel, _hips, ref _hipsRot, 22f * arc, 16f * s * arc, -26f * s * arc, w)
                + ApplyTorsoEuler(skel, _spine, ref _spineRot, 14f * arc, -10f * s * arc, 10f * s * arc, w)
                + ApplyTorsoEuler(skel, _spine1, ref _spine1Rot, 10f * arc, -8f * s * arc, 6f * s * arc, w);
            var fwdSweep = Mathf.Lerp(0.56f, -0.34f, t);
            var plantU = (_actorFwd * fwdSweep - _actorUp * 0.80f + _actorLeft * (0.28f * s)).Normalized();
            var plantF = (_actorFwd * (fwdSweep * 0.65f) - _actorUp * 0.94f + _actorLeft * (0.12f * s)).Normalized();
            var offU = (-_actorLeft * (0.68f * s) + _actorFwd * 0.34f - _actorUp * 0.42f).Normalized();
            var offF = (_actorFwd * 0.74f - _actorLeft * (0.22f * s) + _actorUp * 0.30f).Normalized();
            if (useLeft) count += AimLimb(skel, _lArm, _lFore, plantU, plantW) + AimLimb(skel, _lFore, _lHand, plantF, plantW) + ApplyTorsoEuler(skel, _lHand, ref _lHandRot, -48f, 0f, 12f, plantW) + AimLimb(skel, _rArm, _rFore, offU, w * 0.85f) + AimLimb(skel, _rFore, _rHand, offF, w * 0.85f);
            else count += AimLimb(skel, _rArm, _rFore, plantU, plantW) + AimLimb(skel, _rFore, _rHand, plantF, plantW) + ApplyTorsoEuler(skel, _rHand, ref _rHandRot, -48f, 0f, -12f, plantW) + AimLimb(skel, _lArm, _lFore, offU, w * 0.85f) + AimLimb(skel, _lFore, _lHand, offF, w * 0.85f);
            var sweep = MathF.Sin(Math.Clamp((t - 0.08f) / 0.84f, 0f, 1f) * MathF.PI);
            var leadT = (_actorFwd * (0.58f * sweep) - _actorLeft * (0.66f * s * sweep) + _actorUp * (0.22f * sweep - 0.35f * (1f - sweep))).Normalized();
            var trailT = (_actorFwd * (0.36f * sweep) - _actorLeft * (0.58f * s * sweep) + _actorUp * (0.12f * sweep - 0.52f * (1f - sweep))).Normalized();
            var shin = (-_actorFwd * 0.55f - _actorUp * 0.72f - _actorLeft * (0.32f * s)).Normalized();
            return count + AimLimb(skel, _lUpLeg, _lLeg, useLeft ? leadT : trailT, legW) + AimLimb(skel, _rUpLeg, _rLeg, useLeft ? trailT : leadT, legW) + AimLimb(skel, _lLeg, _lFoot, shin, legW) + AimLimb(skel, _rLeg, _rFoot, shin, legW);
        }

        private int ApplyTwoHandPullOver(Skeleton3D skel, float t, float w)
        {
            if (t < 0.45f)
            {
                var p1 = t / 0.45f; var pull = SmoothStep(0.32f, 1.0f, p1);
                var lK = MathF.Sin(Math.Clamp(p1 * 1.45f, 0f, 1f) * MathF.PI); var rK = MathF.Sin(Math.Clamp((p1 - 0.30f) * 1.45f, 0f, 1f) * MathF.PI);
                return ApplyHipsShift(skel, _actorUp * (0.04f * pull * w)) + ApplyTorsoEuler(skel, _hips, ref _hipsRot, Mathf.Lerp(10f, 18f, pull), 0f, 0f, w)
                    + ApplyTorsoEuler(skel, _spine, ref _spineRot, Mathf.Lerp(-8f, 16f, pull), 0f, 0f, w) + ApplyTorsoEuler(skel, _spine1, ref _spine1Rot, Mathf.Lerp(-10f, 12f, pull), 0f, 0f, w)
                    + AimBothArms(skel, Mathf.Lerp(0.58f, 0.48f, pull), Mathf.Lerp(0.76f, -0.34f, pull), 0.30f, Mathf.Lerp(0.52f, 0.70f, pull), Mathf.Lerp(0.84f, 0.66f, pull), 0.14f, w)
                    + AimLimb(skel, _lUpLeg, _lLeg, (_actorFwd * (0.68f * lK) + _actorUp * (0.28f * lK - 0.88f * (1f - lK)) + _actorLeft * 0.12f).Normalized(), w)
                    + AimLimb(skel, _rUpLeg, _rLeg, (_actorFwd * (0.68f * rK) + _actorUp * (0.28f * rK - 0.88f * (1f - rK)) - _actorLeft * 0.12f).Normalized(), w)
                    + AimLimb(skel, _lLeg, _lFoot, (-_actorFwd * (0.42f * lK) - _actorUp * 0.90f).Normalized(), w) + AimLimb(skel, _rLeg, _rFoot, (-_actorFwd * (0.42f * rK) - _actorUp * 0.90f).Normalized(), w);
            }
            var p2 = (t - 0.45f) / 0.55f; var pushW = w * SmoothPulse(p2, 0f, 0.08f, 0.68f, 0.94f); var arc = MathF.Sin(p2 * MathF.PI);
            var pushFwd = Mathf.Lerp(0.32f, -0.28f, p2); var swing = SmoothPulse(p2, 0.02f, 0.28f, 0.66f, 0.92f);
            var thigh = (_actorFwd * (0.76f * swing) + _actorUp * (0.34f * swing - 0.85f * (1f - swing))).Normalized();
            var shin = (-_actorFwd * (0.58f * swing) - _actorUp * 0.80f).Normalized();
            return ApplyHipsShift(skel, _actorUp * ((0.08f * arc - 0.07f * SmoothStep(0.76f, 0.96f, p2)) * w))
                + ApplyTorsoEuler(skel, _hips, ref _hipsRot, 28f * arc, 0f, 0f, w) + ApplyTorsoEuler(skel, _spine, ref _spineRot, 18f * arc, 0f, 0f, w) + ApplyTorsoEuler(skel, _spine1, ref _spine1Rot, 10f * arc, 0f, 0f, w)
                + AimBothArms(skel, pushFwd, -0.82f, 0.28f, pushFwd * 0.45f, -0.95f, 0.18f, pushW)
                + ApplyTorsoEuler(skel, _lHand, ref _lHandRot, -52f, 0f, 0f, pushW) + ApplyTorsoEuler(skel, _rHand, ref _rHandRot, -52f, 0f, 0f, pushW)
                + AimLimb(skel, _lUpLeg, _lLeg, (thigh + _actorLeft * 0.12f).Normalized(), w) + AimLimb(skel, _rUpLeg, _rLeg, (thigh - _actorLeft * 0.12f).Normalized(), w)
                + AimLimb(skel, _lLeg, _lFoot, shin, w) + AimLimb(skel, _rLeg, _rFoot, shin, w);
        }

        private int ApplyPoleClimb(Skeleton3D skel, float cycle, float w)
        {
            var cyc = MathF.Sin(cycle * MathF.Tau);
            return ApplyHipsShift(skel, _actorFwd * (-0.04f * w))
                + ApplyTorsoEuler(skel, _hips, ref _hipsRot, 8f, 7f * cyc, -4f * cyc, w) + ApplyTorsoEuler(skel, _spine, ref _spineRot, 6f, -5f * cyc, 3f * cyc, w) + ApplyTorsoEuler(skel, _spine1, ref _spine1Rot, 4f, -4f * cyc, 2f * cyc, w)
                + AimLimb(skel, _lArm, _lFore, (_actorFwd * 0.72f + _actorUp * (0.26f + 0.50f * cyc) + _actorLeft * 0.30f).Normalized(), w)
                + AimLimb(skel, _lFore, _lHand, (_actorFwd * 0.76f + _actorUp * (0.44f + 0.34f * cyc) - _actorLeft * 0.38f).Normalized(), w)
                + AimLimb(skel, _rArm, _rFore, (_actorFwd * 0.72f + _actorUp * (0.26f - 0.50f * cyc) - _actorLeft * 0.30f).Normalized(), w)
                + AimLimb(skel, _rFore, _rHand, (_actorFwd * 0.76f + _actorUp * (0.44f - 0.34f * cyc) + _actorLeft * 0.38f).Normalized(), w)
                + AimLimb(skel, _lUpLeg, _lLeg, (_actorFwd * (0.54f - 0.34f * cyc) - _actorUp * (0.54f + 0.34f * cyc) + _actorLeft * 0.24f).Normalized(), w)
                + AimLimb(skel, _lLeg, _lFoot, (-_actorFwd * 0.22f - _actorUp * 0.88f - _actorLeft * 0.24f).Normalized(), w)
                + AimLimb(skel, _rUpLeg, _rLeg, (_actorFwd * (0.54f + 0.34f * cyc) - _actorUp * (0.54f - 0.34f * cyc) - _actorLeft * 0.24f).Normalized(), w)
                + AimLimb(skel, _rLeg, _rFoot, (-_actorFwd * 0.22f - _actorUp * 0.88f + _actorLeft * 0.24f).Normalized(), w);
        }

        private int ApplyFailStumble(Skeleton3D skel, float t, float w)
        {
            if (t < 0.38f)
            {
                var flail = SmoothStep(0.45f, 1.0f, t / 0.38f);
                return ApplyTorsoEuler(skel, _hips, ref _hipsRot, Mathf.Lerp(10f, -15f, flail), 0f, 8f * flail, w)
                    + ApplyTorsoEuler(skel, _spine, ref _spineRot, Mathf.Lerp(-8f, -14f, flail), 0f, 0f, w)
                    + AimBothArms(skel, Mathf.Lerp(0.74f, 0.30f, flail), Mathf.Lerp(0.62f, 0.32f, flail), Mathf.Lerp(0.22f, 0.78f, flail),
                        Mathf.Lerp(0.68f, 0.20f, flail), Mathf.Lerp(0.68f, 0.45f, flail), Mathf.Lerp(0.18f, 0.82f, flail), w);
            }
            var crouch = MathF.Sin(((t - 0.38f) / 0.62f) * MathF.PI);
            var thigh = (_actorFwd * (0.52f * crouch) - _actorUp * (0.85f - 0.25f * crouch)).Normalized();
            var shin = (-_actorFwd * (0.48f * crouch) - _actorUp * 0.86f).Normalized();
            return ApplyHipsShift(skel, _actorUp * (-0.16f * crouch * w)) + ApplyTorsoEuler(skel, _hips, ref _hipsRot, 24f * crouch, 0f, 0f, w)
                + ApplyTorsoEuler(skel, _spine, ref _spineRot, 18f * crouch, 0f, 0f, w) + AimBothArms(skel, 0.38f, -0.45f, 0.68f, 0.56f, -0.22f, 0.52f, w * crouch)
                + AimLimb(skel, _lUpLeg, _lLeg, (thigh + _actorLeft * 0.14f).Normalized(), w * crouch) + AimLimb(skel, _rUpLeg, _rLeg, (thigh - _actorLeft * 0.14f).Normalized(), w * crouch)
                + AimLimb(skel, _lLeg, _lFoot, shin, w * crouch) + AimLimb(skel, _rLeg, _rFoot, shin, w * crouch);
        }

        private int AimBothArms(Skeleton3D skel, float uFwd, float uUp, float uOut, float fFwd, float fUp, float fOut, float w) =>
            AimLimb(skel, _lArm, _lFore, (_actorFwd * uFwd + _actorUp * uUp + _actorLeft * uOut).Normalized(), w) +
            AimLimb(skel, _lFore, _lHand, (_actorFwd * fFwd + _actorUp * fUp + _actorLeft * fOut).Normalized(), w) +
            AimLimb(skel, _rArm, _rFore, (_actorFwd * uFwd + _actorUp * uUp - _actorLeft * uOut).Normalized(), w) +
            AimLimb(skel, _rFore, _rHand, (_actorFwd * fFwd + _actorUp * fUp - _actorLeft * fOut).Normalized(), w);

        private int AimLimb(Skeleton3D skel, int boneIdx, int childIdx, Vector3 desiredDirSkel, float w)
        {
            if (boneIdx < 0 || childIdx < 0 || w <= 0.001f || desiredDirSkel.LengthSquared() < 1e-4f) return 0;
            var curVec = skel.GetBoneGlobalPose(childIdx).Origin - skel.GetBoneGlobalPose(boneIdx).Origin;
            if (curVec.LengthSquared() < 1e-6f) return 0;
            var qSwing = ShortestArc(curVec.Normalized(), desiredDirSkel.Normalized());
            var pIdx = skel.GetBoneParent(boneIdx);
            var pRot = pIdx >= 0 ? skel.GetBoneGlobalPose(pIdx).Basis.Orthonormalized().GetRotationQuaternion() : Quaternion.Identity;
            var curLocal = skel.GetBonePoseRotation(boneIdx);
            var target = ((pRot.Inverse() * qSwing * pRot).Normalized() * curLocal).Normalized();
            skel.SetBonePoseRotation(boneIdx, w >= 0.999f ? target : curLocal.Slerp(target, w).Normalized());
            return 1;
        }

        private int ApplyTorsoEuler(Skeleton3D skel, int boneIdx, ref IdempotentRot slot, float pitchDeg, float yawDeg, float rollDeg, float w)
        {
            if (boneIdx < 0 || w <= 0.001f) return 0;
            var qSkel = new Quaternion(_actorLeft, Mathf.DegToRad(pitchDeg * w)) * new Quaternion(_actorUp, Mathf.DegToRad(yawDeg * w)) * new Quaternion(_actorFwd, Mathf.DegToRad(rollDeg * w));
            var pIdx = skel.GetBoneParent(boneIdx);
            var pRot = pIdx >= 0 ? skel.GetBoneGlobalPose(pIdx).Basis.Orthonormalized().GetRotationQuaternion() : Quaternion.Identity;
            var delta = (pRot.Inverse() * qSkel * pRot).Normalized();
            var cur = skel.GetBonePoseRotation(boneIdx);
            if (slot.HasLast && MathF.Abs(cur.Dot(slot.LastWritten)) > 0.999995f) cur = (slot.LastDelta.Inverse() * cur).Normalized();
            var next = (delta * cur).Normalized();
            skel.SetBonePoseRotation(boneIdx, next);
            slot.LastWritten = next; slot.LastDelta = delta; slot.HasLast = true;
            return 1;
        }

        private int ApplyHipsShift(Skeleton3D skel, Vector3 meterDeltaSkel)
        {
            if (_hips < 0) return 0;
            var pIdx = skel.GetBoneParent(_hips);
            var localDelta = (pIdx >= 0 ? skel.GetBoneGlobalRest(pIdx).Basis.Orthonormalized().Inverse() : Basis.Identity) * (meterDeltaSkel * _m2s);
            var cur = skel.GetBonePosePosition(_hips);
            if (_hasLastHips && cur.DistanceSquaredTo(_lastWrittenHips) < 1e-8f) cur -= _lastHipsDelta;
            var next = cur + localDelta;
            skel.SetBonePosePosition(_hips, next);
            _lastWrittenHips = next; _lastHipsDelta = localDelta; _hasLastHips = true;
            return 1;
        }

        private void UnwindResidualOffsets(Skeleton3D skel)
        {
            if (_hips >= 0 && _hasLastHips && skel.GetBonePosePosition(_hips).DistanceSquaredTo(_lastWrittenHips) < 1e-8f) skel.SetBonePosePosition(_hips, _lastWrittenHips - _lastHipsDelta);
            _hasLastHips = false;
            UnwindRot(skel, _hips, ref _hipsRot); UnwindRot(skel, _spine, ref _spineRot); UnwindRot(skel, _spine1, ref _spine1Rot);
            UnwindRot(skel, _lHand, ref _lHandRot); UnwindRot(skel, _rHand, ref _rHandRot);
        }

        private static void UnwindRot(Skeleton3D skel, int idx, ref IdempotentRot slot) { if (idx >= 0 && slot.HasLast && MathF.Abs(skel.GetBonePoseRotation(idx).Dot(slot.LastWritten)) > 0.999995f) skel.SetBonePoseRotation(idx, (slot.LastDelta.Inverse() * slot.LastWritten).Normalized()); slot.HasLast = false; }

        private void RebuildBoneCache(Skeleton3D skel)
        {
            _cacheDirty = false;
            _hips = ResolveBone(skel, "Hips"); _spine = ResolveBone(skel, "Spine"); _spine1 = ResolveBone(skel, "Spine1"); _head = ResolveBone(skel, "Head");
            _lSh = ResolveBone(skel, "LeftShoulder"); _lArm = ResolveBone(skel, "LeftArm"); _lFore = ResolveBone(skel, "LeftForeArm"); _lHand = ResolveBone(skel, "LeftHand");
            _rSh = ResolveBone(skel, "RightShoulder"); _rArm = ResolveBone(skel, "RightArm"); _rFore = ResolveBone(skel, "RightForeArm"); _rHand = ResolveBone(skel, "RightHand");
            _lUpLeg = ResolveBone(skel, "LeftUpLeg"); _lLeg = ResolveBone(skel, "LeftLeg"); _lFoot = ResolveBone(skel, "LeftFoot");
            _rUpLeg = ResolveBone(skel, "RightUpLeg"); _rLeg = ResolveBone(skel, "RightLeg"); _rFoot = ResolveBone(skel, "RightFoot");
            _m2s = 1f / MathF.Max(1e-4f, GodotCharacterDnaApplier.ResolveRestMeterScale(skel, false));
            _actorUp = _head >= 0 && _hips >= 0 ? (skel.GetBoneGlobalRest(_head).Origin - skel.GetBoneGlobalRest(_hips).Origin).Normalized() : Vector3.Up;
            _actorLeft = _lSh >= 0 && _rSh >= 0 ? (skel.GetBoneGlobalRest(_lSh).Origin - skel.GetBoneGlobalRest(_rSh).Origin).Normalized() : Vector3.Right;
            _actorFwd = _actorLeft.Cross(_actorUp).Normalized();
            if (_actorFwd.LengthSquared() < 0.5f) { _actorLeft = Vector3.Right; _actorUp = Vector3.Up; _actorFwd = Vector3.Back; } else _actorLeft = _actorUp.Cross(_actorFwd).Normalized();
        }

        private static Quaternion ShortestArc(Vector3 from, Vector3 to)
        {
            var dot = Math.Clamp(from.Dot(to), -1f, 1f);
            if (dot > 0.9999f) return Quaternion.Identity;
            if (dot < -0.9999f) return new Quaternion((MathF.Abs(from.Y) < 0.9f ? from.Cross(Vector3.Up) : from.Cross(Vector3.Right)).Normalized(), MathF.PI);
            var axis = from.Cross(to); var invS = 1f / MathF.Max(1e-5f, MathF.Sqrt((1f + dot) * 2f));
            return new Quaternion(axis.X * invS, axis.Y * invS, axis.Z * invS, MathF.Sqrt((1f + dot) * 0.5f)).Normalized();
        }

        private static float SmoothStep(float e0, float e1, float x) { var t = Math.Clamp((x - e0) / MathF.Max(1e-4f, e1 - e0), 0f, 1f); return t * t * (3f - 2f * t); }
        private static float SmoothPulse(float t, float in0, float in1, float out0, float out1) => SmoothStep(in0, in1, t) * (1f - SmoothStep(out0, out1, t));
        private static int ResolveBone(Skeleton3D skel, string name) => GodotCharacterRigPool.TryResolveUmaBoneName(skel, name, out var r) ? skel.FindBone(r) : -1;
    }
}
