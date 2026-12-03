// Continues the open sea at wet map edges past the gameplay camera's 8.5 km far plane.
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    internal sealed partial class GodotCoastField
    {
        internal ArrayMesh BuildOceanHorizon()
        {
            var vertices = new List<Vector3>();
            var extent = new Vector2(_width, _height) * _cell;
            var expansion = (extent + Vector2.One * 19200f) / extent;
            var center = _origin + extent * 0.5f;
            void Add(int x, int z, Vector2 a, Vector2 b)
            {
                if (_pixels[(z*_width+x)*4] < 128) return;
                var p = _origin + a * _cell;
                var q = _origin + b * _cell;
                var outerP = center + (p-center) * expansion;
                var outerQ = center + (q-center) * expansion;
                Vector3 At(Vector2 v) => new(v.X,0f,v.Y);
                vertices.Add(At(p)); vertices.Add(At(outerP)); vertices.Add(At(q));
                vertices.Add(At(q)); vertices.Add(At(outerP)); vertices.Add(At(outerQ));
            }
            for (int x = 0; x < _width; x++)
            {
                Add(x,0,new(x,0),new(x+1,0));
                Add(x,_height-1,new(x+1,_height),new(x,_height));
            }
            for (int z = 0; z < _height; z++)
            {
                Add(_width-1,z,new(_width,z),new(_width,z+1));
                Add(0,z,new(0,z+1),new(0,z));
            }
            if (vertices.Count == 0) return null;
            using var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = vertices.ToArray();
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles,arrays);
            return mesh;
        }
    }
}
