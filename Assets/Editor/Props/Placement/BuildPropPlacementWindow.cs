#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     Build Prop Placement — a Zombera development tool window for dressing rooms with measured
    ///     furniture.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     FRONT DOOR: <c>Zombera ▸ Main Development Tools ▸ Build Prop Placement</c>, alongside World
    ///     Builder, Terrain Live, Item Pipeline and Modular Building Generator. It is its own tool rather
    ///     than a tab inside another one, because it is a whole workflow — stage a generated building, pick
    ///     a room, place props, save the layout — and it edits building prefabs, which none of the others
    ///     do.
    ///     </para>
    ///     <para>
    ///     Named BUILD Prop Placement for the step it belongs to: the building generator emits the rooms and
    ///     this fills them, so it reads as the step that follows the generator rather than as a separate
    ///     prop system.
    ///     </para>
    ///     <para>
    ///     THIS WINDOW OWNS NO LOGIC. It hosts <see cref="RoomPropPlacementPanel"/>, so the workbench has
    ///     exactly one implementation and cannot drift from its own menu entries.
    ///     </para>
    /// </remarks>
    public sealed class BuildPropPlacementWindow : EditorWindow
    {
        private RoomPropPlacementPanel _panel;

        [MenuItem("Tools/Zombera/Build Prop Placement", priority = -520)]
        public static void ShowWindow()
        {
            var window = GetWindow<BuildPropPlacementWindow>("Build Prop Placement");
            window.minSize = new Vector2(380f, 620f);

            // Set explicitly rather than relying on GetWindow's title argument. GetWindow returns the
            // EXISTING instance when one is already open, and in that case it does not apply the title it
            // was passed — so a window open across a rename keeps its old tab label indefinitely, and the
            // menu and the title bar disagree.
            window.titleContent = new GUIContent("Build Prop Placement");

            window.Show();
        }

        private void OnEnable()
        {
            if (_panel == null)
            {
                _panel = new RoomPropPlacementPanel();
                _panel.Load();
            }
        }

        private void OnDisable()
        {
            // Releases the tool's state but leaves the staged building alone: it lives in the Prop Studio
            // scene, which is a persistent workbench, so closing the window must not discard an arrangement
            // someone was still working on. The panel's "Clear Stage" button is the explicit way to.
            _panel?.Dispose();
            _panel = null;
        }

        private void OnGUI()
        {
            if (_panel == null)
            {
                _panel = new RoomPropPlacementPanel();
                _panel.Load();
            }

            _panel.Draw();
        }
    }
}
#endif
