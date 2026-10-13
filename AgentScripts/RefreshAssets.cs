using UnityEditor;

/// <summary>Forces an AssetDatabase refresh, which is what imports a file created outside Unity.</summary>
public static class RefreshAssets
{
    public static string Run()
    {
        AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);
        return "refreshed";
    }
}
