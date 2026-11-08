// RecipeNoop.cs - compile-only probe for the orch recipe layer.
// run_script --dry_run compiles this in memory; it is never loaded and nothing executes.
// Lives outside Assets/ on purpose so writing it never triggers an asset import.
public static class RecipeNoop
{
    public static int Run()
    {
        return 0;
    }
}
