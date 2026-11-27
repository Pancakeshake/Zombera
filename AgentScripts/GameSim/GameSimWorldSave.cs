// Game sim world refresh (user seq 6605, 6606): Boot only -> World additive+active -> WorldPipelineFullRun on current code -> backup + save World.unity -> close back to Boot. Never saves Boot or World_Gen.
// unity command run_script --file AgentScripts/GameSim/GameSimWorldSave.cs --entry GameSimWorldSave.Prepare   (then .Build, .Save, .Close; wait on artifacts/jobs/last-job.txt between)
using System.IO;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using Zombera.Editor;

public static class GameSimWorldSave
{
    private const string WorldPath = "Assets/00_Scenes/00_Game/World.unity";
    private const string BootPath = "Assets/00_Scenes/00_Game/Boot.unity";
    private const string ApprovalFlag = "A:/ZomberaTemp/game-sim/refresh-saves-approved.txt"; // written only after the user's own yes, with the orch seq
    private const string BackupDir = "A:/ZomberaTemp/game-sim/world-backups";

    // Drops the open, unsaved World_Gen build (user OK required) and leaves Boot as the only scene.
    public static string ResetToBoot() => Queue("game-sim reset to Boot", () =>
    {
        var dirty = "";
        for (var i = 0; i < SceneManager.sceneCount; i++)
            if (SceneManager.GetSceneAt(i).isDirty && !SceneManager.GetSceneAt(i).path.EndsWith("/World_Gen.unity")) dirty += SceneManager.GetSceneAt(i).path + " ";
        if (dirty.Length > 0) return EditorJobResult.Failure("dirty scenes other than World_Gen: " + dirty);
        var cleared = SceneDirtiness.ClearForTests("game-sim reset to Boot (user seq 6605)");
        var boot = EditorSceneManager.OpenScene(BootPath, OpenSceneMode.Single);
        var ok = boot.isLoaded && SceneManager.sceneCount == 1;
        return new EditorJobResult(ok, "cleared=" + cleared + " scenes=" + SceneManager.sceneCount + " active=" + SceneManager.GetActiveScene().path, ok ? null : "Boot not the only scene");
    });

    public static string Prepare() => Queue("game-sim prepare", () =>
    {
        var boot = SceneManager.GetSceneByPath(BootPath);
        if (SceneManager.sceneCount > 2 || !boot.isLoaded || boot.isDirty || AnyOtherLoaded(boot))
            return EditorJobResult.Failure("need Boot as the only loaded scene, clean; active=" + SceneManager.GetActiveScene().path);
        var world = EditorSceneManager.OpenScene(WorldPath, OpenSceneMode.Additive);
        var ok = world.isLoaded && SceneManager.SetActiveScene(world);
        return new EditorJobResult(ok, "worldLoaded=" + world.isLoaded + " active=" + SceneManager.GetActiveScene().path, ok ? null : "World not loaded+active");
    });

    public static string Build() => SceneManager.GetActiveScene().path == WorldPath ? WorldPipelineFullRun.QueueFullRun() : "REFUSED: World is not the active scene";

    public static string Save() => Queue("game-sim save", () =>
    {
        var world = SceneManager.GetSceneByPath(WorldPath);
        if (!File.Exists(ApprovalFlag)) return EditorJobResult.Failure("no user approval for refresh saves: " + ApprovalFlag);
        if (!world.isLoaded || SceneManager.GetActiveScene() != world)
            return EditorJobResult.Failure("World not loaded+active");
        var bootDirty = SceneManager.GetSceneByPath(BootPath).isDirty; // the full run dirties Boot; SaveScene(world) never writes Boot and Close reloads Boot from disk
        var backup = BackupWorld();
        var saved = EditorSceneManager.SaveScene(world);
        return new EditorJobResult(saved, "backup=" + backup + " saved=" + saved + " bootDirty=" + bootDirty + " bytes=" + new FileInfo(WorldPath).Length, saved ? null : "SaveScene returned false");
    });

    public static string Close() => Queue("game-sim close", () =>
    {
        if (SceneManager.GetSceneByPath(WorldPath).isDirty) return EditorJobResult.Failure("World is dirty; refusing to drop unsaved changes");
        var cleared = SceneDirtiness.ClearForTests("game-sim close: reload Boot from disk, never save it");
        var boot = EditorSceneManager.OpenScene(BootPath, OpenSceneMode.Single);
        var ok = boot.isLoaded && !boot.isDirty && SceneManager.sceneCount == 1;
        return new EditorJobResult(ok, "cleared=" + cleared + " scenes=" + SceneManager.sceneCount + " bootDirty=" + boot.isDirty, ok ? null : "end state is not clean Boot");
    });

    // Copies the on-disk World.unity before every save; keeps the newest 2 here (the 11-08 original lives in backup-world-1108 and is never rotated).
    private static string BackupWorld()
    {
        Directory.CreateDirectory(BackupDir);
        var target = Path.Combine(BackupDir, "World-" + System.DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + ".unity");
        File.Copy(Path.GetFullPath(WorldPath), target);
        var old = Directory.GetFiles(BackupDir, "World-*.unity");
        System.Array.Sort(old);
        for (var i = 0; i < old.Length - 2; i++) File.Delete(old[i]);
        return target;
    }

    private static bool AnyOtherLoaded(Scene boot)
    {
        for (var i = 0; i < SceneManager.sceneCount; i++)
            if (SceneManager.GetSceneAt(i) != boot && SceneManager.GetSceneAt(i).isLoaded) return true;
        return false;
    }

    private static string Queue(string name, System.Func<EditorJobResult> work) =>
        EditorJobQueue.TryBegin(name, work, out var error) ? "QUEUED " + name + " -> " + EditorJobQueue.StatusPath : "REFUSED: " + error;
}
