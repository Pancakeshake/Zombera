// PlaytestCombatModule.Defense.cs — Direct-control Melee Block, Parry window, and Agility Dodge
// powered directly by Zombera's pure MeleeDefenseRules.cs.

using System;
using System.Collections.Generic;
using Zombera.Combat.Melee;

namespace ZomberaOrchHub.WorldSim.Playtest
{
    public sealed partial class PlaytestCombatModule
    {
        private bool _isBlocking;
        private double _blockStartedAt = -10.0;
        private double _blockLockoutUntil = -10.0;
        private double _dodgeCooldownUntil = -10.0;
        private int _parriesLanded;
        private int _dodgesPerformed;

        private bool IsInParryWindow =>
            _isBlocking && (_simSeconds - _blockStartedAt) <= MeleeDefenseRules.ParryWindowSeconds(GetSkillLevel("Melee"));

        private void TickDefense(float dtSeconds)
        {
            if (!_isBlocking) return;
            _stamina = MathF.Max(0f, _stamina - MeleeDefenseRules.HoldStaminaPerSecond * dtSeconds);
            if (_stamina <= 0.05f)
            {
                _isBlocking = false;
                _blockLockoutUntil = _simSeconds + MeleeDefenseRules.BlockBreakLockoutSeconds;
                _lastSummary = "Guard broke (exhausted stamina)";
            }
        }

        public (bool Ok, string Summary, object Detail, List<PlaytestFxEventDto> Fx) SetBlocking(
            bool active, float px, float py, float pz, float pyaw,
            IReadOnlyList<PlaytestCombatTarget> targets, long tick = 0, Func<long> nextFxId = null)
        {
            var fx = new List<PlaytestFxEventDto>();
            if (!active)
            {
                _isBlocking = false;
                _lastSummary = "Guard lowered";
                return (true, _lastSummary, new { blocking = false }, fx);
            }
            if (_simSeconds < _blockLockoutUntil)
            {
                _lastSummary = $"Block locked out ({_blockLockoutUntil - _simSeconds:F1}s)";
                return (false, _lastSummary, new { lockedOut = true }, fx);
            }
            var meleeLvl = GetSkillLevel("Melee");
            var strLvl = GetSkillLevel("Strength");
            var parryWin = MeleeDefenseRules.ParryWindowSeconds(meleeLvl);
            if (!_isBlocking)
            {
                _isBlocking = true;
                _blockStartedAt = _simSeconds;
            }

            // If a hostile is right within melee strike distance during the parry window, resolve a live parry/block!
            var near = PickNearestTarget(px, pz, targets, 3.2f, null);
            if (near != null)
            {
                var dx = near.X - px;
                var dz = near.Z - pz;
                var dot = MeleeDefenseRules.AttackDot(MathF.Sin(pyaw), MathF.Cos(pyaw), dx, dz);
                var res = MeleeDefenseRules.Resolve(18f, false, meleeLvl, strLvl, _stamina, MeleeDefenseRules.IsWithinBlockArc(dot), IsInParryWindow);
                _stamina = MathF.Max(0f, _stamina - res.StaminaSpent);
                if (res.Parried)
                {
                    _parriesLanded++;
                    AddSkillXp("Melee", 12f);
                    fx.Add(new PlaytestFxEventDto { Id = nextFxId?.Invoke() ?? 0, Tick = tick, Kind = "parry", X1 = px, Y1 = py + 1.25f, Z1 = pz, X2 = near.X, Y2 = near.Y + 1.25f, Z2 = near.Z, Value = res.AttackerStunSeconds, Label = "PARRY!" });
                    _lastSummary = $"PARRIED target #{near.Id}! Stunned {res.AttackerStunSeconds:F1}s (0 dmg)";
                    return (true, _lastSummary, new { blocking = true, parried = true, stun = res.AttackerStunSeconds, parryWindow = parryWin }, fx);
                }
                if (res.Blocked)
                {
                    fx.Add(new PlaytestFxEventDto { Id = nextFxId?.Invoke() ?? 0, Tick = tick, Kind = "block", X1 = px, Y1 = py + 1.2f, Z1 = pz, X2 = near.X, Y2 = near.Y + 1.2f, Z2 = near.Z, Value = res.DamageTaken, Label = "BLOCKED" });
                    _lastSummary = $"Blocked strike ({res.DamageTaken:F0} chip dmg, -{res.StaminaSpent:F1} stam)";
                    return (true, _lastSummary, new { blocking = true, blocked = true, damageTaken = res.DamageTaken }, fx);
                }
            }

            fx.Add(new PlaytestFxEventDto { Id = nextFxId?.Invoke() ?? 0, Tick = tick, Kind = "block", X1 = px, Y1 = py + 1.2f, Z1 = pz, X2 = px + MathF.Sin(pyaw) * 1.4f, Y2 = py + 1.2f, Z2 = pz + MathF.Cos(pyaw) * 1.4f, Value = parryWin, Label = "GUARD" });
            _lastSummary = $"Guard raised (parry window {parryWin * 1000f:F0}ms, DR {MeleeDefenseRules.DamageReduction(meleeLvl):P0})";
            return (true, _lastSummary, new { blocking = true, parryWindow = parryWin, reduction = MeleeDefenseRules.DamageReduction(meleeLvl) }, fx);
        }

        public (bool Ok, string Summary, object Detail, List<PlaytestFxEventDto> Fx) PerformDodge(
            float px, float py, float pz, float dirYawRad, long tick = 0, Func<long> nextFxId = null)
        {
            var fx = new List<PlaytestFxEventDto>();
            if (_simSeconds < _dodgeCooldownUntil)
            {
                _lastSummary = "Dodge recharging";
                return (false, _lastSummary, new { cooldown = true }, fx);
            }
            var agi = GetSkillLevel("Agility");
            var cost = MeleeDefenseRules.DodgeStaminaCost(agi);
            if (_stamina < cost)
            {
                _lastSummary = $"Not enough stamina to dodge (need {cost:F1}, have {_stamina:F1})";
                return (false, _lastSummary, new { stamina = _stamina, cost }, fx);
            }

            _isBlocking = false;
            _stamina = MathF.Max(0f, _stamina - cost);
            _dodgeCooldownUntil = _simSeconds + 0.65;
            _dodgesPerformed++;
            AddSkillXp("Agility", 6f);
            var dist = 3.2f + 0.8f * Zombera.Characters.SkillProgressionCurve.Eased(agi);
            var nx = px + MathF.Sin(dirYawRad) * dist;
            var nz = pz + MathF.Cos(dirYawRad) * dist;
            fx.Add(new PlaytestFxEventDto { Id = nextFxId?.Invoke() ?? 0, Tick = tick, Kind = "dodge", X1 = px, Y1 = py + 0.4f, Z1 = pz, X2 = nx, Y2 = py + 0.4f, Z2 = nz, Value = cost, Label = "DODGE" });
            _lastSummary = $"Dodged {dist:F1}m (-{cost:F1} stamina)";
            return (true, _lastSummary, new { x = nx, z = nz, dist, cost }, fx);
        }
    }
}
