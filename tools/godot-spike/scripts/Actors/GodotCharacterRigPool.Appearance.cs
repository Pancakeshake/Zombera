// GodotCharacterRigPool.Appearance.cs — Live CharacterAppearanceProfile application onto the
// playable hero UMA rig (gender rig swap, GodotGarmentLibrary outfit slots, and clothing/skin/hair tints).

using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotCharacterRigPool
    {
        private static readonly Color[] HairTints =
            { new(0.12f, 0.10f, 0.09f), new(0.32f, 0.20f, 0.12f), new(0.68f, 0.56f, 0.34f), new(0.52f, 0.22f, 0.14f), new(0.56f, 0.58f, 0.62f) };

        private CharacterAppearanceProfile _activeProfile = new();
        private AnimationLibrary _femaleCombatLibrary;
        private StandardMaterial3D _playerHairMat;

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
            if (_playerHairMat != null) _playerHairMat.AlbedoColor = hairTint;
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
                TintFirstSurface(mi, skinTint, 0.25f);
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

        // Lightweight 2-3 part everyday civilian zombie outfits for close-up Tier-0 rigs (zero backpacks/SWAT).
        private static readonly string[][] Tier0MaleZombieOutfits =
        {
            new[] { "G_Chest_Plaid_Jacket", "G_Legs_Police_Pants", "G_Feet_Black_Canvas_Shoes" },
            new[] { "G_Chest_Denim_Jacket", "G_Legs_Suit_Pants", "G_Feet_Black_Canvas_Shoes" },
            new[] { "G_Chest_Long_shirt", "G_Legs_Camo_Pants", "G_Feet_Black_Dress_Shoes" },
            new[] { "G_Chest_White_Shirt", "G_Legs_Gym_Shorts", "G_Feet_Black_Canvas_Shoes" }
        };

        private static readonly string[][] Tier0FemaleZombieOutfits =
        {
            new[] { "G_Chest_Button_Up_Shirt", "G_Legs_Denim_Shorts", "G_Feet_Black_Canvas_Shoes" },
            new[] { "G_Chest_Brown_Leather_Jacket", "G_Legs_Leather_Pants", "G_Feet_Black_Dress_Shoes" },
            new[] { "G_Chest_Plaid_Jacket", "G_Legs_Suit_Pants", "G_Feet_Black_Canvas_Shoes" },
            new[] { "G_Chest_Singlet_Shirt", "G_Legs_Camo_Pants", "G_Feet_Black_Canvas_Shoes" }
        };

        private static readonly Color[] Tier0ZombieShirtTints =
        {
            new(0.42f, 0.24f, 0.22f), new(0.26f, 0.34f, 0.44f),
            new(0.30f, 0.36f, 0.26f), new(0.46f, 0.40f, 0.28f)
        };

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
                if (slot.IsFemale || variant != 2)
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
