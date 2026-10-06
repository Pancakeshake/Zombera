#region

using System;
using System.Collections.Generic;
#if UNITY_EDITOR
using UnityEditor;
#endif
using UnityEngine;
using Zombera.Data;
using Zombera.Inventory;

#endregion

namespace Zombera.Combat
{
    public sealed partial class WeaponSystem
    {
        public void RebuildVisuals()
        {
            ClearVisuals();

            // Every weapon slot now renders from the ItemDefinition EquipmentSystem has equipped into the
            // matching EquipmentSlot. Nothing is read from the old "Visual Testing Slots" inspector fields,
            // which no gameplay code ever wrote to - which is why an equipped weapon had no visual at all.
            RefreshAllSlotVisuals();
        }

        /// <summary>
        ///     Attaches, replaces or clears the visual for one weapon slot from the item equipped in the
        ///     equipment slot that owns it.
        /// </summary>
        /// <remarks>
        ///     CALLED ON EVERY EQUIP, which is the whole point: <c>ApplyEquipmentMutation</c> fires per changed
        ///     slot, so equipping a rifle in the panel puts it in the hand on that same frame. The previous
        ///     revision rebuilt visuals only from <c>Awake</c>, before anything was equipped, and read from six
        ///     inspector fields nothing populated - so the player carried a fully working weapon they could not
        ///     see, and the muzzle fell back to the bare hand bone.
        /// </remarks>
        public void RefreshSlotVisual(EquipmentSlot equipmentSlot)
        {
            if (!TryMapToWeaponSlot(equipmentSlot, out var weaponSlot)) return;

            DestroyVisualInSlot(weaponSlot);

            var item = ResolveEquippedItem(equipmentSlot);

            // EXTRA PIECES ARE TORN DOWN WITH THEIR ITEM. A katana owns its saya, so unequipping the katana
            // must remove the scabbard too - otherwise the hip keeps a scabbard for a sword the unit no
            // longer has. Scoped to THIS slot so a rebuild of one slot cannot delete another slot's pieces.
            DestroyPieceVisuals(equipmentSlot);

            if (item?.equippedVisualPrefab == null) return;

            BuildPrimaryVisual(item, weaponSlot);

            // A scabbard does not move when the sword is drawn: it is part of the item, not a function of
            // its state. So these are rebuilt identically in both states.
            BuildPieceVisuals(item, equipmentSlot);
        }

        private void BuildPrimaryVisual(ItemDefinition item, WeaponSlot weaponSlot)
        {
            // A stowed weapon is presented on its holster socket instead of in the hand. Resolved BEFORE the
            // socket lookup, because the two states use entirely different sockets.
            var visualSlot = ResolveVisualSlot(item, weaponSlot);

            var socket = ResolveSocketForSlot(visualSlot);
            if (socket == null) return;

            _lastResolvedHolsterSocketName = socket.name;

            var visualInstance = Instantiate(item.equippedVisualPrefab, socket);
            visualInstance.name = item.equippedVisualPrefab.name + "_WeaponView";

            var offset = ResolveVisualOffset(item, weaponSlot, visualSlot);
            ApplyOffset(visualInstance.transform, offset.position, offset.rotation, offset.scale);

            _visualInstances[weaponSlot] = visualInstance;

            // The muzzle lives inside the thing that was just attached, so it is re-resolved with it. A
            // sheathed weapon has no muzzle: it cannot fire from inside its scabbard.
            if (weaponSlot == WeaponSlot.Hand_R && !_isSheathed)
                _muzzlePoint = PlaceMuzzleInVisual(visualInstance, item);
        }

        private void BuildPieceVisuals(ItemDefinition item, EquipmentSlot equipmentSlot)
        {
            var pieces = item.additionalVisualPieces;
            if (pieces == null) return;

            for (var i = 0; i < pieces.Length; i++)
            {
                var piece = pieces[i];
                if (piece?.prefab == null) continue;

                var socket = ResolveSocketForSlot(piece.slot);
                if (socket == null) continue;

                var instance = Instantiate(piece.prefab, socket);
                instance.name = piece.prefab.name + "_WeaponView";
                ApplyOffset(instance.transform, piece.localPosition, piece.localEulerAngles, piece.localScale);

                var key = NextPieceSlot();
                _visualInstances[key] = instance;

                // Recorded against the slot that OWNS it, so teardown can be scoped. Without this the only way
                // to find a slot's pieces again is to sweep the whole key range - which destroys pieces that a
                // rebuild created for other slots moments earlier.
                if (!_pieceKeysBySlot.TryGetValue(equipmentSlot, out var keys))
                {
                    keys = new List<WeaponSlot>(2);
                    _pieceKeysBySlot[equipmentSlot] = keys;
                }
                keys.Add(key);
            }
        }

        /// <summary>
        ///     Removes the extra pieces belonging to ONE equipment slot.
        /// </summary>
        /// <remarks>
        ///     SCOPED BY SLOT, NOT BY A KEY RANGE. An earlier revision swept every key from the base upward using
        ///     a high-water mark, which is wrong because the mark is global while the pieces are per-slot: on a
        ///     full rebuild the first slot's pieces were destroyed again by the second slot's teardown. Measured,
        ///     the saya survived the initial equip and then vanished permanently - the katana's scabbard was
        ///     deleted by the refresh of an unrelated slot in the same pass, and every later rebuild deleted the
        ///     replacement too.
        /// </remarks>
        private void DestroyPieceVisuals(EquipmentSlot equipmentSlot)
        {
            if (!_pieceKeysBySlot.TryGetValue(equipmentSlot, out var keys)) return;

            for (var i = 0; i < keys.Count; i++)
                DestroyVisualInSlot(keys[i]);

            keys.Clear();
        }

        /// <summary>
        ///     Allocates the next key for an extra piece.
        /// </summary>
        /// <remarks>
        ///     A MONOTONIC COUNTER, not a value derived from the equipment slot. The first attempt computed
        ///     <c>base + slot * max + index</c>, which collided immediately: <c>EquipmentSlot.RightHand</c> is
        ///     value 1 (it aliases <c>SecondaryWeapon</c>), so the first piece's key was 1008 — and a second
        ///     piece from another slot could land on the same number, which is how the saya ended up
        ///     instantiated twice. A counter cannot collide with itself.
        /// </remarks>
        private WeaponSlot NextPieceSlot()
        {
            return (WeaponSlot)_nextPieceSlot++;
        }

        private void DestroyVisualInSlot(WeaponSlot slot)
        {
            if (!_visualInstances.TryGetValue(slot, out var existing) || existing == null)
            {
                _visualInstances.Remove(slot);
                return;
            }

            DestroyVisualInstance(existing);
            _visualInstances.Remove(slot);

            // CLEARED BEFORE THE REBUILD, not just replaced by it. The muzzle marker lives inside the visual
            // that was just destroyed, so leaving it set would aim the next shot at the last weapon's last
            // frame - and leaving it set on the NOTHING-EQUIPPED path means an unarmed unit keeps firing from
            // a muzzle that no longer exists.
            if (slot == WeaponSlot.Hand_R) _muzzlePoint = null;
        }

        private static void ApplyOffset(Transform target, Vector3 position, Vector3 rotation, Vector3 scale)
        {
            target.localPosition = position;
            target.localRotation = Quaternion.Euler(rotation);
            target.localScale = scale;
        }

        /// <summary>
        ///     The offset to place a visual with: the item's stow offset when it is stowed, otherwise the
        ///     per-slot offset for the socket it is going on.
        /// </summary>
        /// <remarks>
        ///     THE LOOKUP IS BY VISUAL SLOT, NOT BY THE SLOT IT WAS EQUIPPED IN. Those differ whenever a weapon
        ///     is stowed: a katana is equipped into the right hand but carried on the left hip, so its placement
        ///     is filed under <c>Hip_L</c>. Looking up <c>Hand_R</c> found nothing, fell through to the default,
        ///     and attached the weapon with a ZERO offset - measured, the view sat at (0,0,0) with no rotation
        ///     every time it was equipped, which looks exactly like "the placement was never saved".
        /// </remarks>
        private static WeaponVisualOffset ResolveVisualOffset(ItemDefinition item, WeaponSlot slot, WeaponSlot visualSlot)
        {
            return ResolveSlotOffset(item, visualSlot);
        }

        private static WeaponVisualOffset ResolveSlotOffset(ItemDefinition item, WeaponSlot slot)
        {
            if (item.slotOffsets != null)
            {
                for (var i = 0; i < item.slotOffsets.Length; i++)
                    if (item.slotOffsets[i].slot == slot) return item.slotOffsets[i];
            }

            return WeaponVisualOffset.Default(slot);
        }

        private EquipmentSystem ResolveEquipmentSystem()
        {
            if (_equipmentSystem == null) _equipmentSystem = GetComponent<EquipmentSystem>();

            return _equipmentSystem;
        }

        private ItemDefinition ResolveEquippedItem(EquipmentSlot equipmentSlot)
        {
            var equipment = ResolveEquipmentSystem();
            return equipment != null ? equipment.GetEquippedItem(equipmentSlot) : null;
        }

        private static bool TryMapToWeaponSlot(EquipmentSlot equipmentSlot, out WeaponSlot weaponSlot)
        {
            switch (equipmentSlot)
            {
                case EquipmentSlot.RightHand: weaponSlot = WeaponSlot.Hand_R; return true;
                case EquipmentSlot.LeftHand: weaponSlot = WeaponSlot.Hand_L; return true;
                case EquipmentSlot.Back: weaponSlot = WeaponSlot.Back; return true;
                case EquipmentSlot.Belt: weaponSlot = WeaponSlot.Hip_R; return true;
                case EquipmentSlot.Chest: weaponSlot = WeaponSlot.Chest; return true;
                case EquipmentSlot.LeftHip: weaponSlot = WeaponSlot.Hip_L; return true;
                default: weaponSlot = default; return false;
            }
        }

        /// <summary>
        ///     World transform the next round leaves from, or null when there is nothing to shoot from yet.
        /// </summary>
        /// <remarks>
        ///     Resolved from the ATTACHED VISUAL on demand rather than cached at Awake. <c>EnsureMuzzlePoint</c>
        ///     used to run once at spawn, before any weapon existed, and fell back to the right-hand BONE - so
        ///     even with a rifle in hand every shot left the palm and no barrel could be aimed.
        /// </remarks>
        private bool TryResolveMuzzlePose(out Vector3 position, out Quaternion rotation)
        {
            position = Vector3.zero;
            rotation = Quaternion.identity;

            if (_muzzlePoint != null)
            {
                position = _muzzlePoint.position;
                rotation = _muzzlePoint.rotation;
                return true;
            }

            if (muzzlePoint != null)
            {
                position = muzzlePoint.position;
                rotation = muzzlePoint.rotation;
                return true;
            }

            return false;
        }

        private void OnEnable()
        {
            RefreshAllSlotVisuals();
        }

        private void OnDisable()
        {
            ClearVisuals();
        }

        /// <summary>
        ///     Re-attaches every weapon visual from the equipment state. Idempotent and safe to call any time -
        ///     an unchanged slot just gets the same visual rebuilt.
        /// </summary>
        /// <remarks>
        ///     Run on ENABLE as well as awake: a unit that was spawned or re-enabled with equipment already on it
        ///     (a save load, a pooled respawn, a squad member restored from data) must show its weapon without
        ///     waiting for the next equip. This is also the recovery path after the visuals are torn down on
        ///     disable, so a unit that is switched off and on again cannot come back empty-handed.
        /// </remarks>
        public void RefreshAllSlotVisuals()
        {
            for (var i = 0; i < WeaponVisualSlots.Length; i++)
                RefreshSlotVisual(WeaponVisualSlots[i]);
        }

        private void ClearVisuals()
        {
            foreach (var instance in _visualInstances.Values)
                DestroyVisualInstance(instance);

            _visualInstances.Clear();

            // The muzzle marker lived inside a visual that has just been destroyed.
            _muzzlePoint = null;

            // Cleanup any stray objects in case dictionary references are lost. BOTH suffixes are matched:
            // _WeaponView is what this revision writes, and _HolsterView is what the old testing-slot path
            // left behind on scene objects that were saved with those fields populated.
            var children = GetComponentsInChildren<Transform>(true);
            for (var i = children.Length - 1; i >= 0; i--)
            {
                var child = children[i];
                if (child == null) continue;

                var childName = child.name;
                if (!childName.EndsWith("_WeaponView", StringComparison.Ordinal)
                    && !childName.EndsWith("_HolsterView", StringComparison.Ordinal))
                    continue;

                DestroyVisualInstance(child.gameObject);
            }
        }

        private static void DestroyVisualInstance(GameObject visualObject)
        {
            if (visualObject == null) return;

            if (Application.isPlaying)
            {
                Destroy(visualObject);
                return;
            }

#if UNITY_EDITOR
            // Never destroy an asset reference while cleaning hierarchy objects.
            if (!AssetDatabase.Contains(visualObject))
                DestroyImmediate(visualObject);
#else
            DestroyImmediate(visualObject);
#endif
        }

        /// <summary>
        ///     Resolves the projectile prefab from the equipped weapon's own visual when none is assigned on
        ///     this component, so a weapon can carry its own projectile instead of every weapon sharing one.
        /// </summary>
        /// <remarks>
        ///     Inspects a throwaway instance because the prefab is not an asset this component can query for a
        ///     component type. A weapon with no projectile anywhere is NOT an error: <c>FireProjectileAt</c>
        ///     falls back to instant-hit damage, which is how every firearm in the project currently lands its
        ///     damage. The log line names which of the two it got, so "my gun does nothing visible" is
        ///     answerable from the console rather than by inference.
        /// </remarks>
        private void ResolveProjectilePrefabFromEquippedWeapon()
        {
            if (projectilePrefab != null) return;

            var item = _equippedItem ?? ResolveEquippedItem(EquipmentSlot.RightHand);
            if (item?.equippedVisualPrefab == null) return;

            var probe = Instantiate(item.equippedVisualPrefab);
            try
            {
                var projectile = probe.GetComponentInChildren<Projectile>(true);
                if (projectile == null)
                {
                    Debug.Log(
                        $"[WeaponSystem] Weapon '{item.itemId}' has no Projectile in its visual prefab; " +
                        "ranged shots will apply instant-hit damage instead of spawning a projectile.", this);
                    return;
                }

                projectilePrefab = projectile;
                Debug.Log($"[WeaponSystem] Resolved projectile prefab '{projectile.name}' from weapon '{item.itemId}'.", this);
            }
            finally
            {
                DestroyVisualInstance(probe);
            }
        }

        /// <summary>
        ///     Places a muzzle marker inside a freshly attached weapon visual.
        /// </summary>
        /// <remarks>
        ///     A prefab that carries its own named <c>Muzzle</c> child wins, because that is authored geometry.
        ///     Otherwise the item's offset is used, so a long rifle can shoot from its barrel while the offset
        ///     stays data instead of code - the same shape as <c>equippedVisualLocalPosition</c> beside it.
        /// </remarks>
        private static Transform PlaceMuzzleInVisual(GameObject visualInstance, ItemDefinition item)
        {
            if (visualInstance == null) return null;

            var authoredMuzzle = FindChildRecursiveIgnoreCase(visualInstance.transform, "Muzzle");
            if (authoredMuzzle != null) return authoredMuzzle;

            if (item == null) return null;

            var muzzle = new GameObject("Muzzle_Runtime").transform;
            muzzle.SetParent(visualInstance.transform, false);
            muzzle.localPosition = item.muzzleLocalPosition;
            muzzle.localRotation = Quaternion.Euler(item.muzzleLocalEulerAngles);
            return muzzle;
        }

        private Transform ResolveSocketForSlot(WeaponSlot slot)
        {
            var animator = GetComponentInChildren<Animator>();
            Transform boneTransform = null;

            if (animator != null && animator.isHuman && animator.avatar != null)
            {
                var bone = slot switch
                {
                    WeaponSlot.Hand_R => HumanBodyBones.RightHand,
                    WeaponSlot.Hand_L => HumanBodyBones.LeftHand,
                    WeaponSlot.Back => HumanBodyBones.UpperChest,
                    WeaponSlot.Hip_R => HumanBodyBones.RightUpperLeg,
                    WeaponSlot.Hip_L => HumanBodyBones.LeftUpperLeg,
                    WeaponSlot.Chest => HumanBodyBones.Chest,
                    _ => HumanBodyBones.LastBone
                };

                if (bone != HumanBodyBones.LastBone)
                    boneTransform = animator.GetBoneTransform(bone);
            }

            if (boneTransform == null)
                boneTransform = ResolveNamedBoneSocket(slot);

            // LAST RESORT IS THE ROOT, and for a holster that is worse than useless: the weapon ends up at the
            // character's feet. UpperChest in particular is optional on a humanoid rig - measured absent on the
            // UMA player avatar - so the back holster always took this path. Walking inward toward the spine
            // keeps the weapon on the body instead of dropping it on the floor.
            if (boneTransform == null && slot == WeaponSlot.Back && animator != null && animator.isHuman)
                boneTransform = animator.GetBoneTransform(HumanBodyBones.Chest)
                                ?? animator.GetBoneTransform(HumanBodyBones.Spine);

            return boneTransform ?? transform;
        }

        private Transform ResolveNamedBoneSocket(WeaponSlot slot)
        {
            var candidates = slot switch
            {
                WeaponSlot.Hand_R => new[] { "RightHand", "Hand_R", "hand_r", "mixamorig:RightHand" },
                WeaponSlot.Hand_L => new[] { "LeftHand", "Hand_L", "hand_l", "mixamorig:LeftHand" },
                WeaponSlot.Back => new[] { "Spine", "Spine1", "spine_02", "mixamorig:Spine" },
                WeaponSlot.Hip_R => new[] { "RightUpLeg", "Thigh_R", "mixamorig:RightUpLeg" },
                WeaponSlot.Hip_L => new[] { "LeftUpLeg", "Thigh_L", "mixamorig:LeftUpLeg" },
                WeaponSlot.Chest => new[] { "Chest", "Spine2", "spine_03", "mixamorig:Spine2" },
                _ => null
            };

            if (candidates == null) return null;

            foreach (var candidate in candidates)
            {
                var match = FindChildRecursiveIgnoreCase(transform, candidate);
                if (match != null) return match;
            }

            return null;
        }

        public void EquipWeapon(WeaponData weaponData)
        {
            var previousItem = _equippedItem;
            _equippedItem = ResolveActiveWeaponItem(weaponData);
            equippedWeapon = weaponData;
            CurrentAmmo = weaponData != null ? weaponData.magazineSize : 0;

            // THE VISUAL IS REBUILT HERE, not only when the item changes. Different weapons can share a
            // WeaponData, and returning to a weapon after a save restore has to re-create a visual that a
            // teardown removed.
            RefreshSlotVisual(EquipmentSlot.RightHand);

            if (!ReferenceEquals(previousItem, _equippedItem)) ResolveProjectilePrefabFromEquippedWeapon();

            // Notify the animator so equip/holster blends play on the owning unit.
            var animator = GetComponentInChildren<Animator>();
            if (animator == null) return;

            var hasWeapon = weaponData != null;
            if (HasAnimatorParameter(animator, "HasWeapon", AnimatorControllerParameterType.Bool))
                animator.SetBool(HasWeaponAnimatorParameterHash, hasWeapon);

            if (hasWeapon && HasAnimatorParameter(animator, "Equip", AnimatorControllerParameterType.Trigger))
                animator.SetTrigger(EquipAnimatorParameterHash);
        }

        /// <summary>
        ///     The item the active weapon came from: the right-hand item when it matches the given data, otherwise
        ///     whichever equipped item carries that data.
        /// </summary>
        private ItemDefinition ResolveActiveWeaponItem(WeaponData weaponData)
        {
            if (weaponData == null) return null;

            var rightHandItem = ResolveEquippedItem(EquipmentSlot.RightHand);
            if (rightHandItem != null && rightHandItem.equippedWeaponData == weaponData) return rightHandItem;

            var equipment = ResolveEquipmentSystem();
            if (equipment == null) return null;

            var equipped = equipment.EquippedItems;
            for (var i = 0; i < equipped.Count; i++)
                if (equipped[i].item != null && equipped[i].item.equippedWeaponData == weaponData)
                    return equipped[i].item;

            return null;
        }

        [ContextMenu("Swap Weapon")]
        public void SwapWeapon()
        {
            var temp = equippedWeapon;
            EquipWeapon(secondaryWeapon);
            secondaryWeapon = temp;
        }

        private static bool HasAnimatorParameter(
            Animator animator,
            string parameterName,
            AnimatorControllerParameterType expectedType)
        {
            if (animator == null || string.IsNullOrWhiteSpace(parameterName)) return false;

            var parameters = animator.parameters;
            for (var i = 0; i < parameters.Length; i++)
            {
                if (parameters[i].type != expectedType) continue;
                if (string.Equals(parameters[i].name, parameterName, StringComparison.Ordinal)) return true;
            }

            return false;
        }

        private Transform EnsureMuzzlePoint()
        {
            if (muzzlePoint != null) return muzzlePoint;

            foreach (var fallbackMuzzleSearchName in FallbackMuzzleSearchNames)
            {
                var match = FindChildRecursiveIgnoreCase(transform, fallbackMuzzleSearchName);
                if (match == null) continue;

                muzzlePoint = match;
                return muzzlePoint;
            }

            var animator = GetComponentInChildren<Animator>();
            if (animator is not { isHuman: true }) return null;

            var hand = animator.GetBoneTransform(HumanBodyBones.RightHand);
            if (hand == null) return null;

            muzzlePoint = hand;
            return muzzlePoint;
        }

        private static Transform FindChildRecursiveIgnoreCase(Transform root, string childName)
        {
            if (root == null || string.IsNullOrWhiteSpace(childName)) return null;

            if (string.Equals(root.name, childName, StringComparison.OrdinalIgnoreCase)) return root;

            for (var i = 0; i < root.childCount; i++)
            {
                var match = FindChildRecursiveIgnoreCase(root.GetChild(i), childName);
                if (match != null) return match;
            }

            return null;
        }
    }
}
