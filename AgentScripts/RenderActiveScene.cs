// Render the active scene's main camera to a PNG, and report every renderer in it.
//
// Reads the scene as it stands - it does not add a camera of its own, because the point is to show the scene
// someone is about to open, not a view this script prefers. Any object whose bounds are absurd is reported,
// which is how a collapsed bind gets caught even in a scene that otherwise looks fine.
//
// Entry point: RenderActiveScene.Run
using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor.AgentScripts
{
    internal static class RenderActiveScene
    {
        private const int Width = 1800;
        private const int Height = 760;

        internal static string Run()
        {
            var log = new StringBuilder();
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (!scene.IsValid()) return "no active scene";

            var camera = Camera.main;
            if (camera == null)
            {
                foreach (var c in UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsSortMode.None))
                {
                    camera = c;
                    break;
                }
            }
            if (camera == null) return "no camera in " + scene.name;

            log.AppendLine($"scene '{scene.name}' camera '{camera.name}'");

            // A collapsed bind shows up as a renderer whose bounds are wildly out of proportion. Report the
            // ones that are, rather than every mesh - a character is ~2 m tall and ~1.5 m wide.
            int odd = 0;
            foreach (var r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                if (r is MeshRenderer) continue;
                var b = r.bounds;
                bool suspicious = b.size.y < 0.3f || b.size.y > 12f || b.size.x > 12f;
                if (!suspicious) continue;
                odd++;
                log.AppendLine($"  SUSPECT '{r.name}' bounds.size={b.size:F3} center={b.center:F3}");
            }
            log.AppendLine($"suspect renderers: {odd}");

            string projectRoot = Directory.GetParent(Application.dataPath)!.FullName;
            string outDir = Path.Combine(projectRoot, "artifacts", "lineup-render");
            Directory.CreateDirectory(outDir);

            var rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
            var prevTarget = camera.targetTexture;
            var prevAspect = camera.aspect;
            try
            {
                camera.targetTexture = rt;
                camera.aspect = (float)Width / Height;
                camera.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(Width, Height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
                tex.Apply();
                RenderTexture.active = null;
                string file = Path.Combine(outDir, "retopo-lineup.png");
                File.WriteAllBytes(file, tex.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(tex);
                log.AppendLine($"wrote {file}");
            }
            finally
            {
                camera.targetTexture = prevTarget;
                camera.aspect = prevAspect;
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);
            }
            return log.ToString();
        }
    }
}
