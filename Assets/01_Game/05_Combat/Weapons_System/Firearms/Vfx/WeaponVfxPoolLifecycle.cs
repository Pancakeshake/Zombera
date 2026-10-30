namespace Zombera.Combat
{
    /// <summary>
    ///     Pure reuse rule for the shared firearm VFX pool, kept free of UnityEngine so it can be
    ///     unit-tested offline. A pool whose root was destroyed by leaving play mode (or by a scene
    ///     teardown) must never be handed out again, even though the managed static still points at it.
    /// </summary>
    public static class WeaponVfxPoolLifecycle
    {
        /// <summary>
        ///     True only when the cached instance exists, has not been disposed and still owns a live root.
        /// </summary>
        public static bool CanReuse(bool instanceExists, bool disposed, bool rootAlive)
        {
            if (!instanceExists) return false;
            if (disposed) return false;
            return rootAlive;
        }
    }
}
