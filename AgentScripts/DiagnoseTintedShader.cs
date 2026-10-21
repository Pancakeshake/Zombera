using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor.Characters
{
    /// <summary>
    /// Checks whether the tinted-character shader imported and compiles, and reports every compile message.
    /// </summary>
    /// <remarks>
    /// <c>Shader.Find</c> IS NOT A VALID IMPORT CHECK. It returned null for a shader that was present on
    /// disk, because it only resolves shaders already loaded into the editor - so "not found" there can
    /// mean "not imported yet" rather than "does not exist", and treating it as proof of a missing file
    /// sends you looking for a problem that is not there. Loading by path proves existence, and
    /// <c>ShaderUtil.GetShaderMessages</c> proves whether it compiles.
    /// </remarks>
    internal static class DiagnoseTintedShader
    {
        private const string ShaderPath =
            "Assets/01_Game/03_Characters/Shaders/ZomberaTintedCharacter.shader";

        public static void Report()
        {
            AssetDatabase.ImportAsset(ShaderPath, ImportAssetOptions.ForceUpdate);
            AssetDatabase.Refresh();

            var shader = AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath);
            if (shader == null)
            {
                Debug.LogError($"[shader-diag] FAILED to load a Shader at {ShaderPath} - " +
                               "the file may have a syntax error that stopped import");
                var raw = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(ShaderPath);
                Debug.LogError($"[shader-diag] raw asset at that path = " +
                               $"{(raw == null ? "null" : raw.GetType().Name)}");
                ReportAllShaderErrors();
                return;
            }

            Debug.Log($"[shader-diag] name      = {shader.name}");
            Debug.Log($"[shader-diag] supported = {shader.isSupported}");
            Debug.Log($"[shader-diag] passCount = {shader.passCount}");

            var messages = ShaderUtil.GetShaderMessages(shader);
            Debug.Log($"[shader-diag] messages  = {messages.Length}");
            foreach (var m in messages)
            {
                // The severity enum lives in an editor-internal namespace that differs between Unity
                // versions (`ShaderCompilerMessageSeverity` did not resolve here), so the severity is
                // reported as its own string rather than compared against an enum that may not exist.
                Debug.LogWarning($"[shader-diag]   severity={m.severity} platform={m.platform} " +
                                 $"line={m.line} '{m.message}'");
            }

            var found = Shader.Find("Zombera/Characters/TintedCharacter");
            Debug.Log($"[shader-diag] Shader.Find by name = {(found != null ? "resolved" : "null")}");

            ReportAllShaderErrors();
            Debug.Log("DONE_SHADER_DIAG");
        }

        private static void ReportAllShaderErrors()
        {
            var all = ShaderUtil.GetAllShaderInfo()
                .Where(i => i.hasErrors)
                .Select(i => i.name)
                .ToArray();
            Debug.Log($"[shader-diag] project shaders reporting errors: {all.Length}" +
                      (all.Length > 0 ? $" -> {string.Join(", ", all.Take(20))}" : string.Empty));
        }
    }
}
