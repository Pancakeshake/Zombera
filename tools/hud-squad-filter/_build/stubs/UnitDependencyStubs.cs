// Signature-only stand-ins for the Zombera.Gameplay types Unit.cs touches. They exist so the real
// Assets/01_Game/03_Characters/Core/Unit.cs can be compiled as a leaf, without referencing the shipped
// Zombera.Gameplay.dll - which already defines Unit, and a source type cannot also be imported.
using UnityEngine;

namespace Zombera.Characters
{
    public enum UnitRole
    {
        Player,
        SquadMember,
        Survivor,
        Enemy,
        Zombie,
        Bandit
    }

    public enum UnitFaction
    {
        Survivor,
        Zombie,
        Bandit
    }

    public static class UnitFactionUtility
    {
        public static UnitFaction CoarseFactionFromFactionId(string factionId)
        {
            return UnitFaction.Survivor;
        }

        public static string DefaultFactionIdFromRole(UnitRole role)
        {
            return string.Empty;
        }
    }

    public interface IUnit
    {
        string UnitId { get; }
        UnitRole Role { get; }
        UnitController Controller { get; }
        UnitHealth Health { get; }
        UnitCombat Combat { get; }
        UnitInventory Inventory { get; }
        UnitStats Stats { get; }
        MonoBehaviour OptionalAI { get; }
    }

    public sealed class UnitController : MonoBehaviour
    {
        public void SetRole(UnitRole role)
        {
        }
    }

    public sealed class UnitHealth : MonoBehaviour
    {
        public bool IsDead => false;
    }

    public sealed class UnitCombat : MonoBehaviour
    {
    }

    public sealed class UnitInventory : MonoBehaviour
    {
    }

    public sealed class UnitStats : MonoBehaviour
    {
    }
}

namespace Zombera.Factions
{
    public sealed class FactionMember : MonoBehaviour
    {
        public string FactionId => string.Empty;

        public void EnsureSeededFromRole(Zombera.Characters.UnitRole role)
        {
        }
    }
}

namespace Zombera.Systems
{
    public sealed class UnitManager : MonoBehaviour
    {
        public static bool HasInstance => false;
        public static UnitManager Instance => null;

        public void RegisterUnit(Zombera.Characters.Unit unit)
        {
        }

        public void UnregisterUnit(Zombera.Characters.Unit unit)
        {
        }
    }
}
