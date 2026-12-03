// Small playable arena rosters for the Godot battle showcase.
using Zombera.Sim;

namespace Zombera.Combat.Melee.Actions
{
    public sealed partial class CombatArenaSim
    {
        public const string ShowcaseMeleeTeams = "showcase_melee_teams";
        public const string ShowcaseRiflesVsMelee = "showcase_rifles_vs_melee";
        public const string ShowcaseMeleeVsZombies = "showcase_melee_vs_zombies";
        public const string ShowcaseMixedVsZombies = "showcase_mixed_vs_zombies";

        public bool ProjectileFriendlyFireEnabled { get; private set; }
        public int FriendlyProjectileHits { get; private set; }

        private bool BuildShowcaseBattle(string name)
        {
            switch (name)
            {
                case ShowcaseMeleeTeams:
                    AddShowcaseMeleeTeam(CombatFaction.Survivor);
                    AddShowcaseMeleeTeam(CombatFaction.HostileHuman, CombatWeaponKind.Katana);
                    return true;
                case ShowcaseRiflesVsMelee:
                    ProjectileFriendlyFireEnabled = true;
                    AddShowcaseHuman(CombatFaction.Survivor, CombatWeaponKind.SwordAndShield, -0.05f, -1.7f);
                    AddShowcaseHuman(CombatFaction.Survivor, CombatWeaponKind.Rifle, -1.1f, -4.8f);
                    AddShowcaseHuman(CombatFaction.Survivor, CombatWeaponKind.Rifle, 1.2f, -5.5f);
                    AddShowcaseMeleeTeam(CombatFaction.HostileHuman);
                    return true;
                case ShowcaseMeleeVsZombies:
                    AddShowcaseHuman(CombatFaction.Survivor, CombatWeaponKind.SwordAndShield, -0.9f, -2.3f);
                    AddShowcaseHuman(CombatFaction.Survivor, CombatWeaponKind.Katana, 0.95f, -2.5f);
                    AddShowcaseZombies(4);
                    return true;
                case ShowcaseMixedVsZombies:
                    ProjectileFriendlyFireEnabled = true;
                    AddShowcaseHuman(CombatFaction.Survivor, CombatWeaponKind.SwordAndShield, -0.8f, -2.1f);
                    AddShowcaseHuman(CombatFaction.Survivor, CombatWeaponKind.Polearm, 0.9f, -2.4f);
                    AddShowcaseHuman(CombatFaction.Survivor, CombatWeaponKind.Rifle, 0.0f, -5.6f);
                    AddShowcaseZombies(5);
                    return true;
                default:
                    return false;
            }
        }

        private void AddShowcaseMeleeTeam(CombatFaction faction, CombatWeaponKind wing = CombatWeaponKind.Polearm)
        {
            var side = faction == CombatFaction.Survivor ? -1f : 1f;
            AddShowcaseHuman(faction, CombatWeaponKind.SwordAndShield, 0.15f * side, 2.1f * side);
            AddShowcaseHuman(faction, wing, 1.5f * side, 3.1f * side);
            AddShowcaseHuman(faction, CombatWeaponKind.Katana, -1.6f * side, 2.8f * side);
        }

        private void AddShowcaseHuman(CombatFaction faction, CombatWeaponKind weapon, float x, float z)
        {
            var id = _fighters.Count + 1;
            var sex = id % 2 == 0 ? "female" : "male";
            var yaw = faction == CombatFaction.Survivor ? 0f : 180f;
            _fighters.Add(MeleeActionRules.CreateFighter(id, faction + "_" + weapon + "_" + id, faction, sex,
                weapon, 58f, 58f, 64f, new SimVec3(x, 0f, z), yaw));
        }

        private void AddShowcaseZombies(int count)
        {
            for (var i = 0; i < count; i++)
            {
                var id = _fighters.Count + 1;
                var weapon = i % 3 == 1 ? CombatWeaponKind.ZombieLunge : CombatWeaponKind.ZombieClaw;
                var x = (i - (count - 1) * 0.5f) * 1.4f + _rng.Range(-0.2f, 0.2f);
                var z = 2.8f + (i % 2) * 1.2f + _rng.Range(-0.3f, 0.3f);
                _fighters.Add(MeleeActionRules.CreateFighter(id, "Zombie_" + id, CombatFaction.Zombie,
                    i % 2 == 0 ? "female" : "male", weapon, 25f, 25f, 25f, new SimVec3(x, 0f, z), 180f));
            }
        }
    }
}
