// Bind the road crossings and rail alignment to the terrain that owns their finished grades.
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class ZomberaSceneBuilder
    {
        internal GodotWorldSceneData SceneData { get; private set; }
        internal GodotRailway Railway { get; private set; }

        private GodotKitLibrary BuildTerrainAndRoutes(Node3D parent, LoadedWorldSimScene scene, GodotWorldSceneData data, ZomberaAssetPaths paths, Vector2 focus)
        {
            SceneData = data;
            data.BindToScene(scene);
            _terrain = new GodotTerrainAndWaterBuilder(parent, scene, data);
            _director?.BindRainShelter(_terrain);
            var edgeKit = System.IO.File.Exists(paths.EdgeKitIndexPath) ? new GodotKitLibrary(paths.EdgeKitIndexPath) : null;
            _terrain.LoadShoreRocks(paths.SceneJsonPath, edgeKit);
            _director?.SetGround(scene.Terrain);
            _terrain.Update(focus, buildAll: true);
            Railway?.Unmount();
            Railway = GodotRailway.Create(parent, data, scene, _terrain.SampleEntrySurface, focus);
            return edgeKit;
        }
    }
}
