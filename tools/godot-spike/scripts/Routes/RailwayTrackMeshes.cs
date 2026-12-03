// Extrudes a continuous ballast shoulder and two rail sections, then instances sleepers and viaduct supports per cell.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    internal sealed partial class RailwayTrackMeshes
    {
        private const string Library = "res://assets/shared_surface_library/";
        private readonly Material _gravel = GD.Load<Material>(Library + "Ground/gravel/gravel_rail.tres");
        private readonly Material _steel = GD.Load<Material>(Library + "Metal/steel_plate/steel_plate_rail.tres");
        private readonly Mesh _timber;
        private readonly Mesh _fasteners;
        private readonly BoxMesh _concrete = new() { Size = Vector3.One,
            Material = GD.Load<Material>(Library + "Walls/concrete_wall/concrete_wall.tres") };
        private const float HalfRailCenters = (1.435f + 0.07f) * 0.5f;
        private static readonly Vector2[] Ballast = { new(-2.08f, -0.53f), new(-1.44f, 0f),
            new(1.44f, 0f), new(2.08f, -0.53f) };
        // Foot, web, and flared head. The 1.435 m gauge is measured between the inside faces of the heads.
        private static readonly Vector2[] Rail = { new(-0.072f, 0.15f), new(-0.072f, 0.17f),
            new(-0.010f, 0.19f), new(-0.010f, 0.265f), new(-0.035f, 0.277f), new(-0.035f, 0.303f),
            new(-0.025f, 0.315f), new(0.025f, 0.315f), new(0.035f, 0.303f), new(0.035f, 0.277f),
            new(0.010f, 0.265f), new(0.010f, 0.19f), new(0.072f, 0.17f), new(0.072f, 0.15f) };
        private static readonly Vector2[] BoreProfile = MakeBore(2.7f, 2.6f);
        private static readonly Vector2[] PortalProfile = MakeBore(3.25f, 3.15f);

        private static Vector2[] MakeBore(float radius, float vault)
        {
            var profile = new Vector2[15];
            profile[0] = new Vector2(radius, -0.5f);
            profile[^1] = new Vector2(-radius, -0.5f);
            for (var i = 0; i <= 12; i++)
            {
                var angle = MathF.PI * i / 12f;
                profile[i + 1] = new Vector2(radius * MathF.Cos(angle), 3.4f + vault * MathF.Sin(angle));
            }
            return profile;
        }

        internal sealed class Surface
        {
            internal readonly List<Vector3> Positions = new(), Normals = new();
            internal readonly List<Vector2> Uvs = new();
            internal readonly List<float> Tangents = new();
            internal readonly List<int> Indices = new();

            internal void Section(ReadOnlySpan<Vector2> profile, Vector3 center, Vector3 offset, Vector3 forward,
                float distance, bool join)
            {
                var previous = (profile.Length - 1) * 2;
                var width = 0f;
                for (var j = 1; j < profile.Length; j++)
                {
                    var a = center + offset * profile[j - 1].X + Vector3.Up * profile[j - 1].Y;
                    var b = center + offset * profile[j].X + Vector3.Up * profile[j].Y;
                    var tangent = (b - a).Normalized();
                    var normal = forward.Cross(tangent).Normalized();
                    var first = Positions.Count;
                    AddVertex(a, tangent, normal, width, distance);
                    width += profile[j].DistanceTo(profile[j - 1]);
                    AddVertex(b, tangent, normal, width, distance);
                    if (!join) continue;
                    Indices.Add(first - previous); Indices.Add(first - previous + 1); Indices.Add(first);
                    Indices.Add(first); Indices.Add(first - previous + 1); Indices.Add(first + 1);
                }
            }

            private void AddVertex(Vector3 p, Vector3 tangent, Vector3 normal, float u, float v)
            {
                Positions.Add(p); Normals.Add(normal); Uvs.Add(new Vector2(u, v));
                Tangents.Add(tangent.X); Tangents.Add(tangent.Y); Tangents.Add(tangent.Z); Tangents.Add(-1f);
            }

            internal void Upload(ArrayMesh mesh, Material material)
            {
                if (Indices.Count == 0) return;
                using var arrays = new Godot.Collections.Array();
                arrays.Resize((int)Mesh.ArrayType.Max);
                arrays[(int)Mesh.ArrayType.Vertex] = Positions.ToArray();
                arrays[(int)Mesh.ArrayType.Normal] = Normals.ToArray();
                arrays[(int)Mesh.ArrayType.Tangent] = Tangents.ToArray();
                arrays[(int)Mesh.ArrayType.TexUV] = Uvs.ToArray();
                arrays[(int)Mesh.ArrayType.Index] = Indices.ToArray();
                mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
                mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, material);
            }

            internal void Portal(Vector3 center, Vector3 side, Vector3 forward, bool start)
            {
                var normal = start ? -forward : forward;
                for (var i = 1; i < BoreProfile.Length; i++)
                {
                    var n = Positions.Count;
                    foreach (var uv in new[] { BoreProfile[i-1], BoreProfile[i], PortalProfile[i], PortalProfile[i-1] })
                        AddVertex(center + side * uv.X + Vector3.Up * uv.Y, side.Normalized(), normal, uv.X, uv.Y);
                    if (start) Indices.AddRange(new[] { n, n+2, n+1, n, n+3, n+2 });
                    else Indices.AddRange(new[] { n, n+1, n+2, n, n+2, n+3 });
                }
            }
        }

        internal sealed partial class Tile
        {
            internal readonly Surface Bed = new(), Left = new(), Right = new(), Lining = new();
            internal readonly List<Transform3D> Ties = new(), Supports = new();
            internal readonly Surface Panels = new();
            private readonly Vector3 _origin;
            private readonly Func<float, float, float> _ground;

            internal Tile(Vector3 origin, Func<float, float, float> ground) { _origin = origin; _ground = ground; }

            internal void Append(GodotRailway.Line line, int first, int last)
            {
                Vector3 prev = default;
                for (int i = first; i <= last; i++)
                {
                    var center = AddSection(line, i, first);
                    if (i != first) AddFurniture(line, prev, center, line.Distance[i - 1], line.Distance[i], i);
                    prev = center;
                }
                foreach (var crossing in line.Crossings)
                    if (!crossing.Overpass && crossing.Station >= line.Distance[first] && crossing.Station < line.Distance[last])
                    {
                        AddPanels(Panels, crossing, _origin, _ground);
                        AddRoadWarnings(crossing);
                    }
            }

            private Vector3 AddSection(GodotRailway.Line line, int i, int first)
            {
                var p = line.Points[i];
                var ahead = line.Points[Math.Min(i + 1, line.Points.Length - 1)] - p;
                var behind = p - line.Points[Math.Max(0, i - 1)];
                var forward = (ahead.Normalized() + behind.Normalized()).Normalized();
                if (forward.LengthSquared() < 0.1f) forward = ahead.Normalized();
                var transverse = Side(forward);
                var edge = i == 0 ? ahead : behind;
                var side = transverse / Math.Max(0.65f, Math.Abs(transverse.Dot(Side(edge))));
                var center = p - _origin;
                var before = i > 0 && line.Bore?[i - 1] == true;
                var after = i < line.Points.Length - 1 && line.Bore?[i] == true;
                if (!before && !after) center.Y = Math.Max(center.Y, _ground(p.X, p.Z) + 0.20f);
                var station = line.Distance[i];
                center.Y = GodotRailway.RoadAdjustedBed(line, station, center.Y);
                var join = i != first;
                AddBallast(line,i,center,side,forward,station,join,before||after);
                Left.Section(Rail, center - side * HalfRailCenters, side, forward, station, join);
                Right.Section(Rail, center + side * HalfRailCenters, side, forward, station, join);
                if (before || after) Lining.Section(BoreProfile, center, side, forward, station, join && before);
                if (before != after && (join || i == 0)) PortalAt(center, side, forward, after);
                return center;
            }

            private void PortalAt(Vector3 center, Vector3 side, Vector3 forward, bool start)
            {
                var mouth = center + forward * (start ? -0.6f : 0.6f);
                Lining.Portal(mouth, side, forward, start);
                // A short outer extrusion gives the ring visible depth against the hillside.
                Lining.Section(PortalProfile, mouth, side, forward, 0f, false);
                Lining.Section(PortalProfile, center, side, forward, 0.6f, true);
                Lining.Section(BoreProfile, mouth, side, forward, 0f, false);
                Lining.Section(BoreProfile, center, side, forward, 0.6f, true);
            }

            private static Vector3 Side(Vector3 forward) => new Vector3(forward.Z, 0f, -forward.X).Normalized();

            private const float MaxDryFillM = 2.30f;

            private void AddBallast(GodotRailway.Line line,int index,Vector3 center,Vector3 side,Vector3 forward,
                float station,bool join,bool bore)
            {
                if(bore || Clearance(center)>MaxDryFillM || line.Water?[index]==true || RoadReserve(line,station))
                {
                    Bed.Section(Ballast,center,side,forward,station,join);
                    return;
                }
                Span<Vector2> profile=stackalloc Vector2[4];
                profile[0]=BallastToe(center,side,-1);
                profile[1]=Ballast[1];
                profile[2]=Ballast[2];
                profile[3]=BallastToe(center,side,1);
                Bed.Section(profile,center,side,forward,station,join);
            }

            private Vector2 BallastToe(Vector3 center,Vector3 side,int sign)
            {
                const float shoulder=1.44f, pitch=0.65f;
                float previous=shoulder;
                for(int i=1;i<=9;i++)
                {
                    float at=shoulder+i*pitch;
                    var vertex=center+_origin+side*(sign*at);
                    float groundY=_ground(vertex.X,vertex.Z)-vertex.Y-0.075f;
                    if(groundY< -(at-shoulder)/1.5f && i<9){previous=at;continue;}
                    // Interpolate the intersection along the cross-slope, then sample the actual contact.
                    float x=Math.Max(shoulder+0.17f,Math.Clamp(shoulder-1.5f*groundY,previous,at));
                    vertex=center+_origin+side*(sign*x);
                    return new(sign*x,Math.Min(-0.035f,_ground(vertex.X,vertex.Z)-vertex.Y-0.075f));
                }
                return Ballast[sign<0 ? 0 : 3];
            }

            private void AddFurniture(GodotRailway.Line line, Vector3 a, Vector3 b, float start, float end, int index)
            {
                var delta = b - a;
                var direction = delta.Normalized();
                var right = Side(direction);
                var basis = new Basis(right, direction.Cross(right).Normalized(), direction);
                var span = end - start;
                for (var n = (int)Math.Ceiling(start / GodotRailway.TieSpacing); n * GodotRailway.TieSpacing < end; n++)
                {
                    var pos = a.Lerp(b, (n * GodotRailway.TieSpacing - start) / span);
                    Ties.Add(new Transform3D(basis, pos + basis.Y * 0.075f));
                }
                var mid = (a + b) * 0.5f;
                float clearance=Clearance(mid);
                bool dry=line.Water?[index]!=true && line.Water?[index-1]!=true;
                if (clearance < 0.50f || (dry && clearance<=MaxDryFillM && !RoadReserve(line,(start+end)*0.5f))) return;
                // Continuous deck underneath elevated ballast. Deep spans receive regularly spaced piers.
                Supports.Add(new Transform3D(basis.ScaledLocal(new Vector3(4.25f, 0.72f, delta.Length() + 0.06f)),
                    mid - basis.Y * 0.63f));
                const float pierPitch = 19f;
                for (var n = (int)Math.Ceiling(start / pierPitch); n * pierPitch < end; n++)
                {
                    if (RoadReserve(line, n * pierPitch)) continue;
                    var pos = a.Lerp(b, (n * pierPitch - start) / span);
                    var height = Clearance(pos);
                    if (height <= 0.6f) continue;
                    var flat = new Basis(right, Vector3.Up, right.Cross(Vector3.Up));
                    Supports.Add(new Transform3D(flat.ScaledLocal(new Vector3(2.1f, height, 1.6f)),
                        pos - Vector3.Up * (height * 0.5f + 0.63f)));
                }
            }

            private float Clearance(Vector3 p) => p.Y - _ground(p.X + _origin.X, p.Z + _origin.Z);

            private static bool RoadReserve(GodotRailway.Line line, float station)
            {
                foreach (var crossing in line.Crossings)
                    if (Math.Abs(crossing.Station - station) <= crossing.HalfSpan + 1.6f) return true;
                return false;
            }
        }

        internal void Upload(Tile geometry, Node3D tile)
        {
            var mesh = new ArrayMesh();
            geometry.Bed.Upload(mesh, _gravel);
            geometry.Left.Upload(mesh, _steel);
            geometry.Right.Upload(mesh, _steel);
            geometry.Lining.Upload(mesh, _concrete.Material);
            geometry.Panels.Upload(mesh, _concrete.Material);
            tile.AddChild(new MeshInstance3D { Name = "Track", Mesh = mesh });
            AddInstances(tile, "Sleepers", _timber, geometry.Ties, 260f);
            UploadRoadWarnings(geometry,tile);
            AddFastenings(tile,geometry.Ties);
            AddInstances(tile, "Viaduct", _concrete, geometry.Supports, 0f);
        }

        internal static bool CheckCellSeam()
        {
            var line = new GodotRailway.Line { Points = new[] { Vector3.Zero, new Vector3(0f, 0f, 3f),
                new Vector3(3f, 0f, 7f) }, Distance = new[] { 0f, 3f, 8f } };
            var first = new Tile(Vector3.Zero, (_, _) => 0f);
            var nextOrigin = new Vector3(1f, 0f, 2f);
            var next = new Tile(nextOrigin, (_, _) => 0f);
            first.Append(line, 0, 1);
            next.Append(line, 1, 2);
            var row = (Rail.Length - 1) * 2;
            for (var i = 0; i < row; i++)
                if (!first.Left.Positions[row + i].IsEqualApprox(next.Left.Positions[i] + nextOrigin)) return false;
            var expected = (int)Math.Ceiling(8f / GodotRailway.TieSpacing);
            return first.Ties.Count + next.Ties.Count == expected
                && first.Ties[^1].Origin.Z < 3f && next.Ties[0].Origin.Z + nextOrigin.Z > 3f;
        }

        private static void AddInstances(Node3D tile, string name, Mesh mesh, List<Transform3D> transforms, float range)
        {
            if (transforms.Count == 0) return;
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                Mesh = mesh, InstanceCount = transforms.Count };
            for (var i = 0; i < transforms.Count; i++) mm.SetInstanceTransform(i, transforms[i]);
            tile.AddChild(new MultiMeshInstance3D { Name = name, Multimesh = mm, VisibilityRangeEnd = range,
                VisibilityRangeEndMargin = 25f });
        }
    }
}
