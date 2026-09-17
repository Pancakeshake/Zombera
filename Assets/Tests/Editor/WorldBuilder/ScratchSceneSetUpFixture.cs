#if UNITY_EDITOR
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Runs every test in this assembly inside a throwaway additive scene instead of whatever scene the Editor
/// happens to have open.
///
/// WHY IT EXISTS. The Unity Test Framework refuses to start while ANY open scene is dirty
/// ("Cannot run tests: 1 open scene(s) have unsaved changes"). Creating a GameObject marks its scene dirty,
/// and sixteen fixtures in this assembly create GameObjects, so a suite run dirtied the real World_Gen scene
/// and thereby blocked the NEXT run. Unity exposes no supported way to clear a scene's dirty flag, so the
/// only real fix is to keep test objects out of the persistent scene.
///
/// Declared with no namespace on purpose: an NUnit SetUpFixture outside any namespace applies to the whole
/// assembly, so this covers the WorldBuilder, WorldState and root-level test classes without touching any of
/// them. The scratch scene is empty, additive, never saved, and removed on teardown, so the Editor's own
/// scene is left exactly as it was found.
/// </summary>
[SetUpFixture]
public sealed class ScratchSceneSetUpFixture
{
    private Scene _previousScene;
    private Scene _scratchScene;
    private bool _created;

    [OneTimeSetUp]
    public void OpenScratchScene()
    {
        _previousScene = SceneManager.GetActiveScene();
        _scratchScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
        if (!_scratchScene.IsValid())
            return;

        SceneManager.SetActiveScene(_scratchScene);
        _created = true;
    }

    [OneTimeTearDown]
    public void CloseScratchScene()
    {
        if (!_created)
            return;

        _created = false;
        if (_previousScene.IsValid())
            SceneManager.SetActiveScene(_previousScene);
        if (_scratchScene.IsValid())
            EditorSceneManager.CloseScene(_scratchScene, removeScene: true);
    }
}
#endif
