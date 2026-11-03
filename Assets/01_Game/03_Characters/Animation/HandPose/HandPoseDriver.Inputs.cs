// Input resolution for HandPoseDriver: cached gameplay facts plus the base-layer state sets that
// decide clip yield and fist stance. Kept out of the lifecycle file so both stay small.
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters.Riding;
using Zombera.Combat.Firearms;
using Zombera.Combat.Melee;

namespace Zombera.Characters.Animation.HandPose
{
    public sealed partial class HandPoseDriver
    {
        private static readonly string[] DefaultYieldStates =
        {
            "Crouch_Enter", "Crouch_Exit", "CrouchLocomotion", "Crawl_Enter", "Crawl_Exit",
            "CrawlLocomotion", "DodgeLeft", "DodgeRight", "Hit", "Dead", "Sit_Enter", "Sit_Exit",
            "Sprint_Exit", "BowAim", "BowNotch", "BowShoot", "BowRapidFire"
        };

        private static readonly string[] DefaultLeftYieldStates =
        {
            "Crouch_Enter", "Crouch_Exit", "CrouchLocomotion", "Crawl_Enter", "Crawl_Exit",
            "CrawlLocomotion", "DodgeLeft", "DodgeRight", "Hit", "Dead", "Sit_Enter", "Sit_Exit",
            "Sprint_Exit", "BowAim", "BowNotch", "BowShoot", "BowRapidFire", "Attack_SwordSlash",
            "Attack_Sword_LightB", "Attack_Sword_LightC", "Attack_Sword_LightD",
            "Attack_Sword_HeavyA", "Attack_Sword_HeavyB", "Attack_Sword_HeavyC", "Attack_Sword_Dash",
            "Attack_Sword_GroundPound", "Attack_Sword_HeavyD", "Block"
        };

        private static readonly string[] DefaultFistStates =
        {
            "CombatIdle", "CombatLocomotion", "CombatEntry", "Attack", "Attack_Jab", "Attack_Cross",
            "Attack_Hook", "Attack_Uppercut", "Attack_Knee", "Attack_Combo", "Attack_LowKick"
        };

        private HandPoseInput BuildInput()
        {
            var latest = _overrideCount > 0 ? _overrides[_overrideCount - 1] : default;
            var drawn = _weapon != null && _weapon.EquippedWeapon != null && _weapon.IsWeaponDrawn;
            var dead = _unit != null && _unit.Health != null && _unit.Health.IsDead;
            var riding = MountOccupancy.IsRiding(_unit);
            var heavyCarry = _inventory != null && _inventory.IsHeavyCarry(_heavyCarryThreshold);
            return new HandPoseInput(
                ResolveHeldKind(riding),
                drawn,
                _weapon != null && _weapon.IsReloading,
                riding,
                heavyCarry,
                dead,
                ClipAnimates(_leftYieldHashes),
                ClipAnimates(_rightYieldHashes),
                ClipAnimates(_fistHashes),
                latest.Left,
                latest.Right,
                latest.Weight);
        }

        private HeldKind ResolveHeldKind(bool riding)
        {
            if (_weapon == null || _weapon.EquippedWeapon == null)
            {
                return HeldKind.None;
            }

            if (_weapon.IsBowEquipped)
            {
                return HeldKind.Bow;
            }

            if (_weapon.HasMeleeEquipped)
            {
                return ResolveMeleeKind(riding);
            }

            if (!_weapon.HasFirearmEquipped)
            {
                return HeldKind.None;
            }

            switch (_weapon.EquippedWeapon.firearmClass)
            {
                case FirearmClass.Pistol:
                case FirearmClass.SMG:
                    return HeldKind.Pistol;
                case FirearmClass.Rifle:
                case FirearmClass.Shotgun:
                    return HeldKind.Rifle;
                default:
                    return HeldKind.None;
            }
        }

        private HeldKind ResolveMeleeKind(bool riding)
        {
            var melee = _weapon.EquippedWeapon.meleeWeaponData;
            if (melee == null)
            {
                return HeldKind.None;
            }

            if (riding && melee.meleeClass == MeleeClass.Lance)
            {
                return HeldKind.Melee1H;
            }

            return melee.holdStyle == MeleeHoldStyle.Melee2H || melee.twoHanded
                ? HeldKind.Melee2H
                : HeldKind.Melee1H;
        }

        private bool ClipAnimates(HashSet<int> hashes)
        {
            if (_animator.layerCount == 0)
            {
                return false;
            }

            return hashes.Contains(_animator.GetCurrentAnimatorStateInfo(0).shortNameHash);
        }

        private static void BuildYieldHashes(string[] stateNames, HashSet<int> destination)
        {
            if (stateNames == null)
            {
                return;
            }

            for (var i = 0; i < stateNames.Length; i++)
            {
                if (!string.IsNullOrEmpty(stateNames[i]))
                {
                    destination.Add(Animator.StringToHash(stateNames[i]));
                }
            }
        }
    }
}
