// Installs the house-plan + chunk and building-proxy freshness hooks for the world-build stages. Idempotent and
// silent: every domain reload re-runs this constructor and simply re-points the delegates.
//
// BuildingProxyBaker lives in Zombera.Editor, which references this assembly; a direct reference back would be a
// cycle, so the proxy hook is resolved by name and held as a delegate (the same editor-only boundary the other
// reflection bridges in this project use).

using System;
using System.Reflection;
using UnityEditor;
using Zombera.World.CityPipeline.WorldBuilder.Stages;

namespace Zombera.World.City.Editor.Interiors
{
    [InitializeOnLoad]
    internal static class HouseChunkPipelineHookBinder
    {
        private const string ProxyBakerTypeName = "Zombera.Editor.BuildingProxyBaker, Zombera.Editor";
        private const string ProxyEnsureMethodName = "EnsureProxiesFresh";

        static HouseChunkPipelineHookBinder()
        {
            HouseChunkPipelineHook.Ensure = HousePlanBaker.EnsureFresh;
            HouseChunkPipelineHook.EnsureProxies = ResolveProxyEnsure();
        }

        private static Func<string> ResolveProxyEnsure()
        {
            var type = Type.GetType(ProxyBakerTypeName, false);
            var method = type?.GetMethod(
                ProxyEnsureMethodName,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (method == null || method.ReturnType != typeof(string)) return null;

            return () => method.Invoke(null, null) as string;
        }
    }
}
