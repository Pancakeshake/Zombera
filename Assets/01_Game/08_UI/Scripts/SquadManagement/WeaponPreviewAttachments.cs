#region

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Inventory;

#endregion

namespace Zombera.UI.SquadManagement
{
    /// <summary>
    ///     Mirrors a unit's equipped WEAPONS onto a shared preview rig, so the character preview shows what the
    ///     character is actually holding and carrying.
    /// </summary>
    /// <remarks>
    ///     WHY THE APPEARANCE PROFILE IS NOT ENOUGH. <c>AppearanceProfileService</c> carries DNA, colours and the
    ///     wardrobe recipes on the source avatar - and equipment only reaches a UMA avatar through
    ///     <c>EquipmentSystem.SyncEquipmentAppearanceFromEquipment</c>, which clears and re-applies the slots it
    ///     owns. The studio mannequin has no <c>EquipmentSystem</c>, so clothing and weapons never arrive with the
    ///     profile: equipping a rifle changed nothing on the preview.
    ///     <para>
    ///         This component is the missing half. It is deliberately NOT an <c>EquipmentSystem</c>: the mannequin
    ///         must never own equipment state, only draw it, or a preview could write to the character it is
    ///         previewing. Everything it creates is destroyed on <see cref="Clear" />, so the rig is returned to a
    ///         bare state between subjects and one character's weapon can never leak onto the next.
    ///     </para>
    ///     <para>
    ///         SOCKETS ARE RESOLVED ONCE AND CACHED. UMA rebuilds the character mesh but not the bone hierarchy,
    ///         so the hand and spine transforms stay valid across an appearance change - and re-walking a humanoid
    ///         rig per refresh would be wasted work on a path that runs on every equipment change.
    ///     </para>
    /// </remarks>
    [AddComponentMenu("Zombera/UI/Weapon Preview Attachments")]
    [DisallowMultipleComponent]
    public sealed class WeaponPreviewAttachments : MonoBehaviour
    {
        private readonly Dictionary<EquipmentSlot, GameObject> _attachments = new();

        /// <summary>
        ///     Extra pieces belonging to an attached item - a katana's saya, for instance.
        /// </summary>
        /// <remarks>
        ///     Tracked separately because they are keyed by their own body socket rather than by equipment slot:
        ///     a sword's scabbard attaches to a HIP while the sword itself is equipped in a HAND, so storing the
        ///     piece under the item's equipment slot would collide with the primary visual.
        /// </remarks>
        private readonly List<GameObject> _pieceAttachments = new();

        private readonly Dictionary<EquipmentSlot, Transform> _socketCache = new();

        private Animator _cachedAnimator;

        /// <summary>
        ///     Which equipment slots hold something this preview can draw, and where each one goes on the rig.
        /// </summary>
        /// <remarks>
        ///     THE SAME MAPPING <c>WeaponSystem</c> USES, restated here because that system is a combat component
        ///     that cannot be attached to a preview rig. Slot 0 (LeftHand/PrimaryWeapon) is the off hand, and
        ///     Belt/Back/Chest are the holsters.
        /// </remarks>
        private static readonly (EquipmentSlot Slot, HumanBodyBones Bone)[] AttachPoints =
        {
            (EquipmentSlot.RightHand, HumanBodyBones.RightHand),
            (EquipmentSlot.LeftHand, HumanBodyBones.LeftHand),
            (EquipmentSlot.Back, HumanBodyBones.UpperChest),
            (EquipmentSlot.Belt, HumanBodyBones.RightUpperLeg),
            (EquipmentSlot.Chest, HumanBodyBones.Chest),
            (EquipmentSlot.LeftHip, HumanBodyBones.LeftUpperLeg)
        };

        /// <summary>
        ///     Draws <paramref name="sourceUnit" />'s equipped weapons on this rig, replacing whatever the previous
        ///     subject had. Safe to call every refresh; it rebuilds rather than accumulates.
        /// </summary>
        public void ShowFor(Unit sourceUnit)
        {
            Clear();

            var equipment = ResolveEquipmentSystem(sourceUnit);
            if (equipment == null) return;

            for (var i = 0; i < AttachPoints.Length; i++)
            {
                var (slot, bone) = AttachPoints[i];
                var item = equipment.GetEquippedItem(slot);
                if (!IsWeaponLike(item)) continue;

                // A SHEATHED WEAPON IS PREVIEWED ON ITS HOLSTER, NOT IN THE HAND.
                //
                // This path mirrors equipment, so it has no idea whether a weapon is stowed - and the katana,
                // which lives on the hip, was being attached to the right-hand bone with a zero offset because
                // it has no Hand_R offset authored at all. On the player's own copy that never showed, because
                // the weapon's sheath controller stows the blade into the scabbard; here it drew at the bare
                // hand origin.
                var effectiveSlot = slot;
                var effectiveBone = bone;
                if (IsSheathedItem(item))
                {
                    effectiveSlot = ToEquipmentSlot(item.sheathedSlot);
                    effectiveBone = BoneForSlot(effectiveSlot, bone);
                }

                var socket = ResolveSocket(effectiveSlot, effectiveBone);
                if (socket == null) continue;

                var visual = Instantiate(item.equippedVisualPrefab, socket);
                visual.name = item.equippedVisualPrefab.name + "_PreviewView";

                var offset = ResolveOffset(item, effectiveSlot);
                visual.transform.localPosition = offset.position;
                visual.transform.localRotation = Quaternion.Euler(offset.rotation);
                visual.transform.localScale = offset.scale;

                // The studio camera culls by layer, and a runtime instance inherits the rig's layer, so this
                // normally only has to match the avatar. Set explicitly anyway: a prefab authored on a layer the
                // studio camera ignores would be invisible with no error anywhere.
                SetLayerRecursively(visual, gameObject.layer);

                _attachments[slot] = visual;

                // Pieces belonging to the same item - the saya of a katana. The blade alone is not the whole
                // weapon: without this the preview showed a bare blade on the hip and no scabbard at all.
                AttachPieces(item, visual);
            }
        }

        /// <summary>
        ///     Attaches an item's extra visual pieces, each to its own socket.
        /// </summary>
        /// <remarks>
        ///     This mirrors what <c>WeaponSystem</c> does for the live character. The preview had no equivalent,
        ///     so any item whose model is more than ONE piece lost everything but its first mesh - measured, the
        ///     katana's scabbard was simply absent from the studio mannequin while the blade appeared.
        /// </remarks>
        private void AttachPieces(ItemDefinition item, GameObject primaryVisual)
        {
            var pieces = item.additionalVisualPieces;
            if (pieces == null || pieces.Length == 0) return;

            for (var i = 0; i < pieces.Length; i++)
            {
                var piece = pieces[i];
                if (piece?.prefab == null) continue;

                var bone = BoneForWeaponSlot(piece.slot);
                var socket = ResolveSocket(ToEquipmentSlot(piece.slot), bone);
                if (socket == null) continue;

                // A piece declared on the SAME socket as the primary visual would be instantiated at the same
                // place and the two would z-fight. Skip it rather than draw a coin-flip.
                if (socket == primaryVisual.transform.parent) continue;

                var instance = Instantiate(piece.prefab, socket);
                instance.name = piece.prefab.name + "_PreviewView";
                instance.transform.localPosition = piece.localPosition;
                instance.transform.localRotation = Quaternion.Euler(piece.localEulerAngles);
                instance.transform.localScale = piece.localScale;

                SetLayerRecursively(instance, gameObject.layer);
                _pieceAttachments.Add(instance);
            }
        }

        /// <summary>True when this item declares a holster and is therefore carried rather than held.</summary>
        private static bool IsSheathedItem(ItemDefinition item)
        {
            return item != null && item.canBeSheathed;
        }

        /// <summary>
        ///     The bone a WEAPON slot attaches to. Mirrors the mapping <c>WeaponSystem</c> uses for the live
        ///     character, so a piece lands on the same bone in the preview as it does in play.
        /// </summary>
        private static HumanBodyBones BoneForWeaponSlot(WeaponSlot slot)
        {
            return slot switch
            {
                WeaponSlot.Hand_R => HumanBodyBones.RightHand,
                WeaponSlot.Hand_L => HumanBodyBones.LeftHand,
                WeaponSlot.Back => HumanBodyBones.Chest,
                WeaponSlot.Hip_R => HumanBodyBones.RightUpperLeg,
                WeaponSlot.Hip_L => HumanBodyBones.LeftUpperLeg,
                WeaponSlot.Chest => HumanBodyBones.Chest,
                _ => HumanBodyBones.RightHand
            };
        }

        /// <summary>
        ///     The bone a given equipment slot attaches to, falling back to the caller's bone when the slot has
        ///     no entry in <see cref="AttachPoints" />.
        /// </summary>
        private static HumanBodyBones BoneForSlot(EquipmentSlot slot, HumanBodyBones fallback)
        {
            for (var i = 0; i < AttachPoints.Length; i++)
                if (AttachPoints[i].Slot == slot) return AttachPoints[i].Bone;

            return fallback;
        }

        /// <summary>Destroys every mirrored weapon, returning the rig to a bare state.</summary>
        public void Clear()
        {
            foreach (var attachment in _attachments.Values)
                DestroyAttachment(attachment);

            _attachments.Clear();

            // Pieces go with their item, for the same reason: leaving a scabbard behind would put the previous
            // subject's sheath on the next character's hip.
            for (var i = 0; i < _pieceAttachments.Count; i++)
                DestroyAttachment(_pieceAttachments[i]);

            _pieceAttachments.Clear();
        }

        private void OnDisable()
        {
            Clear();
        }

        /// <summary>
        ///     Removes an attachment IMMEDIATELY, never at end of frame.
        /// </summary>
        /// <remarks>
        ///     THE DEFERRAL IS THE BUG, not a detail. <c>Destroy</c> is processed after the frame's updates, so the
        ///     outgoing visual would still be a live child of the hand when the studio renders - showing the
        ///     PREVIOUS weapon for one frame on every equipment change, which is the flicker this component exists
        ///     to prevent. Measured: repeated <c>ShowFor</c> calls inside one frame left every model ever attached
        ///     still parented to the rig, because <c>Clear</c> could not see them.
        ///     <para>
        ///         Safe here because these are runtime instances this component created: nothing else references
        ///         them, and no physics or enumeration is in progress at the point the preview is rebuilt.
        ///     </para>
        /// </remarks>
        private static void DestroyAttachment(GameObject attachment)
        {
            if (attachment == null) return;

            // DestroyImmediate in BOTH modes on purpose - see the remarks above: a deferred Destroy leaves the
            // outgoing weapon on the rig long enough for the next studio render to draw it.
            DestroyImmediate(attachment);
        }

        /// <summary>
        ///     A slot is drawn when it holds something that models a weapon. Clothing in the holster slots is
        ///     ignored rather than attached to a leg bone, which is what a naive "draw everything" would do.
        /// </summary>
        private static bool IsWeaponLike(ItemDefinition item)
        {
            if (item == null || item.equippedVisualPrefab == null) return false;

            return item.itemType == ItemType.Weapon || item.equippedWeaponData != null;
        }

        private static EquipmentSystem ResolveEquipmentSystem(Unit unit)
        {
            if (unit == null) return null;

            return unit.GetComponent<EquipmentSystem>()
                   ?? unit.GetComponentInChildren<EquipmentSystem>(true);
        }

        private static WeaponVisualOffset ResolveOffset(ItemDefinition item, EquipmentSlot slot)
        {
            if (item.slotOffsets != null)
            {
                for (var i = 0; i < item.slotOffsets.Length; i++)
                {
                    var candidate = item.slotOffsets[i];

                    // Offsets are authored against the COMBAT slot vocabulary (Hand_R, Hip_R, ...), so each
                    // entry has to be translated into an equipment slot before it can be compared.
                    if (ToEquipmentSlot(candidate.slot) != slot) continue;

                    return candidate;
                }
            }

            return new WeaponVisualOffset { slot = ToWeaponSlot(slot), position = Vector3.zero, rotation = Vector3.zero, scale = Vector3.one };
        }

        /// <summary>
        ///     The weapon slot an equipment slot corresponds to. Lives here because
        ///     <c>WeaponVisualOffset.slot</c> is authored in that vocabulary.
        /// </summary>
        /// <remarks>
        ///     EVERY MEMBER MUST BE MAPPED. The fallback arm below is what an unmapped slot lands on, and the
        ///     previous revision had no case for <c>Hip_L</c> - so a katana's <c>Hip_L</c> offset was looked up
        ///     as if it were a right-hand offset, matched nothing, and the preview drew the weapon with a ZERO
        ///     offset. That put the katana at the bare hand-bone origin with no placement at all, while the
        ///     player's own copy rendered correctly - the same weapon, correct in play and wrong in the preview.
        ///     When a new holster slot is added, add it in BOTH switch expressions.
        /// </remarks>
        private static WeaponSlot ToWeaponSlot(EquipmentSlot slot)
        {
            return slot switch
            {
                EquipmentSlot.RightHand => WeaponSlot.Hand_R,
                EquipmentSlot.LeftHand => WeaponSlot.Hand_L,
                EquipmentSlot.Back => WeaponSlot.Back,
                EquipmentSlot.Belt => WeaponSlot.Hip_R,
                EquipmentSlot.Chest => WeaponSlot.Chest,
                EquipmentSlot.LeftHip => WeaponSlot.Hip_L,
                _ => WeaponSlot.Hand_R
            };
        }

        /// <summary>The inverse of <see cref="ToWeaponSlot" />, for matching authored offsets.</summary>
        private static EquipmentSlot ToEquipmentSlot(WeaponSlot slot)
        {
            return slot switch
            {
                WeaponSlot.Hand_R => EquipmentSlot.RightHand,
                WeaponSlot.Hand_L => EquipmentSlot.LeftHand,
                WeaponSlot.Back => EquipmentSlot.Back,
                WeaponSlot.Hip_R => EquipmentSlot.Belt,
                WeaponSlot.Chest => EquipmentSlot.Chest,
                WeaponSlot.Hip_L => EquipmentSlot.LeftHip,
                _ => EquipmentSlot.RightHand
            };
        }

        private Transform ResolveSocket(EquipmentSlot slot, HumanBodyBones bone)
        {
            if (_socketCache.TryGetValue(slot, out var cached) && cached != null) return cached;

            if (_cachedAnimator == null) _cachedAnimator = GetComponentInChildren<Animator>();

            Transform resolved = null;
            if (_cachedAnimator != null && _cachedAnimator.isHuman)
                resolved = _cachedAnimator.GetBoneTransform(bone);

            // Humanoid mapping is optional per bone, and UpperChest in particular is absent on the UMA races -
            // measured on the player avatar. Without this the back holster would silently not draw.
            if (resolved == null && slot == EquipmentSlot.Back && _cachedAnimator != null && _cachedAnimator.isHuman)
                resolved = _cachedAnimator.GetBoneTransform(HumanBodyBones.Chest)
                           ?? _cachedAnimator.GetBoneTransform(HumanBodyBones.Spine);

            if (resolved == null) resolved = transform;

            _socketCache[slot] = resolved;
            return resolved;
        }

        private static void SetLayerRecursively(GameObject root, int layer)
        {
            if (root == null) return;

            root.layer = layer;
            for (var i = 0; i < root.transform.childCount; i++)
                SetLayerRecursively(root.transform.GetChild(i).gameObject, layer);
        }
    }
}
