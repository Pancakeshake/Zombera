// Keeps the four original corners around every tidal crossing; shares the retained vertices across adjacent cells.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    internal sealed partial class GodotFarTerrainCoast
    {
        private int[] _faces, _faceOffsets;

        private void CompactCells(TerrainTileCpu tile)
        {
            var vertices = new List<Vector3>(tile.Verts); var normals = new List<Vector3>(tile.Normals);
            var shared = new Dictionary<int,int>();
            var faces = new List<int>(_cellCount*64);
            _faceOffsets = new int[_cellCount+1];
            int cell = 0;
            for (int i = 0; i < _starts.Length; i++)
            {
                int start = _starts[i];
                if (start == 0) continue;
                int x = i%_width, z = i/_width;
                _faceOffsets[cell] = faces.Count;
                _starts[i] = ++cell;
                var rows = RetainedRows(start);
                int Vertex(int dx, int dz)
                {
                    int gx = x*Divisions+dx, gz = z*Divisions+dz;
                    if (gx%Divisions == 0 && gz%Divisions == 0) return gz/Divisions*(_width+1)+gx/Divisions;
                    int key = gz*(_width*Divisions+1)+gx;
                    if (shared.TryGetValue(key,out int index)) return index;
                    index = vertices.Count; shared.Add(key,index);
                    int k = start+dz*Side+dx;
                    vertices.Add(Vertices[k]); normals.Add(Normals[k]);
                    return index;
                }
                for (int row = 0; row < Divisions; row++) JoinRows(faces,rows[row],rows[row+1],row,Vertex);
            }
            _faceOffsets[cell] = faces.Count;
            _faces = faces.ToArray(); Vertices = vertices.ToArray(); Normals = normals.ToArray();
        }

        private int[] RetainedRows(int start)
        {
            const int all = (1<<Side)-1, ends = 1|(1<<Divisions);
            int[] rows = [all,ends,ends,ends,all];
            for (int z = 0; z < Divisions; z++)
            for (int x = 0; x < Divisions; x++)
            {
                int i = start+z*Side+x;
                bool dry = Vertices[i].Y > 0f;
                if (dry == (Vertices[i+1].Y > 0f) && dry == (Vertices[i+Side].Y > 0f) && dry == (Vertices[i+Side+1].Y > 0f)) continue;
                rows[z] |= 3<<x; rows[z+1] |= 3<<x;
            }
            for (int z = 1; z < Divisions; z++) KeepRowProfile(start+z*Side,ref rows[z]);
            return rows;
        }

        private void KeepRowProfile(int start, ref int kept)
        {
            for (int x = 0; x < Divisions;)
            {
                int next = Next(kept,x);
                int split = -1; float maxError = 0.18f;
                for (int k = x+1; k < next; k++)
                {
                    float t = (k-x)/(float)(next-x);
                    float error = MathF.Abs(Vertices[start+k].Y - Mathf.Lerp(Vertices[start+x].Y,Vertices[start+next].Y,t));
                    if (error > maxError) { maxError = error; split = k; }
                }
                if (split < 0) x = next;
                else kept |= 1<<split;
            }
        }

        private static int Next(int mask, int x)
        {
            do { x++; } while (x < Side && (mask & (1<<x)) == 0);
            return x;
        }

        private static void JoinRows(List<int> faces, int upper, int lower, int z, Func<int,int,int> vertex)
        {
            int a = 0, b = 0;
            while (a < Divisions || b < Divisions)
            {
                int an = Next(upper,a), bn = Next(lower,b);
                faces.Add(vertex(a,z));
                if (an <= bn)
                {
                    faces.Add(vertex(an,z)); faces.Add(vertex(b,z+1));
                    a = an;
                }
                else
                {
                    faces.Add(vertex(bn,z+1)); faces.Add(vertex(b,z+1));
                    b = bn;
                }
            }
        }

        internal int[] RefineIndices(int[] source)
        {
            int stride = _width+1, cursor = 0;
            var result = new int[source.Length + _faces.Length - _cellCount*6];
            for (int i = 0; i < source.Length; i += 3)
            {
                int a = source[i], b = source[i+1], c = source[i+2];
                if (b == a+1 && c == a+stride && Refined(a%stride,a/stride))
                {
                    int cell = _starts[a/stride*_width+a%stride]-1;
                    int count = _faceOffsets[cell+1]-_faceOffsets[cell];
                    Array.Copy(_faces,_faceOffsets[cell],result,cursor,count); cursor += count;
                    continue;
                }
                if (b == a+stride && c == a+stride-1 && Refined(a%stride-1,a/stride)) continue;
                result[cursor++] = a; result[cursor++] = b; result[cursor++] = c;
            }
            return result;
        }
    }
}
