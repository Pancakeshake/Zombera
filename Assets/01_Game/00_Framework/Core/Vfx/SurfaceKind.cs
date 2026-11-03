namespace Zombera.Vfx
{
    /// <summary>Serialized surface ids. Values are explicit and append-only.</summary>
    public enum SurfaceKind : byte
    {
        Unknown = 0,
        Concrete = 1,
        Brick = 2,
        Plaster = 3,
        Metal = 4,
        Wood = 5,
        Dirt = 6,
        Grass = 7,
        Sand = 8,
        Water = 9,
        Glass = 10,
        Flesh = 11,
        Zombie = 12,
        Mud = 13,
        Snow = 14
    }
}
