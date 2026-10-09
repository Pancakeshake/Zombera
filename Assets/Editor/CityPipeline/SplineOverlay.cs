#if UNITY_EDITOR
// SplineOverlay.cs
// Draws every reference spline as a bright line in the Scene View, so the built sidewalk and the
// human-drawn target can be compared by eye instead of by inference. Editor-only, writes nothing.

using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Splines;

namespace Zombera.Editor
{
    /// <summary>Draws reference splines over the bench scene.</summary>
    [InitializeOnLoad]
    public static class SplineOverlay
    {
        private const string ScenePath = CityJunctionBench.ScenePath;
        private const int SamplesPerSpline = 160;

        private static readonly Color[] Palette =
        {
            new(1f, 0.25f, 0.25f),
            new(0.25f, 1f, 0.35f),
            new(0.35f, 0.6f, 1f),
            new(1f, 0.9f, 0.2f),
            new(1f, 0.4f, 1f)
        };

        private static readonly List<Vector3> Buffer = new(512);
        private static bool _enabled;

        static SplineOverlay()
        {
            SceneView.duringSceneGui += OnSceneGui;
        }

        [MenuItem("Tools/World/Toggle Spline Overlay", priority = 82)]
        private static void Toggle()
        {
            _enabled = !_enabled;
            SceneView.RepaintAll();
            Debug.Log("[SplineOverlay] " + (_enabled ? "ON" : "OFF"));
        }

        private static void OnSceneGui(SceneView view)
        {
            if (!_enabled)
                return;

            var scene = UnityEngine.SceneManagement.SceneManager.GetSceneByPath(ScenePath);
            if (!scene.IsValid() || !scene.isLoaded)
                return;

            var index = 0;
            foreach (var root in scene.GetRootGameObjects())
                DrawRecursive(root.transform, ref index);
        }

        private static void DrawRecursive(Transform transform, ref int index)
        {
            var container = transform.GetComponent<SplineContainer>();
            if (container != null)
            {
                for (var s = 0; s < container.Splines.Count; s++)
                {
                    DrawSpline(transform, container.Splines[s], Palette[index % Palette.Length]);
                    index++;
                }
            }

            for (var i = 0; i < transform.childCount; i++)
                DrawRecursive(transform.GetChild(i), ref index);
        }

        private static void DrawSpline(Transform owner, Spline spline, Color color)
        {
            if (spline == null || spline.Count < 2)
                return;

            Buffer.Clear();
            for (var i = 0; i <= SamplesPerSpline; i++)
            {
                var t = i / (float)SamplesPerSpline;
                var local = (Vector3)spline.EvaluatePosition(t);
                var world = owner.TransformPoint(local);
                Buffer.Add(new Vector3(world.x, 0.6f, world.z));
            }

            Handles.color = color;
            Handles.DrawAAPolyLine(6f, Buffer.ToArray());
        }
    }
}
#endif
