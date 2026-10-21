namespace Zombera.World
{
    /// <summary>
    ///     The names the fence proxying contract is spelled with, shared by the code that
    ///     AUTHORS a proxy (the city pipeline) and the code that FINDS one at runtime.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         WHY THIS LIVES IN CORE. The generator is <c>CityPrefabResidentialLotBuilder</c>, in
    ///         <c>Zombera.World.City</c>, and the runtime consumer is <c>FenceProxyManager</c>, in
    ///         <c>Zombera.World</c> — which <c>Zombera.World.City</c> cannot reference, because
    ///         that reference runs the wrong way (<c>Zombera.World</c> already references
    ///         <c>Zombera.World.City</c>). Core is the only assembly both can see. This is the
    ///         same move <c>PerfTrace</c> needed, and the namespace is deliberately unchanged so
    ///         no call site has to care which assembly the type ended up in.
    ///     </para>
    ///     <para>
    ///         WHY SHARED AT ALL. These are the join between a baked mesh and the thing that swaps
    ///         it in. A rename on one side only is silent: the baked proxy is authored, the
    ///         manager never recognises it, and the scene grows 356 unused GameObjects while the
    ///         runtime quietly merges its own copy. One constant cannot drift from itself.
    ///     </para>
    /// </remarks>
    public static class FenceProxyNaming
    {
        /// <summary>Root the world builder parents every named area under.</summary>
        public const string AreasContainerName = "CityNamedAreas";

        /// <summary>Per-area container the fence pieces are parented to.</summary>
        public const string FencesContainerName = "Fences";

        /// <summary>Child of the container that holds the merged proxy.</summary>
        public const string ProxyObjectName = "FenceProxy";

        /// <summary>Suffix on the opaque copy of a kit material, e.g. <c>Fence_Timber_Proxy</c>.</summary>
        public const string ProxyMaterialSuffix = "_Proxy";
    }
}
