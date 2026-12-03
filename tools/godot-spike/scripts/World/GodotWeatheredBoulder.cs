// Round the surf-exposed corners of the registered talus blocks while retaining broad fracture planes.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    internal static class GodotWeatheredBoulder
    {
        internal static ArrayMesh Build(Mesh source, int variant)
        {
            var box=source.GetAabb();
            var shell=new Shell(box,variant);
            var coarse=source.GetFaces();
            for (int i=0; i<coarse.Length; i+=3)
            {
                var a=coarse[i]; var b=coarse[i+1]; var c=coarse[i+2];
                int va=shell.Vertex(a), vb=shell.Vertex(b), vc=shell.Vertex(c);
                int ab=shell.Vertex((a+b)*0.5f), bc=shell.Vertex((b+c)*0.5f), ca=shell.Vertex((c+a)*0.5f);
                shell.Face(va,ab,ca); shell.Face(ab,vb,bc); shell.Face(ca,bc,vc); shell.Face(ab,bc,ca);
            }
            return shell.Build(source.SurfaceGetMaterial(0));
        }

        private sealed class Shell(Aabb bounds, int variant)
        {
            private readonly Dictionary<Vector3I,int> _weld = new();
            private readonly List<Vector3> _points = new(), _normals = new(), _faceNormals = new();
            private readonly List<int> _indices = new();
            private readonly Vector3 _center=bounds.GetCenter(), _half=bounds.Size*0.5f;
            private readonly Vector3 _joint=new Vector3(MathF.Cos(variant*2.1f+0.7f),0.60f,MathF.Sin(variant*2.1f+0.7f)).Normalized();

            internal int Vertex(Vector3 source)
            {
                var key=(Vector3I)(source*2048f).Round();
                if (_weld.TryGetValue(key,out int index)) return index;
                var v=(source-_center)/_half;
                var dir=v.Normalized();
                float shoulder=MathF.Sin(dir.X*2.7f+dir.Z*1.9f+variant*2.1f)*MathF.Cos(dir.Y*3.2f-dir.Z);
                float radius=Mathf.Lerp(v.Length(),1.0f,0.61f)+0.085f*shoulder;
                float joint=dir.Dot(_joint);
                if (joint>0.65f) radius=MathF.Min(radius,(0.90f+variant*0.016f)/joint);
                var p=dir*radius;
                p.Y=MathF.Min(p.Y,0.64f+0.055f*variant+0.17f*p.X-0.12f*p.Z);
                p.Z=MathF.Min(p.Z,0.82f+0.14f*p.X+0.07f*p.Y);
                p.X+=0.105f*(p.Y*p.Y-0.35f)*MathF.Cos(variant+0.9f);
                p.Z+=0.09f*p.X*p.Y;
                index=_points.Count;
                _weld[key]=index; _points.Add(_center+p*_half); _normals.Add(Vector3.Zero);
                return index;
            }

            internal void Face(int a,int b,int c)
            {
                var n=(_points[c]-_points[a]).Cross(_points[b]-_points[a]);
                _normals[a]+=n; _normals[b]+=n; _normals[c]+=n;
                _faceNormals.Add(n.Normalized()); _indices.Add(a); _indices.Add(b); _indices.Add(c);
            }

            internal ArrayMesh Build(Material material)
            {
                var points=new Vector3[_indices.Count]; var normals=new Vector3[points.Length];
                for (int i=0; i<points.Length; i++)
                {
                    int index=_indices[i];
                    points[i]=_points[index];
                    normals[i]=_normals[index].Normalized().Lerp(_faceNormals[i/3],0.27f).Normalized();
                }
                var arrays=new Godot.Collections.Array();
                arrays.Resize((int)Mesh.ArrayType.Max);
                arrays[(int)Mesh.ArrayType.Vertex]=points; arrays[(int)Mesh.ArrayType.Normal]=normals;
                var mesh=new ArrayMesh();
                mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles,arrays);
                mesh.SurfaceSetMaterial(0,material);
                return mesh;
            }
        }
    }
}
