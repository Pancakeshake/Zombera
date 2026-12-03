// Closed, wave-worn bedrock exposures sized to the registered shoreline platform footprints.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    internal static class GodotWeatheredShelf
    {
        private const int Segments = 37;
        private static readonly float[] RingRadius = [0.16f,0.33f,0.50f,0.66f,0.79f,0.90f,0.97f,1.0f,0.96f,0.80f];
        private static readonly float[] FlankDrop = [0,0,0,0,0,0,0.05f,0.18f,0.43f,0.88f];

        internal static ArrayMesh Build(Aabb bounds, int variant, Material material)
        {
            var points = new Vector3[2+Segments*RingRadius.Length];
            var normals = new Vector3[points.Length];
            var indices = new List<int>(Segments*RingRadius.Length*6);
            float phase = 0.68f+variant*1.86f;
            points[0] = Point(0f,0f,0f,phase,variant,bounds);
            for (int ring=0; ring<RingRadius.Length; ring++)
            {
                for (int segment=0; segment<Segments; segment++)
                {
                    float angle = Mathf.Tau*segment/Segments;
                    // Offset the inner vertices so mineral fractures do not form concentric facets.
                    angle += 0.04f*(1f-RingRadius[ring])*MathF.Sin(ring*2.23f+angle*3f+phase);
                    int i = 1+ring*Segments+segment;
                    points[i] = Point(angle,RingRadius[ring],FlankDrop[ring],phase,variant,bounds);
                }
            }
            points[^1] = new Vector3(bounds.GetCenter().X,bounds.Position.Y,bounds.GetCenter().Z);
            void Triangle(int a,int b,int c)
            {
                indices.Add(a); indices.Add(b); indices.Add(c);
                var normal = (points[c]-points[a]).Cross(points[b]-points[a]);
                normals[a]+=normal; normals[b]+=normal; normals[c]+=normal;
            }
            for (int i=0;i<Segments;i++)
            {
                int next=(i+1)%Segments;
                Triangle(0,1+i,1+next);
                for (int ring=1;ring<RingRadius.Length;ring++)
                {
                    int a=1+(ring-1)*Segments+i, b=1+(ring-1)*Segments+next;
                    Triangle(a,a+Segments,b+Segments);
                    Triangle(a,b+Segments,b);
                }
                int last=1+(RingRadius.Length-1)*Segments;
                Triangle(last+next,last+i,points.Length-1);
            }
            for (int i=0;i<normals.Length;i++) normals[i]=normals[i].Normalized();
            using var arrays=new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex]=points;
            arrays[(int)Mesh.ArrayType.Normal]=normals;
            arrays[(int)Mesh.ArrayType.Index]=indices.ToArray();
            var mesh=new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles,arrays);
            mesh.SurfaceSetMaterial(0,material);
            return mesh;
        }

        private static Vector3 Point(float angle,float radius,float drop,float phase,int variant,Aabb bounds)
        {
            float ridge=0.87f+0.10f*MathF.Sin(2f*angle+phase)+0.10f*MathF.Cos(3f*angle-phase)
                +0.075f*MathF.Sin(5f*angle+phase*0.7f)+0.035f*MathF.Cos(9f*angle-phase);
            // Joint openings notch one flank and leave the other as a long, abraded nose.
            float notch=MathF.Pow(MathF.Max(0f,MathF.Cos(angle-phase)),14f)*0.23f;
            float r=radius*(ridge-notch);
            float x=MathF.Cos(angle)*r, z=MathF.Sin(angle)*r;
            float fracture=0.105f*MathF.Tanh(11f*(x+0.28f*z-0.18f*MathF.Cos(phase)));
            float weather=0.032f*MathF.Sin(9f*x+4f*z+phase)*MathF.Sin(8f*z-2f*x);
            float height=0.58f+0.34f*(1f-radius*radius)+0.14f*x-0.07f*z+fracture+weather-drop;
            float span=0.66f+0.075f*variant;
            return new Vector3(bounds.GetCenter().X+(x+0.19f*z)*bounds.Size.X*0.5f,
                bounds.Position.Y+Mathf.Clamp(height,0f,1.0f)*bounds.Size.Y,
                bounds.GetCenter().Z+(z*span+0.14f*x*x*MathF.Sin(phase))*bounds.Size.Z*0.5f);
        }
    }
}
