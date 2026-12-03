// Authored combat motions for the equipped survivor's existing grip family.
namespace Zombera.GodotSpike
{
    internal static class GodotSurvivorMeleeClips
    {
        private const string Pack = "combat/KI_";
        private sealed record Motions(string Guard, string Hit, params string[] Attacks);

        private static readonly Motions Fists = new(Pack + "Combat_Idle", null, Pack + "Punch_R1", Pack + "Punch_L1");
        private static readonly Motions Blade = new(Pack + "1H_Parry_Loop", Pack + "1H_Parry_Hit",
            Pack + "1H_Slash_R1", Pack + "1H_Slash_R2", Pack + "1H_Slash_R3", Pack + "1H_Slash_R4");
        private static readonly Motions TwoHand = new(Pack + "2H_Parry_Loop", Pack + "2H_Parry_Hit",
            Pack + "2H_Swing_1", Pack + "2H_Swing_2", Pack + "2H_Swing_3", Pack + "2H_Swing_4");
        private static readonly Motions Pole = new(Pack + "Pole_Parry_Loop", Pack + "Pole_Parry_Hit",
            Pack + "Pole_Attack_1", Pack + "Pole_Attack_2", Pack + "Pole_Attack_3");
        private static readonly Motions Shield = new(Pack + "Shield_Block_Loop", Pack + "Shield_Block_Hit", Pack + "Shield_Bash_1");

        private static Motions For(string key) => key switch
        {
            "fire_axe" or "sledgehammer" or "katana" => TwoHand,
            "polearm" or "pool_cue" => Pole,
            "sword_1h" or "fryingpan" => Blade,
            "shield" => Shield,
            _ => Fists
        };

        internal static string Attack(string key, int comboIndex)
        {
            var attacks = For(key).Attacks;
            return attacks[(int)((uint)comboIndex % (uint)attacks.Length)];
        }

        internal static string Guard(string key) => For(key).Guard;
        internal static string GuardHit(string key) => For(key).Hit;
    }
}
