// Query the same smoothed, triangulated grade before the regular tile streaming budget reaches a teleported focus.
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotTerrainAndWaterBuilder
    {
        private readonly Dictionary<Vector2I, TerrainTileCpu> _entryTiles = new();

        private float SamplePendingTile(float x, float z)
        {
            int tx = Mathf.FloorToInt(x / TileM), tz = Mathf.FloorToInt(z / TileM);
            var key = new Vector2I(tx,tz);
            if (!_entryTiles.TryGetValue(key,out var cpu))
            {
                cpu = GodotTerrainFastBuild.BuildTerrainTileCpu(_scene.Terrain,tx * TileM,tz * TileM,TileM,StepM,0f,
                    _grader.Grade,_grader.ProtectGroundShelf);
                if (_entryTiles.Count >= 64) _entryTiles.Clear();
                _entryTiles[key] = cpu;
            }
            const int side = (int)(TileM / StepM) + 1;
            float u = (x - tx * TileM) / StepM, v = (z - tz * TileM) / StepM;
            int ix = System.Math.Clamp((int)u,0,side-2), iz = System.Math.Clamp((int)v,0,side-2);
            float fx = u-ix, fz = v-iz;
            int i = iz*side+ix;
            var h=cpu.Verts;
            if (fx+fz <= 1f) return h[i].Y + fx*(h[i+1].Y-h[i].Y) + fz*(h[i+side].Y-h[i].Y);
            float top=h[i+side+1].Y;
            return top + (1f-fx)*(h[i+side].Y-top)+(1f-fz)*(h[i+1].Y-top);
        }
    }
}
