namespace Zombera.Vfx.Runtime
{
    /// <summary>Ordered data provider. The first provider that returns a definition with a usable prefab wins.</summary>
    public interface IVfxProvider
    {
        string ProviderId { get; }

        bool TryResolve(VfxKey key, VfxLodBand band, out VfxEffectDefinition definition);
    }
}
