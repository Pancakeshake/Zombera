// Append-only persistence keys, values copied from LIVE so the manager's reads match. Moved out of
// MeleeDomainStubs (already over 500 lines) so the speciality keys added for the live CombatSpeciality*
// files do not grow that shim; the enum itself cannot be partial.
namespace Zombera.Characters
{
    public enum UnitStatKey
    {
        Strength = 0,
        Shooting = 1,
        Melee = 2,
        Medical = 3,
        Engineering = 4,
        Toughness = 5,
        Constitution = 6,
        Agility = 7,
        Endurance = 8,
        Scavenging = 9,
        Stealth = 10,
        Perception = 11,
        Crafting = 12,
        Cooking = 13,
        Vigilance = 14,
        Negotiation = 15,
        Mechanics = 16,
        Leadership = 17,
        Pistols = 18,
        Rifles = 19,
        Shotguns = 20,
        Blades = 21,
        Blunt = 22
    }
}
