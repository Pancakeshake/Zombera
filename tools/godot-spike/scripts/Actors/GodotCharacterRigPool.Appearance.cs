// GodotCharacterRigPool.Appearance.cs — Live CharacterAppearanceProfile application onto the
// playable hero UMA rig (gender rig swap, GodotGarmentLibrary outfit slots, and clothing/skin/hair tints).

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotCharacterRigPool
    {
        private static readonly Color[] HairTints =
            { new(0.12f, 0.10f, 0.09f), new(0.32f, 0.20f, 0.12f), new(0.68f, 0.56f, 0.34f), new(0.52f, 0.22f, 0.14f), new(0.56f, 0.58f, 0.62f) };

        private CharacterAppearanceProfile _activeProfile = new();
        private AnimationLibrary _femaleCombatLibrary;
        private ShaderMaterial _playerHairMat;

        public CharacterAppearanceProfile ActiveAppearanceProfile => _activeProfile;
        public bool PlayerIsFemale => _playerIsFemale;
        public int AttachedPlayerGarmentCount => _playerGarments.Count;

        private AnimationLibrary ResolveCombatLibraryForPlayer(AnimationPlayer anim, bool isFemale)
        {
            if (_combatLibrary == null || anim == null) return null;
            if (!isFemale) return _combatLibrary;
            if (_femaleCombatLibrary != null) return _femaleCombatLibrary;

            var dstPrefix = ResolveSkeletonTrackPrefix(anim);
            var lib = new AnimationLibrary();
            foreach (var name in _combatLibrary.GetAnimationList())
            {
                var src = _combatLibrary.GetAnimation(name);
                if (src?.Duplicate(true) is not Animation dup) continue;
                RetargetClipTracksToSkeleton(dup, dstPrefix, _playerSkeleton);
                lib.AddAnimation(name, dup);
            }
            _femaleCombatLibrary = lib;
            return lib;
        }

        private static string ResolveSkeletonTrackPrefix(AnimationPlayer anim)
        {
            foreach (var name in anim.GetAnimationList())
            {
                var clip = anim.GetAnimation(name);
                if (clip == null || clip.GetTrackCount() == 0) continue;
                var path = clip.TrackGetPath(0).ToString();
                var colon = path.IndexOf(':');
                if (colon > 0) return path.Substring(0, colon);
            }
            return "UMA_Female_Rig/Skeleton3D";
        }

        private static void RetargetClipTracksToSkeleton(Animation clip, string dstPrefix, Skeleton3D skel)
        {
            for (var t = clip.GetTrackCount() - 1; t >= 0; t--)
            {
                var raw = clip.TrackGetPath(t).ToString();
                var colon = raw.IndexOf(':');
                if (colon <= 0) continue;
                var sub = raw.Substring(colon + 1);
                if (skel != null && !sub.Contains('/') && skel.FindBone(sub) < 0)
                {
                    clip.RemoveTrack(t);
                    continue;
                }
                clip.TrackSetPath(t, dstPrefix + ":" + sub);
            }
        }

        public void ApplyAppearanceProfile(CharacterAppearanceProfile profile, GodotSurvivorDraft draft)
        {
            if (profile == null) return;
            _activeProfile = GodotCharacterCreatorBridge.Normalize(profile);
            draft ??= GodotCharacterCreatorBridge.ToDraft(_activeProfile);

            ApplySurvivorDraft(draft);
            ApplyExplicitProfileTints(_activeProfile);
        }

        private void ApplyPlayerOutfitPolish(GodotSurvivorDraft draft)
        {
            if (_playerSkeleton == null) return;
            var isFemale = draft?.IsFemale ?? _playerIsFemale;
            GodotCharacterHairBuilder.EnsureUndershirtAttached(_playerSkeleton, _garments, isFemale, _playerGarments);
            var hairIdx = draft != null ? Math.Abs(draft.HairTintIdx) % HairTints.Length : 0;
            var hairTint = HairTints[hairIdx];
            GodotCharacterHairBuilder.AttachHairToSkeleton(_playerSkeleton, isFemale, hairTint, out _playerHairMat);
        }

        private void ApplyExplicitProfileTints(CharacterAppearanceProfile profile)
        {
            if (_playerRoot == null || profile == null) return;

            var clothTint = GodotCharacterCreatorBridge.ParseHexOrDefault(profile.ClothingTintHex, new Color(0.24f, 0.30f, 0.25f));
            var skinTint = GodotCharacterCreatorBridge.ParseHexOrDefault(profile.SkinTintHex, new Color(0.88f, 0.71f, 0.58f));
            var hairTint = GodotCharacterCreatorBridge.ParseHexOrDefault(profile.HairTintHex, new Color(0.12f, 0.10f, 0.09f));

            TintChestGarments(_playerGarments, clothTint);
            if (_playerHairMat != null) { _playerHairMat.SetShaderParameter("hair_color", hairTint); _playerHairMat.SetShaderParameter("tip_color", hairTint.Lerp(Colors.White, 0.18f)); }
            TintNamedGarments(_playerGarments, "G_Hair", hairTint, 0.65f);
            TintBodySkinMeshes(_playerRoot, skinTint);
        }

        private static void TintNamedGarments(List<MeshInstance3D> attached, string prefix, Color tint, float weight)
        {
            for (var i = 0; i < attached.Count; i++)
            {
                var mi = attached[i];
                if (mi == null || !mi.Name.ToString().StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                TintFirstSurface(mi, tint, weight);
            }
        }

        private static void TintBodySkinMeshes(Node3D root, Color skinTint)
        {
            var meshes = new List<MeshInstance3D>(8);
            GodotGlbMeshExtractor.CollectAll(root, meshes);
            for (var i = 0; i < meshes.Count; i++)
            {
                var mi = meshes[i];
                var name = mi.Name.ToString();
                if (name.StartsWith("G_", StringComparison.OrdinalIgnoreCase)) continue;
                if (name.Equals("FallbackPlayer", StringComparison.OrdinalIgnoreCase)) continue;
                var skinMat = GodotCharacterHairBuilder.TryMakeSkinMaterial(skinTint); if (skinMat != null) mi.MaterialOverride = skinMat; else TintFirstSurface(mi, skinTint, 0.25f);
            }
        }

        private static void TintFirstSurface(MeshInstance3D mi, Color tint, float blendWeight)
        {
            if (mi.Mesh == null || mi.Mesh.GetSurfaceCount() == 0) return;
            var baseMat = mi.GetSurfaceOverrideMaterial(0) ?? mi.GetActiveMaterial(0);
            if (baseMat is StandardMaterial3D sm)
            {
                var clone = (StandardMaterial3D)sm.Duplicate();
                clone.AlbedoColor = Colors.White.Lerp(tint, blendWeight);
                mi.SetSurfaceOverrideMaterial(0, clone);
            }
        }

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

        private static readonly Color[] Tier0ZombieShirtTints =
        {
            new(0.42f, 0.24f, 0.22f), new(0.26f, 0.34f, 0.44f),
            new(0.32f, 0.26f, 0.20f), new(0.40f, 0.36f, 0.28f)
        };

        private readonly Vector2[] _tier0PlacedXZ = new Vector2[MaxTier0Slots];
        private int _tier0PlacedCount;

        private Vector2 ResolveTier0PriorityOriginXZ(GameSimFrame frame)
        {
            var cam = _root != null && _root.IsInsideTree() ? _root.GetViewport()?.GetCamera3D() : null;
            if (cam != null) { var p = cam.GlobalPosition; return new Vector2(p.X, p.Z); }
            return new Vector2(frame.FocusX, frame.FocusZ);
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

        private void CollectTier0ZombieCandidates(
            GameSimFrame frame, int extraStressZombies, float timeSec, float fx, float fz, float cx, float cz, int slotLimit, ref int count)
        {
            var simCount = frame.Zombies?.Count ?? 0;
            var totalTarget = simCount + Math.Max(0, extraStressZombies);
            if (frame.Zombies != null)
                for (var i = 0; i < simCount; i++)
                {
                    var z = frame.Zombies[i];
                    var wx = z.X; var wz = z.Z;
                    if (SuppressTier0ForShowcase && DistSq(wx, wz, fx, fz) < 6.4f * 6.4f) continue;
                    var dSq = MathF.Min(DistSq(wx, wz, fx, fz), DistSq(wx, wz, cx, cz));
                    if (dSq <= Tier0RadiusSq) TryInsertCandidate(ref count, slotLimit, PackKey(RoleZombie, z.Id), RoleZombie, dSq, IsFemaleSex(z.Sex), wx, z.Y, wz, z.Yaw, z.Speed, string.Equals(z.State, "chasing", StringComparison.OrdinalIgnoreCase));
                }

            // During combat showcase (24 ambient zombies, < 100 stress cap), promote the closest-to-camera extra zombies to full Tier-0 Modular Rigs!
            if (extraStressZombies <= 0 || totalTarget >= 100) return;
            for (var k = 0; k < extraStressZombies; k++)
            {
                GodotTier1CrowdPool.ComputeShowcaseExtraSlot(k, extraStressZombies, fx, fz, timeSec, _nearbyBuildings, out var id, out var wx, out var wz, out var yaw, out var spd);
                var dSq = MathF.Min(DistSq(wx, wz, fx, fz), DistSq(wx, wz, cx, cz));
                if (dSq <= Tier0RadiusSq) TryInsertCandidate(ref count, slotLimit, PackKey(RoleZombie, id), RoleZombie, dSq, (k & 1) == 1, wx, 0f, wz, yaw, spd, (k & 3) == 0);
            }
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
                var skip = !castPrimaryShadow
                    || n.StartsWith("G_", StringComparison.OrdinalIgnoreCase)
                    || IsMinorShadowSkipPart(n);
                mi.CastShadow = skip ? GeometryInstance3D.ShadowCastingSetting.Off : GeometryInstance3D.ShadowCastingSetting.On;
            }
            for (var i = 0; i < node.GetChildCount(); i++) ApplyRigShadowPolicy(node.GetChild(i), castPrimaryShadow);
        }

        private static bool IsMinorShadowSkipPart(string name) =>
            name.Contains("Hand", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Foot", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Feet", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Eye", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Teeth", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Tongue", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Lash", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Brow", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Hair", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Beard", StringComparison.OrdinalIgnoreCase);

        private void ApplyTier0RoleOutfit(SkinnedSlot slot, int role, int key)
        {
            if (slot.Skeleton == null) return;
            var variant = role == RoleZombie ? (Math.Abs(key) & 3) : -1;
            if (slot.CurrentRole == role && slot.OutfitVariant == variant) return;

            StripGarmentChildren(slot.Skeleton);
            GodotCharacterHairBuilder.StripHairAttachment(slot.Skeleton);
            slot.BackpackMesh = null;
            slot.SecondaryGarments.Clear();

            if (role == RoleZombie)
            {
                var table = slot.IsFemale ? Tier0FemaleZombieOutfits : Tier0MaleZombieOutfits;
                _garments.AttachOutfit(slot.Skeleton, slot.IsFemale, table[variant], slot.SecondaryGarments);
                TintChestGarments(slot.SecondaryGarments, Tier0ZombieShirtTints[variant]);
                GodotCharacterHairBuilder.AttachHairToSkeleton(slot.Skeleton, slot.IsFemale, HairTints[variant % HairTints.Length].Darkened(0.22f), out _);
            }
            else
            {
                _garments.AttachOutfit(slot.Skeleton, slot.IsFemale, Tier0Garments, slot.SecondaryGarments);
                for (var i = 0; i < slot.SecondaryGarments.Count; i++)
                    if (slot.SecondaryGarments[i].Name.ToString().Contains("Backpack", StringComparison.OrdinalIgnoreCase))
                    { slot.BackpackMesh = slot.SecondaryGarments[i]; slot.BackpackMesh.Visible = role == RoleSquad; }
            }
            ApplyRigShadowPolicy(slot.Root, castPrimaryShadow: true);
            slot.SecondaryShadowsOn = false;
            slot.OutfitVariant = variant;
        }

        // ---- R2-2 Locomotion: real visual velocity + guaranteed Linear looping + foot-speed scaling ----
        private float _prevPlayerX, _prevPlayerZ, _playerSmoothSpeed, _playerMoveHoldSec;
        private bool _hasPrevPlayerPos;

        private void UpdatePlayerLocomotion(GameSimPlayerDto p, float dt)
        {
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
            if (rawSpeed > 0.25f)
            {
                _playerMoveHoldSec = 0.08f;
                _playerSmoothSpeed = Mathf.Lerp(_playerSmoothSpeed, rawSpeed, 1f - MathF.Exp(-16f * cdt));
            }
            else if (!p.Moving && _playerAnim != null && _playerAnim.CurrentAnimation == "Idle")
            {
                _playerMoveHoldSec = 0f;
                _playerSmoothSpeed = 0f;
            }
            else if (_playerMoveHoldSec > 0f)
                _playerMoveHoldSec -= cdt;
            else
                _playerSmoothSpeed = Mathf.Lerp(_playerSmoothSpeed, 0f, 1f - MathF.Exp(-20f * cdt));

            if (_playerAnim == null) return;
            var spd = _playerSmoothSpeed;
            var desired = spd < 0.35f ? "Idle" : (spd < 3.2f ? "Walk" : (spd < 5.8f ? "Jog" : "Sprint"));
            var speedScale = ComputeLocomotionSpeedScale(desired, spd);
            PlayLocomotionClip(_playerAnim, desired, ref _playerActiveClip, ref _playerLastDesiredClip, 0.16f, speedScale);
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
            var cdt = Math.Clamp(dt, 0.001f, 0.1f);
            var dispSpeed = 0f;
            if (switched || !slot.HasPrevPos) { slot.SmoothSpeed = cand.Speed; slot.MoveHoldSec = cand.Speed > 0.2f ? 0.20f : 0f; }
            else
            {
                var d = MathF.Sqrt((cx - slot.PrevX) * (cx - slot.PrevX) + (cz - slot.PrevZ) * (cz - slot.PrevZ));
                dispSpeed = d <= 4.0f ? d / cdt : 0f;
                var raw = MathF.Max(cand.Speed, dispSpeed);
                if (raw > 0.15f) { slot.MoveHoldSec = 0.22f; slot.SmoothSpeed = Mathf.Lerp(slot.SmoothSpeed, raw, 1f - MathF.Exp(-12f * cdt)); }
                else if (slot.MoveHoldSec > 0f) slot.MoveHoldSec -= cdt;
                else slot.SmoothSpeed = Mathf.Lerp(slot.SmoothSpeed, 0f, 1f - MathF.Exp(-14f * cdt));
            }
            slot.PrevX = cx; slot.PrevZ = cz; slot.HasPrevPos = true;
            if (slot.Anim == null) return;

            var desired = SelectAnimationClip(cand.Role, slot.SmoothSpeed, cand.FastFlag);
            var speedScale = ComputeLocomotionSpeedScale(desired, slot.SmoothSpeed);
            PlayLocomotionClip(slot.Anim, desired, ref slot.ActiveClip, ref slot.LastDesiredClip, 0.16f, speedScale);
            if (!switched || string.IsNullOrEmpty(slot.ActiveClip) || !slot.Anim.HasAnimation(slot.ActiveClip)) return;
            var clipLen = slot.Anim.GetAnimation(slot.ActiveClip)?.Length ?? 0f;
            if (clipLen > 0.15f) slot.Anim.Seek(Math.Clamp(((Math.Abs(cand.Key * 37) % 100) * 0.01f) * clipLen, 0.02f, clipLen - 0.05f), true);
        }

        private static string SelectAnimationClip(int role, float speed, bool fastFlag)
        {
            if (role == RoleZombie) return fastFlag || speed > 2.2f ? "ZombieRun" : (speed > 0.20f ? "ZombieWalk" : "ZombieIdle");
            if (speed < 0.25f) return "Idle";
            if (role == RolePed) return fastFlag || speed > 4.6f ? "Sprint" : (speed > 2.6f ? "Jog" : "Walk");
            return fastFlag || speed > 5.4f ? "Sprint" : (speed > 2.8f ? "Jog" : "Walk");
        }

        private static float ComputeLocomotionSpeedScale(string clip, float speed) => clip switch
        {
            "Walk" or "ZombieWalk" => Math.Clamp(speed / 1.75f, 0.72f, 1.48f),
            "Jog" or "Run" or "ZombieRun" => Math.Clamp(speed / 4.2f, 0.84f, 1.38f),
            "Sprint" => Math.Clamp(speed / 6.8f, 0.88f, 1.35f),
            _ => 1.0f
        };

        private static bool IsLoopingLocomotionClip(string n)
        {
            if (string.IsNullOrEmpty(n)) return false;
            if (n.Contains("Bite", StringComparison.OrdinalIgnoreCase) || n.Contains("Scratch", StringComparison.OrdinalIgnoreCase)
                || n.Contains("Attack", StringComparison.OrdinalIgnoreCase) || n.Contains("Hit", StringComparison.OrdinalIgnoreCase)
                || n.Contains("Dead", StringComparison.OrdinalIgnoreCase)) return false;
            return n.Contains("Idle", StringComparison.OrdinalIgnoreCase) || n.Contains("Walk", StringComparison.OrdinalIgnoreCase)
                || n.Contains("Jog", StringComparison.OrdinalIgnoreCase) || n.Contains("Run", StringComparison.OrdinalIgnoreCase)
                || n.Contains("Sprint", StringComparison.OrdinalIgnoreCase) || n.Contains("Strafe", StringComparison.OrdinalIgnoreCase)
                || n.Contains("Zombie", StringComparison.OrdinalIgnoreCase);
        }

        private static void ConfigureLocomotionLoops(AnimationPlayer anim)
        {
            if (anim == null) return;
            var list = anim.GetAnimationList();
            for (var i = 0; i < list.Length; i++)
            {
                if (!IsLoopingLocomotionClip(list[i])) continue;
                var a = anim.GetAnimation(list[i]);
                if (a != null) a.LoopMode = Animation.LoopModeEnum.Linear;
            }
        }

        private static void PlayClipIfExists(AnimationPlayer anim, string clip, ref string activeClip, float blendSec)
        {
            var last = "";
            PlayLocomotionClip(anim, clip, ref activeClip, ref last, blendSec, 1.0f);
        }

        private static void PlayLocomotionClip(
            AnimationPlayer anim, string desired, ref string activeClip, ref string lastDesired, float blendSec, float speedScale)
        {
            if (anim == null || string.IsNullOrEmpty(desired)) return;
            anim.SpeedScale = speedScale;
            if (desired == lastDesired && !string.IsNullOrEmpty(activeClip) && anim.CurrentAnimation == activeClip && anim.IsPlaying()) return;
            var resolved = ResolveAvailableClip(anim, desired);
            if (string.IsNullOrEmpty(resolved)) return;
            lastDesired = desired;
            if (anim.CurrentAnimation == resolved && anim.IsPlaying()) { activeClip = resolved; return; }
            var clipRes = anim.GetAnimation(resolved);
            if (clipRes != null && IsLoopingLocomotionClip(resolved) && clipRes.LoopMode != Animation.LoopModeEnum.Linear)
                clipRes.LoopMode = Animation.LoopModeEnum.Linear;
            anim.Play(resolved, blendSec);
            activeClip = resolved;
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

        private static string FirstExistingClip(AnimationPlayer anim, string a, string b) =>
            anim.HasAnimation(a) ? a : (anim.HasAnimation(b) ? b : "");

        private static string FirstExistingClip(AnimationPlayer anim, string a, string b, string c) =>
            anim.HasAnimation(a) ? a : FirstExistingClip(anim, b, c);

        private static string FirstExistingClip(AnimationPlayer anim, string a, string b, string c, string d) =>
            anim.HasAnimation(a) ? a : FirstExistingClip(anim, b, c, d);

        private static string FirstExistingClip(AnimationPlayer anim, string a, string b, string c, string d, string e) =>
            anim.HasAnimation(a) ? a : FirstExistingClip(anim, b, c, d, e);
    }
}
