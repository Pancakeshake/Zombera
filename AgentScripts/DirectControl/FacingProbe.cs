// Play-mode probe for direct-control camera facing: OrbitBy nudges the follow camera's target orbit yaw, Status
// reports unit-versus-camera yaw and appends the same line to the play log under artifacts/direct-control/play/.

using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using UnityEngine;
using Zombera.Characters;
using Zombera.Characters.DirectControl;

namespace AgentScripts
{
    /// <summary>
    ///     Two short <c>run_script</c> entries. <c>OrbitBy</c> writes the same private target field the middle mouse
    ///     writes and repeats it exactly as <c>HandleMiddleMouseOrbit</c> does, so the camera orbits through its
    ///     authored smoothing rather than snapping. <c>Status</c> is read-only apart from its log append.
    /// </summary>
    public static class FacingProbe
    {
        private const string OrbitFieldName = "_targetOrbitYawDegrees";
        private const string LogFolderRelative = "artifacts/direct-control/play";
        private const string LogRelative = LogFolderRelative + "/facing-log.txt";
        private const BindingFlags InstanceFlags = BindingFlags.NonPublic | BindingFlags.Instance;

        // ------------------------------------------------------------- entries

        public static string OrbitBy(float degrees)
        {
            var refusal = RequirePlayMode();
            if (refusal != null) return refusal;

            var camera = UnityEngine.Object.FindFirstObjectByType<PlayerFollowCamera>(FindObjectsInactive.Include);
            if (camera == null) return "[FAIL] no PlayerFollowCamera in the loaded scene";

            var field = typeof(PlayerFollowCamera).GetField(OrbitFieldName, InstanceFlags);
            if (field == null || field.FieldType != typeof(float))
                return $"[FAIL] field '{OrbitFieldName}' missing on PlayerFollowCamera";

            var oldValue = (float)field.GetValue(camera);
            var newValue = Mathf.Repeat(oldValue + degrees, 360f);
            field.SetValue(camera, newValue);
            return $"OrbitBy: target {F(oldValue)} -> {F(newValue)}";
        }

        public static string Status()
        {
            var line = BuildLine();
            AppendLine(line);
            return line;
        }

        // -------------------------------------------------------------- status

        private static string BuildLine()
        {
            var unit = DirectControlRegistry.Current;
            if (unit == null) return $"facing: no controlled unit t={F(Time.time)}";

            var unitYaw = unit.transform.eulerAngles.y;
            var camera = Camera.main != null ? Camera.main : UnityEngine.Object.FindFirstObjectByType<Camera>();
            if (camera == null)
                return $"facing: unit='{unit.name}' unitYaw={F(unitYaw)} camera=<none> " +
                       $"blocking={DescribeBlocking(unit)} t={F(Time.time)}";

            var cameraYaw = FlatYaw(camera.transform.forward);
            var delta = Mathf.DeltaAngle(unitYaw, cameraYaw);
            return $"facing: unit='{unit.name}' unitYaw={F(unitYaw)} cameraYaw={F(cameraYaw)} " +
                   $"delta={F(delta)} blocking={DescribeBlocking(unit)} t={F(Time.time)}";
        }

        /// <summary>Flat (XZ) heading of a forward vector in degrees, 0..360, as the orbit yaw is expressed.</summary>
        private static float FlatYaw(Vector3 forward) =>
            Mathf.Repeat(Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg, 360f);

        private static string DescribeBlocking(Unit unit)
        {
            var defense = unit.GetComponent<UnitDirectDefense>();
            if (defense == null) return "<none>";

            return defense.IsBlocking ? "True" : "False";
        }

        private static void AppendLine(string line)
        {
            try
            {
                Directory.CreateDirectory(ProjectPath(LogFolderRelative));
                File.AppendAllText(ProjectPath(LogRelative), line + Environment.NewLine);
            }
            catch (Exception exception)
            {
                Debug.LogWarning($"[FacingProbe] could not append {LogRelative}: {exception.Message}");
            }
        }

        // --------------------------------------------------------------- helpers

        private static string RequirePlayMode() => Application.isPlaying ? null : "[FAIL] not in play mode";

        private static string F(float value) => value.ToString("F2", CultureInfo.InvariantCulture);

        private static string ProjectPath(string relative)
        {
            var root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            return Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
        }
    }
}
