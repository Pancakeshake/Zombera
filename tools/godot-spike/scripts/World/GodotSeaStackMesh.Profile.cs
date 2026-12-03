// Deterministic joint planes, tidal abrasion and a split weathered crown, measured about the sea-level ring.
using System;
using Godot;

namespace Zombera.GodotSpike
{
    internal static partial class GodotSeaStackMesh
    {
        private sealed class RockProfile
        {
            private readonly record struct Joint(Vector2 Normal,float Foot,float Batter);
            private readonly Joint[] _joints;
            private readonly int _form;
            private readonly float _phase, _fracture, _bias, _scarp;
            private readonly Vector2 _lean, _spine;

            internal RockProfile(int seed)
            {
                var random = new Random(seed);
                float Unit() => random.NextSingle();
                _form = (int)((uint)seed%4u);
                _phase = Mathf.Tau*Unit(); _fracture = Mathf.Tau*Unit();
                _bias = 0.11f+0.23f*Unit(); _scarp = 0.16f+0.18f*Unit();
                _lean = Direction(Mathf.Tau*Unit())*(0.15f+0.22f*Unit());
                _spine = Direction(_fracture+0.4f);
                _joints = new Joint[7+random.Next(4)];
                for (int i=0;i<_joints.Length;i++)
                {
                    float angle = _phase+Mathf.Tau*(i+(Unit()-0.5f)*0.38f)/_joints.Length;
                    float batter = 0.08f+0.27f*Unit()+(_form==3 ? 0.18f : 0f);
                    _joints[i] = new(Direction(angle),0.69f+0.30f*Unit(),batter);
                }
            }

            internal Vector3[] Sample(float rx,float rz,float height,float depth,out Vector3[] crownNormals)
            {
                var points = new Vector3[Rings*Sectors+2];
                for (int s=0;s<Sectors;s++)
                {
                    float a = Mathf.Tau*s/Sectors;
                    // Joints remain coherent up the wall even where beds part at different elevations.
                    float angle = a+0.016f*MathF.Sin(3*a+_phase)+0.009f*MathF.Cos(5*a-_fracture);
                    for (int r=0;r<Rings;r++) points[r*Sectors+s] = SampleRing(r,angle,height,depth);
                }
                points[^2] = new(0,-depth,0);
                var crown = _lean + Direction(_phase)*0.11f;
                points[^1] = new(crown.X,Crown(crown)*height,crown.Y);
                crownNormals = new Vector3[points.Length];
                SetDimensions(points,crownNormals,rx,rz,height);
                return points;
            }

            private Vector3 SampleRing(int ring,float angle,float height,float depth)
            {
                var d = Direction(angle);
                float exposed = 0.5f+0.5f*MathF.Cos(angle-_phase);
                float ridge = MathF.Sin(2*angle+_fracture)+0.45f*MathF.Cos(3*angle-_phase);
                float lip = MathF.Min(1.25f,0.135f*height)*(0.82f+0.15f*ridge);
                var rim = Outline(d,angle,1f,1f);
                float rimY = height*(Crown(rim)-0.034f-0.012f*ridge);
                float y = ring switch
                {
                    0 => -depth,
                    1 => -MathF.Min(depth*0.54f,3.2f)*(1f+0.10f*ridge),
                    2 => -MathF.Min(depth*0.19f,0.78f)*(1f+0.14f*ridge),
                    WaterRing => 0f,
                    4 => lip,
                    5 => Mathf.Lerp(lip,rimY,0.16f+0.025f*ridge),
                    6 => Mathf.Lerp(lip,rimY,0.39f+0.035f*ridge),
                    7 => Mathf.Lerp(lip,rimY,0.56f+0.035f*ridge),
                    8 => Mathf.Lerp(lip,rimY,0.82f+0.022f*ridge),
                    _ => height
                };
                float t = Math.Clamp(y/height,0f,1f);
                float buttress = MathF.Pow(MathF.Max(0f,MathF.Cos(angle-_phase-1.1f)),5f);
                float abrasion = ring switch
                {
                    0 => 1.02f, 1 => 1.115f, 2 => 0.99f-0.025f*exposed,
                    WaterRing => 0.91f-0.155f*exposed, 4 => 0.98f+0.015f*exposed,
                    5 => 1.01f+0.09f*buttress, 6 => 1f+0.12f*buttress,
                    7 => 0.97f-0.10f*buttress+0.016f*ridge, _ => 1f
                };
                var p = Outline(d,angle,t,abrasion);
                if (ring >= 9)
                {
                    var center = _lean+Direction(_phase)*0.11f;
                    float factor = ring == 9 ? 1f : 0.92f-(ring-10)*0.106f;
                    p = center.Lerp(rim,factor);
                    y = ring == 9 ? rimY : height*Crown(p);
                }
                return new(p.X,y,p.Y);
            }

            private Vector2 Outline(Vector2 direction,float angle,float t,float abrasion)
            {
                float scar = MathF.Pow(MathF.Max(0f,MathF.Cos(angle-_fracture)),9f);
                float radius = JointRadius(direction,t)-scar*_scarp*Mathf.SmoothStep(0.20f,0.72f,t);
                return direction*(MathF.Max(0.14f,radius)*abrasion)+_lean*t;
            }

            private float JointRadius(Vector2 d,float t)
            {
                float radius = float.PositiveInfinity;
                foreach (var j in _joints)
                {
                    float facing = d.Dot(j.Normal);
                    if (facing > 0f) radius = MathF.Min(radius,(j.Foot-j.Batter*t)/facing);
                }
                return radius;
            }

            private float Crown(Vector2 p)
            {
                var q = p-_lean;
                float along = q.Dot(_spine), across = q.Cross(_spine);
                float joint = across+0.22f*along;
                float lowerBed = Mathf.SmoothStep(_bias-0.10f,_bias+0.06f,joint);
                float brokenCrown = _form switch
                {
                    0 => 0.30f*Mathf.SmoothStep(-0.25f,0.42f,along)+0.08f*lowerBed,
                    1 => 0.29f*(1f-Mathf.SmoothStep(0.04f,0.28f,MathF.Abs(joint-_bias+0.10f))),
                    2 => 0.18f*lowerBed+0.085f*Mathf.SmoothStep(-0.25f,0.45f,-along),
                    _ => 0.21f*Mathf.SmoothStep(-0.25f,0.47f,joint)
                };
                return 0.97f+0.080f*along-0.065f*MathF.Abs(across+0.08f)-brokenCrown+0.018f*MathF.Sin(3.4f*along+_phase);
            }

            private void SetDimensions(Vector3[] points,Vector3[] crownNormals,float rx,float rz,float height)
            {
                float peak = 0f, x = 1f, z = 1f;
                foreach (var p in points)
                {
                    peak = MathF.Max(peak,p.Y); x = MathF.Max(x,MathF.Abs(p.X)/1.14f); z = MathF.Max(z,MathF.Abs(p.Z)/1.14f);
                }
                for (int i=0;i<points.Length;i++)
                {
                    var p = points[i];
                    if (i >= 10*Sectors && i != points.Length-2)
                    {
                        var q = new Vector2(p.X,p.Z);
                        const float step = 0.003f;
                        float dx = (Crown(q+Vector2.Right*step)-Crown(q-Vector2.Right*step))/(2f*step);
                        float dz = (Crown(q+Vector2.Down*step)-Crown(q-Vector2.Down*step))/(2f*step);
                        float vertical = height*height/peak;
                        crownNormals[i] = new Vector3(-dx*vertical*x/rx,1f,-dz*vertical*z/rz).Normalized();
                    }
                    points[i] = new(p.X*rx/x,p.Y>0f ? p.Y*(height/peak) : p.Y,p.Z*rz/z);
                }
            }

            private static Vector2 Direction(float angle) => new(MathF.Cos(angle),MathF.Sin(angle));
        }
    }
}
