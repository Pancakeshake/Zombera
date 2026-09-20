#if UNITY_EDITOR
using System.Text;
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
    private bool _adopted;

    [OneTimeSetUp]
    public void OpenScratchScene()
    {
        _previousScene = SceneManager.GetActiveScene();

        // The Unity Test Framework ALREADY opens an untitled empty scene for an EditMode run, and Unity refuses
        // to add a scene while an untitled scene is present ("Cannot create a new scene additively with an
        // untitled scene unsaved"). That untitled scene IS the scratch scene: it has no asset behind it, so
        // nothing collected in it can be saved. Adopting it is what keeps this fixture from throwing in
        // OneTimeSetUp, which used to fail EVERY test in the assembly at once.
        //
        // It must also be made ACTIVE. A scratch scene that is merely open collects nothing, and every GameObject
        // a test creates lands in whatever scene IS active - which is how the persistent World_Gen scene kept
        // getting dirtied and blocking the next run at the test-runner guard.
        if (string.IsNullOrEmpty(_previousScene.path))
        {
            _adopted = true;
            SceneManager.SetActiveScene(_previousScene);
            return;
        }

        if (!TryCreateScratchScene(out var reason))
        {
            // Any other reason we cannot isolate: NEVER fail the whole assembly over editor scene bookkeeping.
            // Isolating the tests is a nicety, running them is the point. Fall back to whatever scene is open
            // and say precisely why.
            //
            // Deliberately not "fixed" by closing the offending scene: CloseScene can raise a save prompt, and a
            // modal dialog in an unattended run wedges the Editor - far worse than running in the open scene.
            Debug.LogWarning(
                "[ScratchSceneSetUpFixture] No scratch scene (" + reason + "); running tests in scene '" +
                _previousScene.name + "'. Open scenes: " + DescribeOpenScenes());
            _created = false;
            return;
        }

        SceneManager.SetActiveScene(_scratchScene);
        _created = true;
    }

    [OneTimeTearDown]
    public void CloseScratchScene()
    {
        if (!_created && !_adopted)
            return;

        if (_previousScene.IsValid())
            SceneManager.SetActiveScene(_previousScene);

        // An adopted scene belongs to the runner, so it is left alone; only a scene this fixture created is
        // closed, and it was never saved.
        if (!_created)
            return;

        _created = false;
        if (_scratchScene.IsValid())
            EditorSceneManager.CloseScene(_scratchScene, removeScene: true);
    }

    /// <summary>
    ///     Creates the empty additive scratch scene. Returns false (with a reason) instead of throwing, so the
    ///     caller can degrade to the open scene rather than taking down every test in the assembly.
    /// </summary>
    private bool TryCreateScratchScene(out string reason)
    {
        try
        {
            _scratchScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
        }
        catch (System.Exception exception)
        {
            _scratchScene = default;
            reason = exception.GetType().Name + ": " + exception.Message;
            return false;
        }

        if (_scratchScene.IsValid() && _scratchScene.isLoaded)
        {
            reason = null;
            return true;
        }

        reason = "NewScene returned an invalid scene";
        return false;
    }

    /// <summary>Dumps the open-scene inventory into the failure message, so the cause is diagnosable in one run.</summary>
    private static string DescribeOpenScenes()
    {
        var builder = new StringBuilder();
        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            if (i > 0)
                builder.Append("; ");
            builder.Append(scene.name)
                .Append("(dirty=").Append(scene.isDirty)
                .Append(", loaded=").Append(scene.isLoaded)
                .Append(", path=").Append(string.IsNullOrEmpty(scene.path) ? "<untitled>" : scene.path)
                .Append(')');
        }

        return builder.Length == 0 ? "<none>" : builder.ToString();
    }
}
#endif
