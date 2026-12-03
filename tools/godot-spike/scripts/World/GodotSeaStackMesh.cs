// A waterline-centred, metre-scale landmark. The rendered skin, wave-cut polygon and static Jolt surface share one shape.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    internal static partial class GodotSeaStackMesh
    {
        private const int Sectors = 48, Rings = 19, WaterRing = 3;
        private static readonly int[] AllRings = [0,1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18];
        private static readonly int[] MiddleRings = [0,1,2,3,4,5,6,7,8,9,10,11,13,15,17,18];
        private static readonly int[] SolidRings = [0,1,3,4,6,7,8,9,10,12,14,16,18];
        private static readonly int[] FarRings = [0,1,3,4,6,8,9,10,12,14,16,18];
        internal readonly record struct Geometry(ArrayMesh Mesh, Shape3D Collision, Vector2[] Waterline);

        internal static Material SharedBedrock() =>
            GD.Load<ShaderMaterial>("res://assets/shared_surface_library/Ground/bedrock/natural_rock.tres");

        internal static Geometry Build(int seed, float radiusX, float radiusZ, float heightAboveSea,
            float depthBelowSea, Material bedrock)
        {
            if (!float.IsFinite(radiusX) || !float.IsFinite(radiusZ) || radiusX <= 0f || radiusZ <= 0f)
                throw new ArgumentOutOfRangeException(nameof(radiusX));
            if (!float.IsFinite(heightAboveSea) || !float.IsFinite(depthBelowSea) || heightAboveSea <= 0f || depthBelowSea <= 0f)
                throw new ArgumentOutOfRangeException(nameof(heightAboveSea));
            var profile = new RockProfile(seed);
            var points = profile.Sample(radiusX,radiusZ,heightAboveSea,depthBelowSea,out var crownNormals);
            var water = new Vector2[Sectors];
            for (int i = 0; i < Sectors; i++)
            {
                var point = points[WaterRing*Sectors+i];
                water[i] = new(point.X,point.Z);
            }
            var skin = new RockSkin(points,crownNormals);
            var middle = skin.Indices(MiddleRings,2);
            var far = skin.Indices(FarRings,4);
            var scale = MathF.Max(radiusX,radiusZ);
            using var lods = new Godot.Collections.Dictionary();
            lods[MathF.Max(0.15f,scale*0.055f)] = middle;
            lods[MathF.Max(0.55f,scale*0.19f)] = far;
            var mesh = skin.Mesh(skin.Indices(AllRings,1),lods,bedrock);
            // Static triangle collision keeps the playable ledge and wave notch that a convex hull would fill.
            return new(mesh, new ConcavePolygonShape3D { Data = skin.SolidFaces(water) }, water);
        }

        private sealed class RockSkin
        {
            private readonly Vector3[] _points;
            private readonly Vector3[] _crownNormals;
            private readonly List<Vector3> _vertices = new(), _normals = new();
            private readonly List<Vector2> _uv = new();
            private readonly Dictionary<(int Point,Vector3 Normal,Vector2 Uv),int> _shared = new();
            private readonly List<int> _corners = new(6*Rings*Sectors);
            private readonly List<Vector3>[] _adjacent;
            private readonly int _top, _bottom;

            internal RockSkin(Vector3[] points,Vector3[] crownNormals)
            {
                _points = points; _crownNormals = crownNormals;
                _top = points.Length-1; _bottom = points.Length-2;
                _adjacent = new List<Vector3>[points.Length];
                for (int i = 0; i < points.Length; i++) _adjacent[i] = new(7);
                for (int ring=0; ring < Rings-1; ring++)
                for (int s=0; s < Sectors; s++) AddPanel(ring,s,false);
                for (int s=0; s<Sectors; s++) AddCaps(s,false);
                for (int ring=0; ring < Rings-1; ring++)
                for (int s=0; s<Sectors; s++) AddPanel(ring,s,true);
                for (int s=0; s<Sectors; s++) AddCaps(s,true);
            }

            // The contour runs clockwise viewed from above. Godot's clockwise faces have a reversed cross normal.
            private void AddPanel(int ring,int s,bool write)
            {
                int a = ring*Sectors+s, b=ring*Sectors+(s+1)%Sectors;
                Face(a,b,b+Sectors,write); Face(a,b+Sectors,a+Sectors,write);
            }

            private void AddCaps(int s,bool write)
            {
                int next=(s+1)%Sectors, rim=(Rings-1)*Sectors;
                Face(_bottom,next,s,write);
                Face(_top,rim+s,rim+next,write);
            }

            private void Face(int a,int b,int c,bool write)
            {
                var area = (_points[c]-_points[a]).Cross(_points[b]-_points[a]);
                if (!write)
                {
                    _adjacent[a].Add(area); _adjacent[b].Add(area); _adjacent[c].Add(area);
                    return;
                }
                var normal = area.Normalized();
                Vertex(a,normal); Vertex(b,normal); Vertex(c,normal);
            }

            private void Vertex(int i,Vector3 face)
            {
                var total = Vector3.Zero;
                foreach (var other in _adjacent[i])
                    if (face.Dot(other) >= 0.8660254f*other.Length()) total += other;
                var normal = total.LengthSquared() > 0f ? total.Normalized() : face;
                if (_crownNormals[i].Dot(face) > 0.63f) normal = _crownNormals[i];
                var p = _points[i];
                var a = face.Abs();
                Vector2 metres = a.Y > a.X && a.Y > a.Z ? new(p.X,p.Z)
                    : a.X > a.Z ? new(-MathF.Sign(face.X)*p.Z,-p.Y) : new(MathF.Sign(face.Z)*p.X,-p.Y);
                var uv = metres*0.25f;
                var key = (i,normal,uv);
                if (!_shared.TryGetValue(key,out int index))
                {
                    index = _vertices.Count;
                    _shared.Add(key,index);
                    _vertices.Add(p); _normals.Add(normal); _uv.Add(uv);
                }
                _corners.Add(index);
            }

            internal int[] Indices(int[] rings,int step)
            {
                var indices = new List<int>((rings.Length*2)*(Sectors/step)*3);
                for (int i=1; i<rings.Length; i++)
                for (int s=0; s<Sectors; s+=step)
                {
                    int last = s+step-1;
                    int a = 6*(rings[i-1]*Sectors+s);
                    int b = 6*(rings[i-1]*Sectors+last)+1;
                    int c = 6*((rings[i]-1)*Sectors+last)+2;
                    int d = 6*((rings[i]-1)*Sectors+s)+5;
                    indices.Add(a); indices.Add(b); indices.Add(c);
                    // Full-resolution faces retain each corner's own crease normal.
                    indices.Add(step == 1 ? a+3 : a); indices.Add(step == 1 ? c+2 : c); indices.Add(d);
                }
                int cap = 6*(Rings-1)*Sectors;
                for (int s=0;s<Sectors;s+=step)
                {
                    int first=cap+6*s, last=cap+6*(s+step-1);
                    indices.Add(first); indices.Add(last+1); indices.Add(first+2);
                    indices.Add(first+3); indices.Add(first+4); indices.Add(last+5);
                }
                for (int i=0;i<indices.Count;i++) indices[i]=_corners[indices[i]];
                return indices.ToArray();
            }

            internal ArrayMesh Mesh(int[] indices,Godot.Collections.Dictionary lods,Material material)
            {
                using var arrays = new Godot.Collections.Array();
                arrays.Resize((int)Godot.Mesh.ArrayType.Max);
                arrays[(int)Godot.Mesh.ArrayType.Vertex] = _vertices.ToArray();
                arrays[(int)Godot.Mesh.ArrayType.Normal] = _normals.ToArray();
                arrays[(int)Godot.Mesh.ArrayType.TexUV] = _uv.ToArray();
                arrays[(int)Godot.Mesh.ArrayType.Index] = indices;
                var mesh = new ArrayMesh();
                mesh.AddSurfaceFromArrays(Godot.Mesh.PrimitiveType.Triangles,arrays,lods:lods);
                mesh.SurfaceSetMaterial(0,material);
                return mesh;
            }

            internal Vector3[] SolidFaces(Vector2[] water)
            {
                // Horizontal rays at the ocean datum must hit a triangle interior, including on the Jolt backend.
                // The exact waterline outline continues vertically for 2 cm on either side.
                const float halfBand = 0.02f;
                var indices = Indices(SolidRings,1);
                var result = new Vector3[indices.Length+6*Sectors];
                for (int i=0;i<indices.Length;i+=3)
                {
                    int a=indices[i], b=indices[i+1], c=indices[i+2];
                    float side = _vertices[a].Y+_vertices[b].Y+_vertices[c].Y > 0f ? halfBand : -halfBand;
                    for (int k=0;k<3;k++)
                    {
                        var p = _vertices[indices[i+k]];
                        result[i+k] = p.Y == 0f ? new Vector3(p.X,side,p.Z) : p;
                    }
                }
                for (int s=0;s<Sectors;s++)
                {
                    var a=water[s]; var b=water[(s+1)%Sectors]; int k=indices.Length+6*s;
                    var lowA=new Vector3(a.X,-halfBand,a.Y); var lowB=new Vector3(b.X,-halfBand,b.Y);
                    var highA=new Vector3(a.X,halfBand,a.Y); var highB=new Vector3(b.X,halfBand,b.Y);
                    result[k]=lowA; result[k+1]=lowB; result[k+2]=highB;
                    result[k+3]=lowA; result[k+4]=highB; result[k+5]=highA;
                }
                return result;
            }
        }
    }
}
