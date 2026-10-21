using UnityEditor;
using UnityEngine;

namespace Zombera.Editor.Characters
{
    /// <summary>
    /// Forces Unity to re-scan the project after assets were deleted on disk from outside the editor.
    /// </summary>
    /// <remarks>
    /// DELETING A FILE FROM OUTSIDE UNITY DOES NOT DELETE IT FROM THE ASSET DATABASE. The editor keeps
    /// serving the old asset until a refresh, so a "removed" material or shader can still resolve by GUID
    /// and still be assigned in a prefab - which is how a cleanup appears to have worked while the object
    /// stays in the scene. The refresh is what makes the removal real.
    /// </remarks>
    internal static class RefreshAfterVariantCleanup
    {
        public static void Apply()
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);

            // Report anything that failed to resolve, which is what a dangling reference looks like.
            var broken = 0;
            var guids = AssetDatabase.FindAssets("t:Material");
            foreach (var g in guids)
            {
                var path = AssetDatabase.GUIDToAssetPath(g);
                var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (mat == null) { broken++; Debug.LogWarning($"[cleanup] unloadable material at {path}"); }
                else if (mat.shader == null) { broken++; Debug.LogWarning($"[cleanup] {mat.name} has no shader"); }
                else if (!mat.shader.isSupported)
                { broken++; Debug.LogWarning($"[cleanup] {mat.name} shader unsupported: {mat.shader.name}"); }
            }
            Debug.Log($"[cleanup] materials scanned; problems={broken}");

            var shaderDir = "Assets/01_Game/03_Characters/Shaders";
            Debug.Log($"[cleanup] my shader still present: " +
                      $"{(AssetDatabase.LoadAssetAtPath<Shader>(shaderDir + "/ZomberaTintedCharacter.shader") != null ? "YES - PROBLEM" : "no")}");
            var mask = AssetDatabase.LoadAssetAtPath<Texture2D>(
                "Assets/01_Game/04_Zombies/Assets/Civilian Zombie/Civilian_Male_RegionMask.png");
            Debug.Log($"[cleanup] my mask still present: {(mask != null ? "YES - PROBLEM" : "no")}");

            var orig = AssetDatabase.LoadAssetAtPath<Material>(
                "Assets/01_Game/04_Zombies/Assets/Civilian Zombie/Civilian_Male_Retopo.mat");
            Debug.Log($"[cleanup] original material = " +
                      $"{(orig != null ? orig.shader.name : "MISSING - PROBLEM")}");

            Debug.Log("DONE_CLEANUP_REFRESH");
        }
    }
}
