// Samples the sea-level contour at streamed terrain resolution and keeps those cells in every horizon LOD.
using System;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    internal sealed partial class GodotFarTerrainCoast
    {
        private const int Divisions = 4;
        private const int Side = Divisions + 1;
        private readonly int _width, _depth;
        private readonly int[] _starts, _sum;
        private int _cellCount;
        private GodotCoastalBluffs _bluffs;
        internal Vector3[] Vertices { get; private set; }
        internal Vector3[] Normals { get; private set; }

        private GodotFarTerrainCoast(int width, int depth)
        {
            _width = width; _depth = depth;
            _starts = new int[width*depth]; _sum = new int[(width+1)*(depth+1)];
        }

        internal static GodotFarTerrainCoast Build(WorldTerrainSampler terrain, TerrainTileCpu tile, int width, int depth, float step, GodotCoastalBluffs bluffs = null)
        {
            var coast = new GodotFarTerrainCoast(width, depth) { _bluffs = bluffs };
            for (int z = 0; z < depth; z++)
            for (int x = 0; x < width; x++)
            {
                bool mixed = coast.CrossesSea(terrain, tile.Verts, z*(width+1)+x, width+1, step);
                int i = z*width+x;
                if (mixed) { coast._starts[i] = tile.Verts.Length + coast._cellCount*Side*Side; coast._cellCount++; }
                int k = (z+1)*(width+1)+x+1;
                coast._sum[k] = coast._sum[k-1] + coast._sum[k-width-1] - coast._sum[k-width-2] + (mixed ? 1 : 0);
            }
            if (coast._cellCount == 0) return null;
            coast.BuildVertices(terrain, tile, step);
            coast.CompactCells(tile);
            return coast;
        }

        private bool CrossesSea(WorldTerrainSampler terrain, Vector3[] v, int i, int stride, float step)
        {
            // A crest can sit a few metres inland of the zero crossing and still define the visible ocean silhouette.
            if ((_bluffs?.Rock(v[i].X + step*0.5f,v[i].Z + step*0.5f) ?? 0f) > 0.02f) return true;
            float a = v[i].Y, b = v[i+1].Y, c = v[i+stride].Y, d = v[i+stride+1].Y;
            float low = MathF.Min(MathF.Min(a,b),MathF.Min(c,d)), high = MathF.Max(MathF.Max(a,b),MathF.Max(c,d));
            if (low <= 0 && high > 0) return true;
            // Low skerries and narrow tidal cuts can be completely missed by the four 16 m corners.
            for (int z = 0; z <= Divisions; z++)
            for (int x = 0; x <= Divisions; x++)
            {
                float xx=v[i].X+x*(step/Divisions), zz=v[i].Z+z*(step/Divisions);
                float h=CoastHeight(terrain,xx,zz);
                if ((h > 0) != (a > 0)) return true;
            }
            return false;
        }

        private float CoastHeight(WorldTerrainSampler terrain,float x,float z)
        {
            float raw = terrain.Sample(x,z);
            return _bluffs?.Horizon(x,z,raw) ?? raw;
        }

        internal bool TouchesRegion(int x, int z, int x1, int z1)
        {
            int stride = _width+1;
            return _sum[z1*stride+x1] - _sum[z*stride+x1] - _sum[z1*stride+x] + _sum[z*stride+x] > 0;
        }

        private void BuildVertices(WorldTerrainSampler terrain, TerrainTileCpu tile, float step)
        {
            Vertices = new Vector3[tile.Verts.Length + _cellCount*Side*Side];
            Normals = new Vector3[Vertices.Length];
            tile.Verts.CopyTo(Vertices, 0); tile.Normals.CopyTo(Normals, 0);
            for (int z = 0; z < _depth; z++)
            for (int x = 0; x < _width; x++)
                if (_starts[z*_width+x] > 0) SampleCell(terrain, tile, x, z, step/Divisions);
        }

        private void SampleCell(WorldTerrainSampler terrain, TerrainTileCpu tile, int x, int z, float step)
        {
            int i = z*(_width+1)+x, start = _starts[z*_width+x];
            for (int dz = 0; dz <= Divisions; dz++)
            for (int dx = 0; dx <= Divisions; dx++)
            {
                int k = start+dz*Side+dx;
                if (AlignEdge(tile, x, z, dx, dz, k)) continue;
                float wx = tile.Verts[i].X+dx*step, wz = tile.Verts[i].Z+dz*step;
                float Height(float xx, float zz) => GodotTerrainFastBuild.HorizonGrade(xx,zz,CoastHeight(terrain,xx,zz));
                Vertices[k] = new(wx, Height(wx,wz), wz);
                Normals[k] = new Vector3(Height(wx-step,wz)-Height(wx+step,wz), 2f*step, Height(wx,wz-step)-Height(wx,wz+step)).Normalized();
            }
        }

        private bool AlignEdge(TerrainTileCpu tile, int x, int z, int dx, int dz, int k)
        {
            // Unrefined neighbours and patch skirts retain their original straight edge.
            int i = z*(_width+1)+x;
            if (dx == 0 && !Refined(x-1,z)) return Align(tile, i, i+_width+1, dz, k);
            if (dx == Divisions && !Refined(x+1,z)) return Align(tile, i+1, i+_width+2, dz, k);
            if (dz == 0 && !Refined(x,z-1)) return Align(tile, i, i+1, dx, k);
            if (dz == Divisions && !Refined(x,z+1)) return Align(tile, i+_width+1, i+_width+2, dx, k);
            return false;
        }

        private bool Refined(int x, int z) =>
            (uint)x < (uint)_width && (uint)z < (uint)_depth && _starts[z*_width+x] > 0;

        private bool Align(TerrainTileCpu tile, int a, int b, int d, int k)
        {
            float t = d/(float)Divisions;
            Vertices[k] = tile.Verts[a].Lerp(tile.Verts[b],t);
            Normals[k] = tile.Normals[a].Lerp(tile.Normals[b],t).Normalized();
            return true;
        }

    }
}
