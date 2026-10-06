#region

using UnityEditor;
using UnityEngine;
using Zombera.Combat;

#endregion

namespace Zombera.Editor
{
    /// <summary>
    ///     Inspector for <see cref="KatanaSheathController" /> with pose capture and preview.
    /// </summary>
    /// <remarks>
    ///     AUTHORING BY POSITIONING, NOT BY TYPING. Deriving a weapon's transform numerically has repeatedly
    ///     produced the wrong answer in this project — a blade placed against a rest T-pose, offsets that buried
    ///     a tsuka inside its scabbard, and a 10000x scale from a hierarchy that scaled twice. Positioning the
    ///     mesh by eye in the Scene view and reading the transform back has worked every time it was tried.
    ///
    ///     So this exposes exactly that workflow: drag the Blade child where it should be, then press one
    ///     button. The two Preview buttons put the blade into either pose so the other can be authored against
    ///     it, and "Apply To Prefab" writes the result back to the asset.
    /// </remarks>
    [CustomEditor(typeof(KatanaSheathController))]
    public sealed class KatanaSheathControllerEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            var controller = (KatanaSheathController)target;

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Pose Authoring", EditorStyles.boldLabel);

            var blade = controller.Blade;
            if (blade == null)
            {
                EditorGUILayout.HelpBox(
                    "No Blade child resolved. This component expects a child named 'Blade' inside the weapon prefab.",
                    MessageType.Warning);
                return;
            }

            EditorGUILayout.HelpBox(
                "Move the '" + blade.name + "' object in the Scene view, then Capture. " +
                "Use Preview to jump the blade to a pose so you can author the other one against it.",
                MessageType.Info);

            EditorGUILayout.LabelField("Blade now", Format(blade.localPosition, blade.localRotation.eulerAngles));

            EditorGUILayout.Space();
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Capture as SHEATHED", GUILayout.Height(26)))
                {
                    Undo.RecordObject(controller, "Capture sheathed pose");
                    controller.CapturePoseFromBlade(true);
                    EditorUtility.SetDirty(controller);
                }

                if (GUILayout.Button("Capture as DRAWN", GUILayout.Height(26)))
                {
                    Undo.RecordObject(controller, "Capture drawn pose");
                    controller.CapturePoseFromBlade(false);
                    EditorUtility.SetDirty(controller);
                }
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Preview SHEATHED"))
                {
                    controller.PreviewPose(true);
                    SceneView.RepaintAll();
                }

                if (GUILayout.Button("Preview DRAWN"))
                {
                    controller.PreviewPose(false);
                    SceneView.RepaintAll();
                }
            }

            EditorGUILayout.Space();

            // Writing back to the asset is a separate, explicit action: editing a prefab instance's poses
            // otherwise looks applied while the prefab on disk is unchanged, which is a trap worth avoiding.
            var isPrefabInstance = PrefabUtility.IsPartOfPrefabInstance(controller);
            using (new EditorGUI.DisabledScope(!isPrefabInstance))
            {
                if (GUILayout.Button(isPrefabInstance
                        ? "Apply Poses To Prefab"
                        : "Apply Poses To Prefab  (only works on a prefab instance)",
                    GUILayout.Height(26)))
                {
                    ApplyToPrefab(controller);
                }
            }

            if (GUILayout.Button("Log Resolved Poses"))
            {
                Debug.Log($"[KatanaSheathController] hasAuthoredPoses={controller.HasAuthoredPoses} " +
                          $"isSheathed={controller.IsSheathed}", controller);
            }
        }

        private static void ApplyToPrefab(KatanaSheathController instance)
        {
            var source = PrefabUtility.GetCorrespondingObjectFromSource(instance);
            if (source == null)
            {
                Debug.LogWarning("[KatanaSheathControllerEditor] No prefab source found to write to.", instance);
                return;
            }

            Undo.RecordObject(source, "Apply katana poses to prefab");
            source.CopyPosesFrom(instance);
            EditorUtility.SetDirty(source);
            AssetDatabase.SaveAssets();

            Debug.Log($"[KatanaSheathControllerEditor] Poses written to '{source.name}'.", source);
        }

        private static string Format(Vector3 position, Vector3 euler) =>
            "pos " + position.ToString("F5") + "    euler " + euler.ToString("F2");
    }
}
