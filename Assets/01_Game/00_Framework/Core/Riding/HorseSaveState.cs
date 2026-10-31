// Scope: the Unity-free state one horse hands to and takes from the save mapper.
namespace Zombera.Riding
{
    /// <summary>Runtime snapshot of one horse, already sanitised by <see cref="HorseSaveMapper" />.</summary>
    public readonly struct HorseSaveState
    {
        public HorseSaveState(
            string id,
            float x,
            float y,
            float z,
            float yaw,
            float health,
            float stamina,
            bool owned,
            string kind)
        {
            Id = id ?? string.Empty;
            X = x;
            Y = y;
            Z = z;
            Yaw = yaw;
            Health = health;
            Stamina = stamina;
            Owned = owned;
            Kind = kind ?? string.Empty;
        }

        public string Id { get; }
        public float X { get; }
        public float Y { get; }
        public float Z { get; }
        public float Yaw { get; }
        public float Health { get; }
        public float Stamina { get; }
        public bool Owned { get; }
        public string Kind { get; }

        /// <summary>A saved zero-health horse must come back dead rather than be skipped.</summary>
        public bool IsDead => Health <= 0f;
    }

    /// <summary>What <see cref="HorseSaveMapper.Apply" /> needs from the live horse world.</summary>
    public interface IHorseSaveRegistry
    {
        /// <summary>Destroys every horse a load owns: owned horses and any dead horse it saved.</summary>
        void DestroyOwnedHorses();

        /// <summary>Creates one horse from a sanitised row.</summary>
        void Spawn(in HorseSaveState state);
    }
}
