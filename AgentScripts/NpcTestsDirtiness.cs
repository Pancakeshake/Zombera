// Scope: clears scene dirty flags in memory around the NPC dialogue EditMode test run (never saves a scene).
public static class NpcTestsDirtiness
{
    public static string Before()
    {
        Zombera.Editor.SceneDirtiness.ClearForTests("before npc-dialogue tests");
        return "cleared before npc-dialogue tests";
    }

    public static string After()
    {
        Zombera.Editor.SceneDirtiness.ClearForTests("after npc-dialogue tests");
        return "cleared after npc-dialogue tests";
    }
}
