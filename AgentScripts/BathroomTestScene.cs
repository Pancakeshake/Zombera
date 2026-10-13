using Zombera.Editor;

/// <summary>
///     Clears the open scenes' dirty flags around a test run.
/// </summary>
/// <remarks>
///     The Test Runner will not start while any open scene is dirty; it offers to SAVE it instead, and
///     accepting writes a ~1.7 GB scene that the world pipeline regenerates anyway. Clearing the flag in
///     memory is the supported route, and it must happen at BOTH ends: the tests dirty the scene they run
///     in, so clearing only beforehand hands the next run the same prompt.
/// </remarks>
public static class BathroomTestScene
{
    public static string Before() => Report("before bathroom packer tests");

    public static string After() => Report("after bathroom packer tests");

    private static string Report(string label)
    {
        var cleared = SceneDirtiness.ClearForTests(label);
        return cleared < 0
            ? "CLEAR FAILED (-1): ClearSceneDirtiness is gone after a Unity upgrade; the save prompt is " +
              "unavoidable and the scene must NOT be saved"
            : $"cleared {cleared} dirty scene(s) {label}";
    }
}
