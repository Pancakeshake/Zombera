namespace Zombera.Core
{
    /// <summary>The one world seed the game builds.</summary>
    /// <remarks>
    ///     <para>
    ///     ONE DEFINITION ON PURPOSE. The seed used to be reachable from five places that could disagree without
    ///     anything failing: <c>WorldManager.worldSeed</c>, <c>ChunkGenerator.worldSeed</c>,
    ///     <c>RoadNetworkSettings.editorPreviewWorldSeed</c>, <c>RoadNetworkSeedResolver.DefaultSeed</c> (a bare
    ///     <c>12345</c>), and a <c>Random.Range</c> roll in <c>GameManager.StartNewGame</c>. The visible symptom was
    ///     road networks building from <c>12345</c> while the session ran on a different seed, because
    ///     <c>ProceduralRoadSystem.Awake</c> resolves its seed BEFORE the procedural session exists and therefore falls
    ///     all the way through to the resolver's default - it never sees the session seed it was supposed to use.
    ///     </para>
    ///     <para>
    ///     Read this rather than writing a seed literal at a call site, so "which world is the game" has one answer.
    ///     The hub's reference seed is also 1 (<c>CityPipelineRunnerWindow.ThreeOceansOneMountainReferenceSeed</c>),
    ///     so the authored world and the shipped world agree.
    ///     </para>
    ///     <para>
    ///     SAVES ARE UNAFFECTED. A save stores its own seed and restores it through
    ///     <c>WorldManager.ApplyLoadedProceduralWorld</c>, which is applied BEFORE <c>InitializeWorld</c> - the pin
    ///     only decides what a NEW game starts from, never what a loaded one uses.
    ///     </para>
    /// </remarks>
    public static class WorldSeedDefaults
    {
        /// <summary>
        ///     The seed every new session uses, and the fallback for every resolver that needs one before a session
        ///     exists.
        /// </summary>
        public const int Pinned = 1;
    }
}
