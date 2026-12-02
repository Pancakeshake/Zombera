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

            if (!SuppressTier0ForShowcase)
            {
                if (frame.Squad != null)
                    for (var i = 0; i < frame.Squad.Count; i++)
                    {
                        var s = frame.Squad[i]; var dSq = DistSq(s.X, s.Z, cx, cz);
                        if (dSq <= Tier0RadiusSq) TryInsertCandidate(ref count, PackKey(RoleSquad, s.Id), RoleSquad, dSq, IsFemaleSex(s.Sex), s.X, s.Y, s.Z, s.Yaw, s.Speed, s.Speed > 2.4f);
                    }
                if (frame.Pedestrians != null)
                    for (var i = 0; i < frame.Pedestrians.Count; i++)
                    {
                        var p = frame.Pedestrians[i]; var dSq = DistSq(p.X, p.Z, cx, cz);
                        if (dSq <= Tier0RadiusSq) TryInsertCandidate(ref count, PackKey(RolePed, p.Id), RolePed, dSq, IsFemaleSex(p.Sex), p.X, p.Y, p.Z, p.Yaw, p.Speed, p.Fleeing);
                    }
            }

            CollectTier0ZombieCandidates(frame, extraStressZombies, timeSec, fx, fz, cx, cz, ref count);
            return count;
        }

        private void CollectTier0ZombieCandidates(
            GameSimFrame frame, int extraStressZombies, float timeSec, float fx, float fz, float cx, float cz, ref int count)
        {
            var simCount = frame.Zombies?.Count ?? 0;
            var totalTarget = simCount + Math.Max(0, extraStressZombies);
            if (frame.Zombies != null)
                for (var i = 0; i < simCount; i++)
                {
                    var z = frame.Zombies[i];
                    var wx = z.X; var wz = z.Z;
                    if (SuppressTier0ForShowcase && DistSq(wx, wz, fx, fz) < 6.4f * 6.4f) continue;
                    var dSq = DistSq(wx, wz, cx, cz);
                    if (dSq <= Tier0RadiusSq) TryInsertCandidate(ref count, PackKey(RoleZombie, z.Id), RoleZombie, dSq, IsFemaleSex(z.Sex), wx, z.Y, wz, z.Yaw, z.Speed, string.Equals(z.State, "chasing", StringComparison.OrdinalIgnoreCase));
                }

            // During combat showcase (24 ambient zombies, < 100 stress cap), promote the closest-to-camera extra zombies to full Tier-0 Modular Rigs!
            if (extraStressZombies <= 0 || totalTarget >= 100) return;
            for (var k = 0; k < extraStressZombies; k++)
            {
                GodotTier1CrowdPool.ComputeShowcaseExtraSlot(k, extraStressZombies, fx, fz, timeSec, _nearbyBuildings, out var id, out var wx, out var wz, out var yaw, out var spd);
                var dSq = DistSq(wx, wz, cx, cz);
                if (dSq <= Tier0RadiusSq) TryInsertCandidate(ref count, PackKey(RoleZombie, id), RoleZombie, dSq, (k & 1) == 1, wx, 0f, wz, -yaw, spd, (k & 3) == 0);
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
            var attached = new List<MeshInstance3D>(4);

            if (role == RoleZombie)
            {
                var table = slot.IsFemale ? Tier0FemaleZombieOutfits : Tier0MaleZombieOutfits;
                _garments.AttachOutfit(slot.Skeleton, slot.IsFemale, table[variant], attached);
                TintChestGarments(attached, Tier0ZombieShirtTints[variant]);
                GodotCharacterHairBuilder.AttachHairToSkeleton(slot.Skeleton, slot.IsFemale, HairTints[variant % HairTints.Length].Darkened(0.22f), out _);
            }
            else
            {
                _garments.AttachOutfit(slot.Skeleton, slot.IsFemale, Tier0Garments, attached);
                for (var i = 0; i < attached.Count; i++)
                    if (attached[i].Name.ToString().Contains("Backpack", StringComparison.OrdinalIgnoreCase))
                    { slot.BackpackMesh = attached[i]; slot.BackpackMesh.Visible = role == RoleSquad; }
            }
            slot.OutfitVariant = variant;
        }
    }
}
