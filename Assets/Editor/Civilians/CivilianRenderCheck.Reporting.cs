#if UNITY_EDITOR
// CivilianRenderCheck.Reporting.cs
// WHERE THE PICTURES AND THE REPORT GO: the PNG writer, the file-name sanitiser and the log file.
//
// WHY IT IS A SEPARATE FILE. These are the only members that touch the disk, and they are deliberately the
// only ones that swallow an exception (a failed write must warn and return null, never abort a run that has
// already rendered). Keeping them together leaves CivilianRenderCheck.cs's body about the RENDER, which is
// what a reader is looking for, and under AGENTS.md section 2's 500 lines. Same partial class.

using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class CivilianRenderCheck
    {
        private static string WriteImage(Texture2D image, string name)
        {
            try
            {
                var dir = Path.Combine(Directory.GetCurrentDirectory(), OutputRelativeDir);
                Directory.CreateDirectory(dir);
                var path = Path.Combine(dir, "render-" + Sanitize(name) + ".png");
                File.WriteAllBytes(path, image.EncodeToPNG());
                return path;
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[CivilianRenderCheck] could not write image: " + exception.Message);
                return null;
            }
        }

        private static string Sanitize(string name)
        {
            var chars = name.ToCharArray();
            for (var i = 0; i < chars.Length; i++)
                if (!char.IsLetterOrDigit(chars[i]) && chars[i] != '-' && chars[i] != '_')
                    chars[i] = '-';
            return new string(chars);
        }

        private static string Describe(Color colour) =>
            "rgb(" + Mathf.RoundToInt(colour.r * 255f) + "," + Mathf.RoundToInt(colour.g * 255f) + "," +
            Mathf.RoundToInt(colour.b * 255f) + ")";

        private static void WriteReport(StringBuilder log)
        {
            try
            {
                var dir = Path.Combine(Directory.GetCurrentDirectory(), OutputRelativeDir);
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "render-check.txt"), log.ToString(), new UTF8Encoding(false));
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[CivilianRenderCheck] could not write report: " + exception.Message);
            }
        }
    }
}
#endif
