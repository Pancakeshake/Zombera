namespace Zombera.BuildingSystem
{
    /// <summary>
    ///     Build-mode gate. B-1b deliberately leaves no build mode in the game, so every read answers
    ///     "not active"; B3 replaces this stub with the real placement host state.
    /// </summary>
    public static class BuildModeState
    {
        public static bool IsActive => false;
    }
}
