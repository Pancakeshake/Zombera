using UnityEditor;

namespace Zombera.Editor.Audio
{
    /// <summary>One scripted Unity-slot entry point: author content, then wire the [GameManager] prefab.</summary>
    public static class SfxSlot
    {
        [MenuItem("Zombera/Audio/Run SFX Slot")]
        public static void RunAllMenu()
        {
            RunAll();
        }

        /// <summary>Builds content and wires the prefab; returns one status line for the CLI.</summary>
        public static string RunAll()
        {
            SfxContentBuilder.Build(false);
            SfxPrefabWiring.Wire(false);
            return "SfxSlot: content build + prefab wiring complete; see artifacts/sfx/content-build.txt and artifacts/sfx/prefab-wire.txt";
        }
    }
}
