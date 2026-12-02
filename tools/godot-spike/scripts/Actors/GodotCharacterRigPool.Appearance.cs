// GodotCharacterRigPool.Appearance.cs — Live CharacterAppearanceProfile application onto the
// playable hero UMA rig (gender rig swap, GodotGarmentLibrary outfit slots, and clothing/skin/hair tints).

using System;
using System.Collections.Generic;
using Godot;
using Zombera.GodotSpike.Crowd;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotCharacterRigPool
    {
        private static readonly Color DefaultSkinTint = new(0.88f, 0.71f, 0.58f);
        private static readonly Color[] HairTints =
            { new(0.14f, 0.10f, 0.08f), new(0.30f, 0.19f, 0.12f), new(0.56f, 0.44f, 0.26f), new(0.46f, 0.20f, 0.12f), new(0.18f, 0.16f, 0.15f) };
        private static readonly Color[] NaturalSkinTints =
            { new(0.90f, 0.75f, 0.64f), new(0.86f, 0.69f, 0.56f), new(0.79f, 0.62f, 0.48f), new(0.69f, 0.50f, 0.37f), new(0.49f, 0.34f, 0.24f) };

        private CharacterAppearanceProfile _activeProfile = new();
        private AnimationLibrary _femaleCombatLibrary, _femaleZombieCombatLibrary;
        private ShaderMaterial _playerHairMat;

        public CharacterAppearanceProfile ActiveAppearanceProfile => _activeProfile;
        public bool PlayerIsFemale => _playerIsFemale;
        public int AttachedPlayerGarmentCount => _playerGarments.Count;

        private AnimationLibrary ResolveCombatLibraryForPlayer(AnimationPlayer anim, bool isFemale) =>
            ResolveLibraryForGender(_combatLibrary, ref _femaleCombatLibrary, anim, isFemale, _playerSkeleton);

        private AnimationLibrary ResolveZombieCombatLibraryForSlot(AnimationPlayer anim, bool isFemale, Skeleton3D skel) =>
            ResolveLibraryForGender(_zombieCombatLibrary, ref _femaleZombieCombatLibrary, anim, isFemale, skel);

        private static AnimationLibrary ResolveLibraryForGender(AnimationLibrary maleSrc, ref AnimationLibrary femaleCache, AnimationPlayer anim, bool isFemale, Skeleton3D skel)
        {
            if (maleSrc == null || anim == null) return null;
            if (!isFemale) return maleSrc;
            if (femaleCache != null) return femaleCache;
            var dstPrefix = ResolveSkeletonTrackPrefix(anim); var lib = new AnimationLibrary();
            foreach (var name in maleSrc.GetAnimationList())
            {
                if (maleSrc.GetAnimation(name)?.Duplicate(true) is not Animation dup) continue;
                RetargetClipTracksToSkeleton(dup, dstPrefix, skel); lib.AddAnimation(name, dup);
            }
            return femaleCache = lib;
        }

        private static string ResolveSkeletonTrackPrefix(AnimationPlayer anim)
        {
            foreach (var name in anim.GetAnimationList())
            {
                var clip = anim.GetAnimation(name); if (clip == null || clip.GetTrackCount() == 0) continue;
                var path = clip.TrackGetPath(0).ToString(); var colon = path.IndexOf(':'); if (colon > 0) return path.Substring(0, colon);
            }
            return "UMA_Female_Rig/Skeleton3D";
        }

        private static void RetargetClipTracksToSkeleton(Animation clip, string dstPrefix, Skeleton3D skel)
        {
            for (var t = clip.GetTrackCount() - 1; t >= 0; t--)
            {
                var raw = clip.TrackGetPath(t).ToString(); var colon = raw.IndexOf(':'); if (colon <= 0) continue;
                var sub = raw.Substring(colon + 1);
                if (skel != null && !sub.Contains('/')) { if (!TryResolveUmaBoneName(skel, sub, out var resolved)) { clip.RemoveTrack(t); continue; } sub = resolved; }
                clip.TrackSetPath(t, dstPrefix + ":" + sub);
            }
        }

        public void ApplyAppearanceProfile(CharacterAppearanceProfile profile, GodotSurvivorDraft draft)
        {
            if (profile == null) return;
            _activeProfile = GodotCharacterCreatorBridge.Normalize(profile);
            var resolved = draft ?? GodotCharacterCreatorBridge.ToDraft(_activeProfile);
            if (_activeProfile.BodyDna is { Length: >= DnaSliderIndex.Count })
                resolved.BodyDna = GodotCharacterDnaApplier.NormalizeDna(_activeProfile.BodyDna);
            ApplySurvivorDraft(resolved);
            ApplyExplicitProfileTints(_activeProfile);
        }

        private void ApplyPlayerOutfitPolish(GodotSurvivorDraft draft, Node3D rootOverride = null)
        {
            if (_playerSkeleton == null) return;
            var target = rootOverride ?? _playerRoot; var isFemale = draft?.IsFemale ?? _playerIsFemale;
            GodotCharacterHairBuilder.EnsureUndershirtAttached(_playerSkeleton, _garments, isFemale, _playerGarments);
            var fbHair = HairTints[draft != null ? Math.Abs(draft.HairTintIdx) % HairTints.Length : 0];
            var hairTint = !string.IsNullOrWhiteSpace(draft?.HairColorHex) ? GodotCharacterCreatorBridge.ParseHexOrDefault(draft.HairColorHex, fbHair) : fbHair;
            GodotCharacterHairBuilder.AttachHairToSkeleton(_playerSkeleton, isFemale, hairTint, out _playerHairMat);
            StyleNaturalHairMaterial(_playerHairMat, hairTint);
            TintBodySkinMeshes(target, draft != null ? NaturalSkinTints[Math.Abs(draft.SkinTintIdx) % NaturalSkinTints.Length] : DefaultSkinTint, isFemale);
            ApplyRigShadowPolicy(target, castPrimaryShadow: true);
        }

        private void ApplyExplicitProfileTints(CharacterAppearanceProfile profile)
        {
            if (_playerRoot == null || profile == null) return;
            var hairTint = GodotCharacterCreatorBridge.ParseHexOrDefault(profile.HairTintHex, HairTints[0]);
            TintChestGarments(_playerGarments, GodotCharacterCreatorBridge.ParseHexOrDefault(profile.ClothingTintHex, new Color(0.24f, 0.30f, 0.25f)));
            StyleNaturalHairMaterial(_playerHairMat, hairTint);
            TintNamedGarments(_playerGarments, "G_Hair", hairTint, 0.65f); TintNamedGarments(_playerGarments, "G_Beard", hairTint, 0.65f);
            TintBodySkinMeshes(_playerRoot, GodotCharacterCreatorBridge.ParseHexOrDefault(profile.SkinTintHex, DefaultSkinTint), _playerIsFemale);
        }

        private static void StyleNaturalHairMaterial(ShaderMaterial hairMat, Color hairTint)
        {
            if (hairMat == null) return;
            hairMat.SetShaderParameter("hair_color", hairTint);
            hairMat.SetShaderParameter("tip_color", hairTint.Lerp(new Color(0.32f, 0.24f, 0.18f), 0.20f));
            hairMat.SetShaderParameter("spec_color", hairTint.Lerp(new Color(0.28f, 0.22f, 0.18f), 0.35f) * 0.26f);
        }

        private static void ApplyZombieBodyMaterial(Node3D root, ShaderMaterial zombieMat)
        {
            if (root == null) return;
            var meshes = new List<MeshInstance3D>(8); GodotGlbMeshExtractor.CollectAll(root, meshes);
            for (var i = 0; i < meshes.Count; i++) if (!meshes[i].Name.ToString().StartsWith("G_", StringComparison.OrdinalIgnoreCase)) meshes[i].MaterialOverride = zombieMat;
        }

        private static void TintNamedGarments(List<MeshInstance3D> attached, string prefix, Color tint, float weight) { for (var i = 0; i < attached.Count; i++) if (attached[i] != null && attached[i].Name.ToString().StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) TintFirstSurface(attached[i], tint, weight); }
        private static void TintBodySkinMeshes(Node3D root, Color skinTint, bool isFemale = false) => ApplyUmaBodySkinAndHide(root, skinTint, isFemale);
        private static void TintFirstSurface(MeshInstance3D mi, Color tint, float w) { if (mi.Mesh == null || mi.Mesh.GetSurfaceCount() == 0 || (mi.GetSurfaceOverrideMaterial(0) ?? mi.GetActiveMaterial(0)) is not StandardMaterial3D sm) return; var c = (StandardMaterial3D)sm.Duplicate(); c.AlbedoColor = Colors.White.Lerp(tint, w); mi.SetSurfaceOverrideMaterial(0, c); }

        // Layered everyday civilian zombie outfits for close-up Tier-0 rigs (zero smooth mannequin tees, zero backpacks/SWAT).
        private static readonly string[][] Tier0MaleZombieOutfits =
        {
            new[] { "G_Chest_Plaid_Jacket", "G_Legs_Police_Pants", "G_Feet_Black_Canvas_Shoes" },
            new[] { "G_Chest_Denim_Jacket", "G_Legs_Suit_Pants", "G_Feet_Black_Canvas_Shoes" },
            new[] { "G_Chest_Brown_Leather_Jacket", "G_Legs_Camo_Pants", "G_Feet_Black_Dress_Shoes" },
            new[] { "G_Chest_Button_Up_Shirt", "G_Legs_Police_Pants", "G_Feet_Black_Canvas_Shoes" }
        };

        private static readonly string[][] Tier0FemaleZombieOutfits =
        {
            new[] { "G_Chest_Button_Up_Shirt", "G_Legs_Denim_Shorts", "G_Feet_Black_Canvas_Shoes" },
            new[] { "G_Chest_Brown_Leather_Jacket", "G_Legs_Leather_Pants", "G_Feet_Black_Dress_Shoes" },
            new[] { "G_Chest_Plaid_Jacket", "G_Legs_Suit_Pants", "G_Feet_Black_Canvas_Shoes" },
            new[] { "G_Chest_Denim_Jacket", "G_Legs_Camo_Pants", "G_Feet_Black_Canvas_Shoes" }
        };

        private static readonly Color[] Tier0ZombieShirtTints = { new(0.42f, 0.24f, 0.22f), new(0.26f, 0.34f, 0.44f), new(0.32f, 0.26f, 0.20f), new(0.40f, 0.36f, 0.28f) };
        private const int Stage3TrackCap = 64;
        private readonly Vector2[] _tier0PlacedXZ = new Vector2[MaxTier0Slots];
        private readonly EngagedZombieTrack[] _stage3Tracks = new EngagedZombieTrack[Stage3TrackCap];
        private int _tier0PlacedCount;
        private float _lastTier0HordeTimeSec = -1f, _tier0HordeDt = 0.016f;

        private Vector2 ResolveTier0PriorityOriginXZ(GameSimFrame frame)
        {
            var cam = _root != null && _root.IsInsideTree() ? _root.GetViewport()?.GetCamera3D() : null;
            return cam != null ? new Vector2(cam.GlobalPosition.X, cam.GlobalPosition.Z) : new Vector2(frame.FocusX, frame.FocusZ);
        }

        private int CollectNearestTier0Candidates(GameSimFrame frame, int extraStressZombies, float timeSec)
        {
            if (_maleTemplate == null) return 0;
            var count = 0;
            var fx = frame.FocusX; var fz = frame.FocusZ;
            var camXZ = ResolveTier0PriorityOriginXZ(frame);
            var cx = camXZ.X; var cz = camXZ.Y;
            var simZombies = frame.Zombies?.Count ?? 0;
            var slotLimit = SuppressTier0ForShowcase ? MaxShowcaseTier0Zombies
                : (extraStressZombies >= 100 || simZombies + Math.Max(0, extraStressZombies) >= 100 ? MaxHordeStressTier0Slots : MaxTier0Slots);

            if (!SuppressTier0ForShowcase)
            {
                if (frame.Squad != null)
                    for (var i = 0; i < frame.Squad.Count; i++)
                    {
                        var s = frame.Squad[i]; var dSq = MathF.Min(DistSq(s.X, s.Z, fx, fz), DistSq(s.X, s.Z, cx, cz));
                        if (dSq <= Tier0RadiusSq) TryInsertCandidate(ref count, slotLimit, PackKey(RoleSquad, s.Id), RoleSquad, dSq, IsFemaleSex(s.Sex), s.X, s.Y, s.Z, s.Yaw, s.Speed, s.Speed > 2.4f);
                    }
                if (frame.Pedestrians != null)
                    for (var i = 0; i < frame.Pedestrians.Count; i++)
                    {
                        var p = frame.Pedestrians[i]; var dSq = MathF.Min(DistSq(p.X, p.Z, fx, fz), DistSq(p.X, p.Z, cx, cz));
                        var pedSpd = p.Speed > 0.12f ? p.Speed : (!p.Paused && !string.IsNullOrEmpty(p.Gait) && !p.Gait.Equals("Idle", StringComparison.OrdinalIgnoreCase) ? 1.35f : 0f);
                        if (dSq <= Tier0RadiusSq) TryInsertCandidate(ref count, slotLimit, PackKey(RolePed, p.Id), RolePed, dSq, IsFemaleSex(p.Sex), p.X, p.Y, p.Z, p.Yaw, pedSpd, p.Fleeing);
                    }
            }

            CollectTier0ZombieCandidates(frame, extraStressZombies, timeSec, fx, fz, cx, cz, slotLimit, ref count);
            return count;
        }

        private void CollectTier0ZombieCandidates(GameSimFrame frame, int extraStressZombies, float timeSec, float fx, float fz, float cx, float cz, int slotLimit, ref int count)
        {
            UpdateTier0HordeClock(timeSec);
            var simCount = frame.Zombies?.Count ?? 0; var totalTarget = simCount + Math.Max(0, extraStressZombies);
            var isStage3Horde = extraStressZombies > 0 || frame.Outbreak >= 0.55f || string.Equals(frame.OutbreakPhase, "saturated", StringComparison.OrdinalIgnoreCase);
            var usePlayerGoal = frame.Player != null && DistSq(frame.Player.X, frame.Player.Z, fx, fz) <= 44f * 44f;
            float goalX = usePlayerGoal ? frame.Player.X : fx, goalZ = usePlayerGoal ? frame.Player.Z : fz;
            if (frame.Zombies != null)
                for (var i = 0; i < simCount; i++)
                {
                    var z = frame.Zombies[i]; float wx = z.X, wz = z.Z, zYaw = z.Yaw, zSpd = z.Speed;
                    if (SuppressTier0ForShowcase && DistSq(wx, wz, fx, fz) < 6.4f * 6.4f) continue;
                    var cState = ClassifyZombieCombatState(z.State, wx, wz, frame.Player?.X ?? fx, frame.Player?.Z ?? fz);
                    if (isStage3Horde && (extraStressZombies > 0 || simCount >= 4) && cState == 0 && zSpd < 1.15f && z.Health >= 79.5f)
                        StepTier0Stage3Horde(z.Id, goalX, goalZ, timeSec, ref wx, ref wz, ref zYaw, ref zSpd);
                    var dSq = MathF.Min(DistSq(wx, wz, fx, fz), DistSq(wx, wz, cx, cz));
                    if (dSq <= Tier0RadiusSq) TryInsertCandidate(ref count, slotLimit, PackKey(RoleZombie, z.Id), RoleZombie, dSq, IsFemaleSex(z.Sex), wx, z.Y, wz, zYaw, zSpd, string.Equals(z.State, "chasing", StringComparison.OrdinalIgnoreCase), cState);
                }
            if (extraStressZombies <= 0 || totalTarget >= 100) return;
            for (var k = 0; k < extraStressZombies; k++)
            {
                GodotTier1CrowdPool.ComputeShowcaseExtraSlot(k, extraStressZombies, fx, fz, timeSec, _nearbyBuildings, out var id, out var wx, out var wz, out var yaw, out var spd);
                StepTier0Stage3Horde(id, goalX, goalZ, timeSec, ref wx, ref wz, ref yaw, ref spd);
                var dSq = MathF.Min(DistSq(wx, wz, fx, fz), DistSq(wx, wz, cx, cz));
                if (dSq <= Tier0RadiusSq) TryInsertCandidate(ref count, slotLimit, PackKey(RoleZombie, id), RoleZombie, dSq, (k & 1) == 1, wx, 0f, wz, yaw, spd, (k & 3) == 0);
            }
        }

        private void UpdateTier0HordeClock(float timeSec)
        {
            if (timeSec < _lastTier0HordeTimeSec - 0.1f) { _lastTier0HordeTimeSec = timeSec; _tier0HordeDt = 0.016f; return; }
            if (timeSec <= _lastTier0HordeTimeSec + 1e-4f) return;
            _tier0HordeDt = _lastTier0HordeTimeSec >= 0f ? Math.Clamp(timeSec - _lastTier0HordeTimeSec, 0.008f, 0.10f) : 0.016f; _lastTier0HordeTimeSec = timeSec;
        }

        private ref EngagedZombieTrack AcquireStage3Track(int zombieId, float timeSec)
        {
            var start = (int)(GodotRealisticMovementHabits.HashU(zombieId) & (Stage3TrackCap - 1));
            int oldestIdx = start; var oldestTime = float.MaxValue;
            for (var p = 0; p < 6; p++)
            {
                var idx = (start + p) & (Stage3TrackCap - 1);
                if (!_stage3Tracks[idx].Active || _stage3Tracks[idx].ZombieId == zombieId) return ref _stage3Tracks[idx];
                if (_stage3Tracks[idx].LastTime < oldestTime) { oldestTime = _stage3Tracks[idx].LastTime; oldestIdx = idx; }
            }
            if (timeSec - oldestTime > 0.5f) _stage3Tracks[oldestIdx].Active = false;
            return ref _stage3Tracks[oldestIdx];
        }

        private void StepTier0Stage3Horde(int zombieId, float goalX, float goalZ, float timeSec, ref float wx, ref float wz, ref float yaw, ref float spd)
        {
            ref var tr = ref AcquireStage3Track(zombieId, timeSec);
            GodotRealisticMovementHabits.StepStage3HordeShamble(ref tr, zombieId, wx, wz, yaw, goalX, goalZ, timeSec, _tier0HordeDt, out wx, out wz, out yaw, out spd);
            GodotTier1CrowdPool.TryPushOutsideBuildings(_nearbyBuildings, ref wx, ref wz, 2.0f, zombieId); tr.X = wx; tr.Z = wz;
        }

        private void SyncStage3TrackPosition(int zombieId, float cx, float cz)
        {
            var start = (int)(GodotRealisticMovementHabits.HashU(zombieId) & (Stage3TrackCap - 1));
            for (var p = 0; p < 6; p++) { var idx = (start + p) & (Stage3TrackCap - 1); if (_stage3Tracks[idx].Active && _stage3Tracks[idx].ZombieId == zombieId) { _stage3Tracks[idx].X = cx; _stage3Tracks[idx].Z = cz; return; } }
        }

        private void EnforceTier0ShowcaseAndRepulsion(ref float cx, ref float cz, float focusX, float focusZ, int key)
        {
            if (SuppressTier0ForShowcase)
            {
                var dx = cx - focusX; var dz = cz - focusZ;
                var dSq = dx * dx + dz * dz;
                if (dSq < 6.6f * 6.6f)
                {
                    var ang = dSq > 1e-4f ? MathF.Atan2(dz, dx) : (Math.Abs(key) % 12) * (MathF.Tau / 12f);
                    cx = focusX + MathF.Cos(ang) * 6.8f; cz = focusZ + MathF.Sin(ang) * 6.8f;
                }
            }
            for (var i = 0; i < _tier0PlacedCount; i++)
            {
                var dx = cx - _tier0PlacedXZ[i].X; var dz = cz - _tier0PlacedXZ[i].Y;
                var dSq = dx * dx + dz * dz;
                if (dSq >= 2.1f * 2.1f) continue;
                var ang = dSq > 1e-4f ? MathF.Atan2(dz, dx) : (Math.Abs(key + i * 17) % 12) * (MathF.Tau / 12f);
                var push = 2.15f - MathF.Sqrt(MathF.Max(1e-4f, dSq));
                cx += MathF.Cos(ang) * push; cz += MathF.Sin(ang) * push;
            }
        }

        public static void ApplyRigShadowPolicy(Node node, bool castPrimaryShadow)
        {
            if (node == null) return;
            if (node is MeshInstance3D mi)
            {
                var n = mi.Name.ToString();
                var skip = !castPrimaryShadow || n.StartsWith("G_", StringComparison.OrdinalIgnoreCase) || IsMinorShadowSkipPart(n);
                mi.CastShadow = skip ? GeometryInstance3D.ShadowCastingSetting.Off : GeometryInstance3D.ShadowCastingSetting.On;
            }
            for (var i = 0; i < node.GetChildCount(); i++) ApplyRigShadowPolicy(node.GetChild(i), castPrimaryShadow);
        }

        private static bool IsMinorShadowSkipPart(string n) =>
            n.Contains("Hand", StringComparison.OrdinalIgnoreCase) || n.Contains("Foot", StringComparison.OrdinalIgnoreCase) || n.Contains("Feet", StringComparison.OrdinalIgnoreCase)
            || n.Contains("Eye", StringComparison.OrdinalIgnoreCase) || n.Contains("Teeth", StringComparison.OrdinalIgnoreCase) || n.Contains("Tongue", StringComparison.OrdinalIgnoreCase)
            || n.Contains("Lash", StringComparison.OrdinalIgnoreCase) || n.Contains("Brow", StringComparison.OrdinalIgnoreCase) || n.Contains("Hair", StringComparison.OrdinalIgnoreCase) || n.Contains("Beard", StringComparison.OrdinalIgnoreCase);

        private void ApplyTier0RoleOutfit(SkinnedSlot slot, int role, int key)
        {
            if (slot.Skeleton == null) return;
            var variant = role == RoleZombie ? (Math.Abs(key) & 3) : (Math.Abs(key) % HairTints.Length);
            if (slot.CurrentRole == role && slot.OutfitVariant == variant) return;
            StripGarmentChildren(slot.Skeleton); GodotCharacterHairBuilder.StripHairAttachment(slot.Skeleton);
            slot.BackpackMesh = null; slot.SecondaryGarments.Clear();
            if (role == RoleZombie)
            {
                var table = slot.IsFemale ? Tier0FemaleZombieOutfits : Tier0MaleZombieOutfits;
                _garments.AttachOutfit(slot.Skeleton, slot.IsFemale, table[variant], slot.SecondaryGarments);
                TintChestGarments(slot.SecondaryGarments, Tier0ZombieShirtTints[variant]);
                var zHair = HairTints[variant % HairTints.Length].Darkened(0.22f);
                GodotCharacterHairBuilder.AttachHairToSkeleton(slot.Skeleton, slot.IsFemale, zHair, out var zHairMat);
                StyleNaturalHairMaterial(zHairMat, zHair); ApplyZombieBodyMaterial(slot.Root, _zombieBodyMat);
            }
            else
            {
                _garments.AttachOutfit(slot.Skeleton, slot.IsFemale, Tier0Garments, slot.SecondaryGarments);
                GodotCharacterHairBuilder.EnsureUndershirtAttached(slot.Skeleton, _garments, slot.IsFemale, slot.SecondaryGarments);
                TintChestGarments(slot.SecondaryGarments, JacketTints[variant % JacketTints.Length]);
                var hairTint = HairTints[variant % HairTints.Length];
                GodotCharacterHairBuilder.AttachHairToSkeleton(slot.Skeleton, slot.IsFemale, hairTint, out var hairMat);
                StyleNaturalHairMaterial(hairMat, hairTint);
                TintBodySkinMeshes(slot.Root, NaturalSkinTints[(Math.Abs(key * 7) + (slot.IsFemale ? 1 : 0)) % NaturalSkinTints.Length], slot.IsFemale);
                for (var i = 0; i < slot.SecondaryGarments.Count; i++)
                    if (slot.SecondaryGarments[i].Name.ToString().Contains("Backpack", StringComparison.OrdinalIgnoreCase))
                    { slot.BackpackMesh = slot.SecondaryGarments[i]; slot.BackpackMesh.Visible = role == RoleSquad; }
            }
            ApplyRigShadowPolicy(slot.Root, castPrimaryShadow: true); slot.SecondaryShadowsOn = false; slot.OutfitVariant = variant;
        }

        // ---- R2-2 / W5-A3 Locomotion: 1:1 ground-velocity-matched SpeedScale + Linear looping + smooth crossfades ----
        private const float RefZombieWalkStrideMps = 1.45f, RefZombieRunStrideMps = 2.80f;
        private const float MinZombieSpeedScale = 0.15f, MaxZombieSpeedScale = 1.50f, ZombieCrossfadeSec = 0.24f;
        private float _prevPlayerX, _prevPlayerZ, _playerSmoothSpeed, _playerMoveHoldSec;
        private bool _hasPrevPlayerPos;

        private void UpdatePlayerLocomotion(GameSimPlayerDto p, float dt, bool playerCrouched, bool oneShotActionActive, out bool useProceduralCrouch)
        {
            useProceduralCrouch = false;
            var rootPos = _playerRoot.GlobalPosition;
            var cdt = Math.Clamp(dt, 0.001f, 0.1f);
            var dispSpeed = 0f;
            if (_hasPrevPlayerPos)
            {
                var dRoot = MathF.Sqrt((rootPos.X - _prevPlayerX) * (rootPos.X - _prevPlayerX) + (rootPos.Z - _prevPlayerZ) * (rootPos.Z - _prevPlayerZ));
                if (dRoot > 6.0f) { _playerSmoothSpeed = 0f; _playerMoveHoldSec = 0f; }
                else dispSpeed = dRoot / cdt;
            }
            _prevPlayerX = rootPos.X; _prevPlayerZ = rootPos.Z; _hasPrevPlayerPos = true;

            var rawSpeed = p.Moving && p.Speed > 0.05f ? MathF.Max(p.Speed, dispSpeed) : dispSpeed;
            if (rawSpeed > 0.25f) { _playerMoveHoldSec = 0.08f; _playerSmoothSpeed = Mathf.Lerp(_playerSmoothSpeed, rawSpeed, 1f - MathF.Exp(-16f * cdt)); }
            else if (!p.Moving && _playerAnim != null && _playerAnim.CurrentAnimation == "Idle") { _playerMoveHoldSec = 0f; _playerSmoothSpeed = 0f; }
            else if (_playerMoveHoldSec > 0f) _playerMoveHoldSec -= cdt;
            else _playerSmoothSpeed = Mathf.Lerp(_playerSmoothSpeed, 0f, 1f - MathF.Exp(-20f * cdt));

            if (_playerAnim == null || oneShotActionActive) return;
            var spd = _playerSmoothSpeed;
            if (playerCrouched)
            {
                var moving = spd >= 0.35f;
                var crouchClip = GodotStealthAndAdaptiveAudioSystem.FindCrouchAnimClip(_playerAnim, moving);
                if (!string.IsNullOrEmpty(crouchClip)) { PlayLocomotionClip(_playerAnim, crouchClip, ref _playerActiveClip, ref _playerLastDesiredClip, 0.14f, moving ? Math.Clamp(spd / 1.55f, 0.72f, 1.35f) : 1.0f); return; }
                useProceduralCrouch = true;
            }
            var desired = spd < 0.35f ? "Idle" : (spd < 3.2f ? "Walk" : (spd < 5.8f ? "Jog" : "Sprint"));
            PlayLocomotionClip(_playerAnim, desired, ref _playerActiveClip, ref _playerLastDesiredClip, 0.16f, ComputeLocomotionSpeedScale(desired, spd));
        }

        // R3-3 (#09): Aligns every moving Tier-0 civilian/squad/zombie dead-forward along world movement (dx, dz) using +Atan2(dx, dz).
        private static float ResolveTier0FacingYaw(SkinnedSlot slot, in Tier0Candidate cand, float cx, float cz, bool switched, float dt)
        {
            if (switched || !slot.HasPrevPos) { slot.VisualYaw = cand.Yaw; return slot.VisualYaw; }
            var cdt = Math.Clamp(dt, 0.001f, 0.1f);
            var dx = cx - slot.PrevX; var dz = cz - slot.PrevZ;
            var dSq = dx * dx + dz * dz;
            var targetYaw = dSq > 0.02f * 0.02f && dSq <= 4.0f * 4.0f ? MathF.Atan2(dx, dz) : cand.Yaw;
            var rate = dSq > 0.02f * 0.02f ? 14f : 8f;
            slot.VisualYaw = Mathf.LerpAngle(slot.VisualYaw, targetYaw, 1f - MathF.Exp(-rate * cdt));
            return slot.VisualYaw;
        }

        private void UpdateTier0SlotAnimation(SkinnedSlot slot, in Tier0Candidate cand, float cx, float cz, bool switched, float dt)
        {
            if (cand.Role == RoleZombie) SyncStage3TrackPosition(cand.Key & 0x00FFFFFF, cx, cz);
            var cdt = Math.Clamp(dt, 0.001f, 0.1f);
            UpdateSlotSmoothSpeed(slot, in cand, cx, cz, switched, cdt);
            slot.PrevX = cx; slot.PrevZ = cz; slot.HasPrevPos = true;
            if (slot.Anim == null) return;

            var prevClip = slot.ActiveClip;
            var desired = SelectAnimationClip(cand.Role, slot.SmoothSpeed, cand.FastFlag, cand.CombatState, cand.Key);
            var speedScale = ComputeLocomotionSpeedScale(desired, slot.SmoothSpeed, cand.Role);
            var blendSec = cand.Role == RoleZombie ? ZombieCrossfadeSec : 0.16f;
            PlayLocomotionClip(slot.Anim, desired, ref slot.ActiveClip, ref slot.LastDesiredClip, blendSec, speedScale);

            var seedPhase = switched || (cand.Role == RoleZombie && IsZombieLocomotionClip(slot.ActiveClip) && (string.IsNullOrEmpty(prevClip) || prevClip == "ZombieIdle"));
            if (!seedPhase || string.IsNullOrEmpty(slot.ActiveClip) || !slot.Anim.HasAnimation(slot.ActiveClip)) return;
            var clipLen = slot.Anim.GetAnimation(slot.ActiveClip)?.Length ?? 0f;
            if (clipLen > 0.15f) slot.Anim.Seek(Math.Clamp((((Math.Abs(cand.Key * 73 + 19) % 97) + 1) / 99f) * clipLen, 0.02f, clipLen - 0.04f), true);
        }

        private static void UpdateSlotSmoothSpeed(SkinnedSlot slot, in Tier0Candidate cand, float cx, float cz, bool switched, float cdt)
        {
            if (switched || !slot.HasPrevPos) { slot.SmoothSpeed = cand.Speed; slot.MoveHoldSec = cand.Speed > 0.16f ? 0.18f : 0f; return; }
            var d = MathF.Sqrt((cx - slot.PrevX) * (cx - slot.PrevX) + (cz - slot.PrevZ) * (cz - slot.PrevZ));
            var dispSpeed = d <= 4.0f ? d / cdt : 0f;
            if (cand.Role == RoleZombie)
            {
                if (dispSpeed > 0.02f) { var m = cand.Speed > 0.05f ? MathF.Min(dispSpeed, cand.Speed * 1.45f) : dispSpeed; slot.MoveHoldSec = 0.14f; slot.SmoothSpeed = Mathf.Lerp(slot.SmoothSpeed, m, 1f - MathF.Exp(-10f * cdt)); }
                else if (slot.MoveHoldSec > 0f) slot.MoveHoldSec -= cdt;
                else slot.SmoothSpeed = Mathf.Lerp(slot.SmoothSpeed, 0f, 1f - MathF.Exp(-12f * cdt));
                return;
            }
            var raw = MathF.Max(cand.Speed, dispSpeed);
            if (raw > 0.15f) { slot.MoveHoldSec = 0.22f; slot.SmoothSpeed = Mathf.Lerp(slot.SmoothSpeed, raw, 1f - MathF.Exp(-12f * cdt)); }
            else if (slot.MoveHoldSec > 0f) slot.MoveHoldSec -= cdt;
            else slot.SmoothSpeed = Mathf.Lerp(slot.SmoothSpeed, 0f, 1f - MathF.Exp(-14f * cdt));
        }

        private static byte ClassifyZombieCombatState(string state, float zx, float zz, float px, float pz)
        {
            if (string.IsNullOrEmpty(state)) return 0;
            if (state.Contains("dead", StringComparison.OrdinalIgnoreCase) || state.Contains("dying", StringComparison.OrdinalIgnoreCase)) return 3;
            if (state.Contains("hit", StringComparison.OrdinalIgnoreCase) || state.Contains("stagger", StringComparison.OrdinalIgnoreCase) || state.Contains("stun", StringComparison.OrdinalIgnoreCase)) return 2;
            if (state.Contains("attack", StringComparison.OrdinalIgnoreCase) || state.Contains("lunge", StringComparison.OrdinalIgnoreCase) || state.Contains("bite", StringComparison.OrdinalIgnoreCase)) return 1;
            return state.Contains("chas", StringComparison.OrdinalIgnoreCase) && DistSq(zx, zz, px, pz) <= 2.15f * 2.15f ? (byte)1 : (byte)0;
        }

        private static string SelectAnimationClip(int role, float speed, bool fastFlag, byte combatState, int key)
        {
            if (role == RoleZombie)
            {
                if (combatState == 3) return (key & 1) == 0 ? "zcombat/ZF_Death_1" : "zcombat/ZF_Death_2";
                if (combatState == 2) return "zcombat/ZF_Hit_Head";
                if (combatState == 1) return (key & 1) == 0 ? "zcombat/ZF_Attack_Lunge_1" : "zcombat/ZF_Attack_Combo_1";
                if (speed < 0.22f) return "ZombieIdle";
                return (fastFlag && speed >= 1.95f) || speed >= 2.35f ? "ZombieRun" : "ZombieWalk";
            }
            if (speed < 0.25f) return "Idle";
            if (role == RolePed) return fastFlag || speed > 4.6f ? "Sprint" : (speed > 2.6f ? "Jog" : "Walk");
            return fastFlag || speed > 5.4f ? "Sprint" : (speed > 2.8f ? "Jog" : "Walk");
        }

        private static float ComputeLocomotionSpeedScale(string clip, float speed, int role = 0)
        {
            if (role == RoleZombie || clip == "ZombieWalk" || clip == "ZombieRun" || clip == "Shamble")
                return clip == "ZombieRun" || clip == "Run" || clip == "Jog" || clip == "Sprint"
                    ? Mathf.Clamp(speed / RefZombieRunStrideMps, MinZombieSpeedScale, MaxZombieSpeedScale)
                    : (clip == "ZombieWalk" || clip == "Shamble" || clip == "Walk"
                        ? Mathf.Clamp(speed / RefZombieWalkStrideMps, MinZombieSpeedScale, MaxZombieSpeedScale) : 1.0f);
            return clip switch
            {
                "Walk" => Math.Clamp(speed / 1.75f, 0.55f, 1.48f),
                "Jog" or "Run" => Math.Clamp(speed / 3.80f, 0.65f, 1.40f),
                "Sprint" => Math.Clamp(speed / 6.40f, 0.75f, 1.38f),
                _ => 1.0f
            };
        }

        private static bool IsZombieLocomotionClip(string n) => n == "ZombieWalk" || n == "ZombieRun" || n == "Walk" || n == "Shamble" || n == "Run";

        private static bool IsLoopingLocomotionClip(string n)
        {
            if (string.IsNullOrEmpty(n)) return false;
            if (n.Contains("Attack", StringComparison.OrdinalIgnoreCase) || n.Contains("Hit", StringComparison.OrdinalIgnoreCase) || n.Contains("Dead", StringComparison.OrdinalIgnoreCase)
                || n.Contains("Death", StringComparison.OrdinalIgnoreCase) || n.Contains("Shoot", StringComparison.OrdinalIgnoreCase) || n.Contains("Reload", StringComparison.OrdinalIgnoreCase)
                || n.Contains("Swing", StringComparison.OrdinalIgnoreCase) || n.Contains("Slash", StringComparison.OrdinalIgnoreCase) || n.Contains("Dodge", StringComparison.OrdinalIgnoreCase)
                || n.Contains("Bite", StringComparison.OrdinalIgnoreCase) || n.Contains("Damage", StringComparison.OrdinalIgnoreCase) || n.Contains("Grab", StringComparison.OrdinalIgnoreCase)) return false;
            return n.Contains("Idle", StringComparison.OrdinalIgnoreCase) || n.Contains("Walk", StringComparison.OrdinalIgnoreCase) || n.Contains("Shamble", StringComparison.OrdinalIgnoreCase)
                || n.Contains("Jog", StringComparison.OrdinalIgnoreCase) || n.Contains("Run", StringComparison.OrdinalIgnoreCase) || n.Contains("Sprint", StringComparison.OrdinalIgnoreCase)
                || n.Contains("Crouch", StringComparison.OrdinalIgnoreCase) || n.Contains("Aim", StringComparison.OrdinalIgnoreCase) || n.Contains("Hold", StringComparison.OrdinalIgnoreCase)
                || n.Contains("Loop", StringComparison.OrdinalIgnoreCase) || n.Contains("Zombie", StringComparison.OrdinalIgnoreCase);
        }

        private static void ConfigureLocomotionLoops(AnimationPlayer anim) { if (anim == null) return; var list = anim.GetAnimationList(); for (var i = 0; i < list.Length; i++) if (IsLoopingLocomotionClip(list[i]) && anim.GetAnimation(list[i]) is { } a) a.LoopMode = Animation.LoopModeEnum.Linear; }
        private static void PlayClipIfExists(AnimationPlayer anim, string clip, ref string activeClip, float blendSec) { var last = ""; PlayLocomotionClip(anim, clip, ref activeClip, ref last, blendSec, 1.0f); }

        private static void PlayLocomotionClip(AnimationPlayer anim, string desired, ref string activeClip, ref string lastDesired, float blendSec, float speedScale)
        {
            if (anim == null || string.IsNullOrEmpty(desired)) return;
            anim.SpeedScale = speedScale;
            if (desired == lastDesired && !string.IsNullOrEmpty(activeClip) && anim.CurrentAnimation == activeClip && anim.IsPlaying()) return;
            var resolved = ResolveAvailableClip(anim, desired); if (string.IsNullOrEmpty(resolved)) return;
            lastDesired = desired;
            if (anim.CurrentAnimation == resolved && anim.IsPlaying()) { activeClip = resolved; return; }
            if (anim.GetAnimation(resolved) is { } clipRes && IsLoopingLocomotionClip(resolved) && clipRes.LoopMode != Animation.LoopModeEnum.Linear) clipRes.LoopMode = Animation.LoopModeEnum.Linear;
            anim.Play(resolved, blendSec); activeClip = resolved;
        }

        private static string ResolveAvailableClip(AnimationPlayer anim, string desired)
        {
            if (anim.HasAnimation(desired)) return desired;
            if (desired == "Sprint") return FirstExistingClip(anim, "Run", "Jog", "Walk", "Idle");
            if (desired == "Jog" || desired == "Run") return FirstExistingClip(anim, "Run", "Jog", "Sprint", "Walk", "Idle");
            if (desired == "ZombieRun") return FirstExistingClip(anim, "ZombieWalk", "Jog", "Walk", "Idle");
            if (desired == "ZombieWalk") return FirstExistingClip(anim, "Walk", "ZombieIdle", "Idle");
            return FirstExistingClip(anim, "Walk", "Idle");
        }

        private static string FirstExistingClip(AnimationPlayer anim, string a, string b) => anim.HasAnimation(a) ? a : (anim.HasAnimation(b) ? b : "");
        private static string FirstExistingClip(AnimationPlayer anim, string a, string b, string c) => anim.HasAnimation(a) ? a : FirstExistingClip(anim, b, c);
        private static string FirstExistingClip(AnimationPlayer anim, string a, string b, string c, string d) => anim.HasAnimation(a) ? a : FirstExistingClip(anim, b, c, d);
        private static string FirstExistingClip(AnimationPlayer anim, string a, string b, string c, string d, string e) => anim.HasAnimation(a) ? a : FirstExistingClip(anim, b, c, d, e);
    }
}
