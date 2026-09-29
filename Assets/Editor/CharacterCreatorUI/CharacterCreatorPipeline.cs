using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Debug = UnityEngine.Debug;

namespace Zombera.Editor.CharacterCreatorUI
{
    /// <summary>
    ///     Runs the whole character-creator UI pipeline from one call, off the MCP request.
    /// </summary>
    /// <remarks>
    ///     WHY A QUEUE AND NOT A DIRECT CALL. The pipeline re-slices the atlas (~90 flood fills over 1.5M pixels),
    ///     reimports the texture, rewrites the prefab and renders a 2025x1024 capture. Run inline that is long
    ///     enough to trip the MCP client's retry storm, which re-executes the whole thing about ten times - and the
    ///     repeated runs are what makes it slow, not the work. Per AGENTS.md section 9 the call may only QUEUE; the
    ///     work happens on <c>EditorApplication.update</c> with no MCP request in flight, and the result is written
    ///     to a file that local tools can read.
    ///     <para>
    ///         IT SURVIVES A DOMAIN RELOAD, because the pipeline reimports a texture and that reloads scripts. The
    ///         pending request is held in <c>SessionState</c>, which outlives the reload, and a fresh
    ///         <c>EditorApplication.update</c> subscription is taken in the new domain.
    ///     </para>
    ///     <para>
    ///         IDEMPOTENT. Every stage is a rebuild from measured data, so a duplicated request does the same thing
    ///         twice rather than producing two of anything.
    ///     </para>
    /// </remarks>
    [InitializeOnLoad]
    public static class CharacterCreatorPipeline
    {
        private const string PendingKey = "Zombera.CcPipeline.Pending";

        private const string StatusPath = "artifacts/character-creator/pipeline-status.txt";

        private static readonly List<string> Log = new List<string>();

        private static bool _subscribed;

        private static bool _running;

        static CharacterCreatorPipeline()
        {
            // A reload wipes the static subscription but not SessionState, so re-attach if work was in flight.
            if (SessionState.GetBool(PendingKey, false)) Subscribe();
        }

        [MenuItem("Tools/Character Creator/Run Pipeline")]
        public static void Enqueue()
        {
            SessionState.SetBool(PendingKey, true);
            WriteStatus("queued");
            Subscribe();
            Debug.Log("[CharacterCreatorPipeline] Queued. Result: " + StatusPath);
        }

        private static void Subscribe()
        {
            if (_subscribed) return;

            EditorApplication.update += Tick;
            _subscribed = true;
        }

        private static void Unsubscribe()
        {
            if (!_subscribed) return;

            EditorApplication.update -= Tick;
            _subscribed = false;
        }

        private static void Tick()
        {
            // One stage per editor update, so the editor keeps breathing and a long stage cannot look like a hang.
            if (_running) return;
            if (!SessionState.GetBool(PendingKey, false))
            {
                Unsubscribe();
                return;
            }

            _running = true;
            try
            {
                Run();
            }
            catch (Exception e)
            {
                Log.Add("EXCEPTION: " + e);
                WriteStatus("failed");
            }
            finally
            {
                _running = false;
                SessionState.SetBool(PendingKey, false);
                Unsubscribe();
            }
        }

        private static void Run()
        {
            Log.Clear();
            var watch = Stopwatch.StartNew();

            CharacterCreatorAtlas.Invalidate();

            // DIRECT SLICE, NOT THE ASSET-DATABASE ONE. Slice() reaches the sheet via File.Exists on an "Assets/..."
            // path, which resolves through the import database rather than the filesystem - so a sheet that has been
            // replaced but not yet re-imported reads as missing, the method returns before writing anything, and the
            // PREVIOUS rects file survives. Every reader downstream then agrees with stale geometry, including the
            // diagnostics. SliceDirect reads the PNG bytes itself and owns the whole sequence.
            Step("slice", CharacterCreatorAtlasSlicer.SliceDirect);

            // Named from an explicit table rather than inferred from position, so a re-export fails loudly instead of
            // silently handing the wrong art to a control.
            Step("name", CharacterCreatorIconTable.Apply);

            // Individual files come out of the sliced atlas before anything references them: every sprite lookup in
            // this UI is a path lookup, and a tile inside a texture has no path.
            Step("icons", CharacterCreatorIconExtractor.Extract);

            // AFTER THE ICONS, BECAUSE IT OVERWRITES TWO OF THEM. The second sheet's cards replace Card_* in the same
            // folder the first sheet writes to, so the order decides which art the rail ends up with. This one wins.
            Step("cards", CharacterCreatorCardExtractor.Extract);

            // ALSO FROM THE SECOND SHEET, AND AFTER THE ICONS FOR THE SAME REASON. The row entries it writes -
            // Row_<Category>_Labeled, an icon square composed with its word pill - are new names, so nothing is
            // overwritten; running it here keeps every cut of the second sheet in one place.
            Step("rowsheet", CharacterCreatorRowArtExtractor.Extract);

            // ALSO FROM THE SECOND SHEET, AND INDEPENDENT OF THE ROW ENTRIES. The portraits it cuts are the icons the
            // Hair and Beard rows offer as pressable buttons, where those rows used to step through options with a
            // pair of arrows and no picture of what was coming.
            Step("options", CharacterCreatorOptionIconExtractor.Extract);

            // THE STYLES THEMSELVES, NOT JUST THEIR PICTURES. The catalog's wardrobe options are what the Hair and
            // Beard rows can offer, and the runtime cannot reach the UMA library to discover them - so the list is
            // collected here, from the recipes' own names, which is also what SetSlot resolves at runtime.
            Step("wardrobe", CharacterWardrobeOptionCollector.Collect);

            // The scrollbar is its own file rather than an atlas tile, so it is cut on its own. It writes into the
            // same Panels folder, and the builder binds its two sprites further down.
            Step("scrollbar", CharacterCreatorScrollBarExtractor.Extract);

            // Import settings first: the layout builder assigns the backdrop sprite, and before this runs the asset is
            // a Multiple-mode texture with no sprites at all, so there is nothing to assign.
            Step("backdrop", CharacterCreatorBackground.Apply);

            Step("layout", CharacterCreatorUiLayoutBuilder.Apply);

            // What the builder just authored, recorded before anything else touches the panel. The runtime build is
            // the pass that has repeatedly painted over it, and this is the only point at which the two can be
            // compared.
            Step("snapshot", CharacterCreatorDriftCheck.Snapshot);

            Step("rows", ApplyRuntimeBuild);

            Step("capture", () =>
            {
                CharacterCreatorReferenceOverlay.Hide();

                // THE PREVIEW IS REDRAWN HERE, NOT WHERE THE LIGHTING IS SET. A camera with a target texture does not
                // re-render just because its lights changed, and in edit mode nothing else draws one - so the render
                // texture holds whatever was in it when the avatar was last rebuilt. Rendering it during the runtime
                // pass is too early: the rebuild that follows puts a fresh avatar in front of the camera and leaves the
                // texture stale again. The last moment before the shutter is the only one that is reliably after
                // everything else.
                Zombera.UI.Menus.CharacterCreation.CharacterCreatorPreviewLighting.RenderPreviews();

                Canvas.ForceUpdateCanvases();
                CharacterCreatorSnapshot.Capture();
            });

            Step("measure", CharacterCreatorLayoutProbe.Run);

            // LAST, SO A FAILURE DOES NOT COST THE EVIDENCE. The capture and the geometry probe are the two things
            // worth having when this fires, and both are already on disk by now.
            Step("drift", CharacterCreatorDriftCheck.Verify);

            Log.Add("elapsed " + watch.ElapsedMilliseconds + " ms");
            WriteStatus("ok");
        }

        /// <summary>
        ///     Re-runs the runtime's own UI build on the scene's panel, then finishes its row layout.
        /// </summary>
        /// <remarks>
        ///     WITHOUT THIS THE CAPTURE IS OF THE PREVIOUS BUILD. The panel in the scene was assembled by the
        ///     controller when the scene was loaded, so it carries whatever the code did at that moment - and the
        ///     layout builder that ran a moment ago cannot fix that, because it only restyles the prefab and then
        ///     deliberately reverts the scene's copy of it. A captured composition would therefore keep showing the
        ///     old rows no matter how correct the prefab had become, which is exactly how a finished fix looks broken.
        ///     <para>
        ///         The rows also need their columns placed AFTER that build, on rows that have been through a layout:
        ///         the build creates the rows and sizes them in the same pass, and a row that has never been laid out
        ///         has no width to take a fraction of. The controller leaves a pass behind to do it on the next frame;
        ///         this drives that pass now so the capture and the measurement both see the settled state.
        ///     </para>
        /// </remarks>
        private static void ApplyRuntimeBuild()
        {
            var panel = GameObject.Find("CharacterCreatorPanel");
            if (panel == null)
            {
                Debug.LogWarning("[CharacterCreatorPipeline] CharacterCreatorPanel not found in the open scene.");
                return;
            }

            // The panel is normally off in the scene and an inactive hierarchy gets no layout at all, so it is
            // switched on here rather than at the capture - the rows have to be measurable before they are placed.
            if (!panel.activeSelf)
            {
                panel.SetActive(true);
                Log.Add("activated CharacterCreatorPanel for the build");
            }

            var controller = panel
                .GetComponent<Zombera.UI.Menus.CharacterCreation.CharacterCreatorCustomizationController>();
            if (controller == null)
            {
                Debug.LogWarning("[CharacterCreatorPipeline] CharacterCreatorPanel has no customization controller.");
                return;
            }

            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)panel.transform);

            // THE PAGE CONTROLLER'S PRESENTATION, WHICH EDIT MODE OTHERWISE SKIPS. It runs from Show(), so nothing
            // else here would ever fire it - and a capture of a panel that has not been through it is not a picture
            // of what the game draws. It goes first, matching the order a real load uses: the page chrome is styled,
            // then the customization controller rebuilds the tab content inside it.
            var presenter = panel.GetComponent<Zombera.UI.Menus.CharacterCreatorController>();
            if (presenter != null) presenter.ApplyGameLikePresentationForEditor();

            controller.BuildOrRefreshEditorUi();
            var passes = Zombera.UI.Menus.CharacterCreation.CharacterCreatorBodyRowLayoutPass
                .ApplyPending(panel.transform);

            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)panel.transform);

            Log.Add("runtime UI rebuilt; " + passes + " row layout pass(es) applied");
        }

        private static void Step(string name, Action action)
        {
            var watch = Stopwatch.StartNew();
            try
            {
                action();
                Log.Add(name + ": ok (" + watch.ElapsedMilliseconds + " ms)");
            }
            catch (Exception e)
            {
                Log.Add(name + ": FAILED (" + watch.ElapsedMilliseconds + " ms) - " + e.Message);
                throw;
            }
        }

        /// <summary>
        ///     Writes the outcome where a local file read can pick it up, so no MCP call is needed to see it.
        /// </summary>
        /// <remarks>
        ///     The sub-sprite count is included deliberately: it is the one number that distinguishes "the pipeline
        ///     ran" from "the pipeline ran and the atlas is actually sliced", which are different failure modes and
        ///     look identical from the console.
        /// </remarks>
        private static void WriteStatus(string state)
        {
            var sb = new StringBuilder();
            sb.AppendLine("state=" + state);
            sb.AppendLine("when=" + DateTime.Now.ToString("HH:mm:ss"));

            var sprites = 0;
            foreach (var a in AssetDatabase.LoadAllAssetsAtPath(CharacterCreatorAtlas.Path))
                if (a is Sprite) sprites++;

            sb.AppendLine("subSprites=" + sprites);
            foreach (var line in Log) sb.AppendLine(line);

            var dir = Path.GetDirectoryName(StatusPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(StatusPath, sb.ToString());
        }
    }
}
