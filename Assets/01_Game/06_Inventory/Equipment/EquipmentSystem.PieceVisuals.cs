#region

using System.Collections.Generic;
using UnityEngine;

#endregion

namespace Zombera.Inventory
{
    /// <summary>
    ///     Attaches the extra meshes an item owns — a katana's saya, for instance — each to its own body socket.
    /// </summary>
    /// <remarks>
    ///     WHY THIS IS NEEDED HERE AS WELL AS IN <c>WeaponSystem</c>. A weapon's model is not always one mesh. The
    ///     katana is a blade AND a scabbard, and the scabbard lives on a different bone from the blade, so it
    ///     cannot be a child of the weapon visual. <c>WeaponSystem</c> handles that for the live character, but
    ///     the CHARACTER PREVIEW does not use <c>WeaponSystem</c> at all — it mirrors equipment through this
    ///     class, which knew only about <c>equippedVisualPrefab</c>. Measured, the preview showed the bare blade
    ///     on the hip and no scabbard anywhere: the one mesh this class did attach, and the only mesh it could.
    /// </remarks>
    public sealed partial class EquipmentSystem
    {
        /// <summary>Piece instances per equipment slot, so they can be removed with the item that brought them.</summary>
        private readonly Dictionary<EquipmentSlot, List<GameObject>> _pieceVisualsBySlot = new();

        /// <summary>
        ///     Instantiates <paramref name="item" />'s extra pieces on their own sockets, replacing any the slot
        ///     already had.
        /// </summary>
        private void ApplyPieceAttachments(EquipmentSlot slot, ItemDefinition item)
        {
            RemovePieceAttachments(slot);

            var pieces = item?.additionalVisualPieces;
            if (pieces == null || pieces.Length == 0) return;

            List<GameObject> created = null;

            for (var i = 0; i < pieces.Length; i++)
            {
                var piece = pieces[i];
                if (piece?.prefab == null) continue;

                var socket = ResolvePieceSocket(piece.slot, piece.prefab);
                if (socket == null)
                {
                    LogEquipmentWarning(
                        $"Failed to resolve a socket for piece '{piece.pieceName}' of '{item.itemId}'.");
                    continue;
                }

                var instance = Instantiate(piece.prefab, socket);
                instance.name = piece.prefab.name + "_Equipped";
                instance.transform.localPosition = piece.localPosition;
                instance.transform.localRotation = Quaternion.Euler(piece.localEulerAngles);
                instance.transform.localScale = piece.localScale;

                created ??= new List<GameObject>(pieces.Length);
                created.Add(instance);
            }

            if (created != null) _pieceVisualsBySlot[slot] = created;
        }

        /// <summary>Destroys the extra pieces belonging to one slot.</summary>
        private void RemovePieceAttachments(EquipmentSlot slot)
        {
            if (!_pieceVisualsBySlot.TryGetValue(slot, out var existing)) return;

            for (var i = 0; i < existing.Count; i++)
            {
                var visual = existing[i];
                if (visual == null) continue;

                if (Application.isPlaying) Destroy(visual);
                else DestroyImmediate(visual);
            }

            existing.Clear();
            _pieceVisualsBySlot.Remove(slot);
        }

        /// <summary>
        ///     Resolves a WEAPON slot to a bone, mirroring the mapping <c>WeaponSystem</c> uses so a piece lands on
        ///     the same bone in the preview as it does in play.
        /// </summary>
        private Transform ResolvePieceSocket(WeaponSlot slot, GameObject prefab)
        {
            var animator = GetComponentInChildren<Animator>();
            Transform bone = null;

            if (animator != null && animator.isHuman && animator.avatar != null)
            {
                var target = slot switch
                {
                    WeaponSlot.Hand_R => HumanBodyBones.RightHand,
                    WeaponSlot.Hand_L => HumanBodyBones.LeftHand,
                    WeaponSlot.Back => HumanBodyBones.Chest,
                    WeaponSlot.Hip_R => HumanBodyBones.RightUpperLeg,
                    WeaponSlot.Hip_L => HumanBodyBones.LeftUpperLeg,
                    WeaponSlot.Chest => HumanBodyBones.Chest,
                    _ => HumanBodyBones.LastBone
                };

                if (target != HumanBodyBones.LastBone) bone = animator.GetBoneTransform(target);
            }

            // A skinned piece must go to the root, exactly as a skinned main visual does: binding to a rig
            // through a socket transform double-applies the socket's space and shears the mesh.
            if (prefab != null && prefab.GetComponentInChildren<SkinnedMeshRenderer>() != null)
                return transform;

            return bone ?? transform;
        }
    }
}
