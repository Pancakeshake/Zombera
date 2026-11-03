namespace Zombera.Vfx
{
    /// <summary>Receives exact grant changes for a long-lived handle.</summary>
    public interface IVfxGrantListener
    {
        void OnVfxGrantChanged(VfxHandle handle, VfxGrant grant);
    }
}
