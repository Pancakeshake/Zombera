// Short, deterministic watering and sowing effects attached to the selected live farm plot.
using System;
using Godot;

namespace Zombera.GodotSpike;

internal sealed class GodotFarmActionVfx
{
    private struct Cue { public Vector3 Bed; public float Age; public bool Water, Active; }
    private readonly Cue[] _cues = new Cue[6];
    private readonly Node3D[] _cans = new Node3D[6];
    private readonly Node3D _root;
    private int _next;
    private bool _hasActive;
    private readonly DrawBatch _water, _seed, _earth;
    private ArrayMesh _canMesh;
    private static readonly Vector3 CanOffset = new(-1.16f,.24f,-.12f);
    private static readonly Color DropColor = new Color("e0eeee").SrgbToLinear();
    private static readonly Color KernelBrown = new Color("b98843").SrgbToLinear();
    private static readonly Color KernelCream = new Color("ecd29b").SrgbToLinear();

    private sealed class DrawBatch
    {
        public readonly MultiMesh Mesh;
        private Aabb _bounds;
        private int _count;

        public DrawBatch(Node3D root,string name,int cap,Mesh shape,Material material)
        {
            Mesh = new MultiMesh { TransformFormat=MultiMesh.TransformFormatEnum.Transform3D, UseColors=true, InstanceCount=cap, VisibleInstanceCount=0, Mesh=shape };
            root.AddChild(new MultiMeshInstance3D { Name=name, Multimesh=Mesh, MaterialOverride=material, CastShadow=GeometryInstance3D.ShadowCastingSetting.Off });
        }

        public void Add(Vector3 pos, Basis basis, Color linearTint)
        {
            if (_count >= Mesh.InstanceCount) return;
            _bounds = _count == 0 ? new Aabb(pos,Vector3.Zero) : _bounds.Expand(pos);
            Mesh.SetInstanceTransform(_count,new Transform3D(basis,pos));
            Mesh.SetInstanceColor(_count++,linearTint);
        }

        public void Flush()
        {
            if (_count > 0) Mesh.CustomAabb = _bounds.Grow(.22f);
            Mesh.VisibleInstanceCount = _count;
            _count = 0;
        }
    }

    public GodotFarmActionVfx(Node3D root)
    {
        _root=root;
        var drop = new SphereMesh { Radius=.5f, Height=1f, RadialSegments=8, Rings=2 };
        var glass = new ShaderMaterial { Shader=GD.Load<Shader>("res://shaders/foot_contact_drop.gdshader") };
        _water = new DrawBatch(root,"FarmWaterPour",480,drop,glass);
        var matte = new StandardMaterial3D { VertexColorUseAsAlbedo=true, Roughness=.88f };
        _seed = new DrawBatch(root,"FarmSownSeeds",96,drop,matte);
        _earth = new DrawBatch(root,"FarmSowingEarth",96,GodotDebrisGeometry.BuildShard(), GD.Load<ShaderMaterial>("res://assets/vfx/earthwork_soil.tres"));
    }

    public void Start(Vector3 bed, bool water)
    {
        int slot = _next;
        _next = (_next + 1) % _cues.Length;
        _hasActive = true;
        for (int i=0; i<_cues.Length; i++)
            if (_cues[i].Active && _cues[i].Water == water && _cues[i].Bed.DistanceSquaredTo(bed)<.01f) { slot=i; break; }
        _cues[slot] = new Cue { Bed=bed, Water=water, Active=true };
        if (water) _cans[slot] ??= CreateCan(slot);
        if (_cans[slot]!=null) _cans[slot].Visible=water;
    }

    public void Tick(float dt)
    {
        if (!_hasActive) return;
        _hasActive = false;
        for (int i=0; i<_cues.Length; i++)
        {
            ref var cue=ref _cues[i];
            if (!cue.Active) continue;
            cue.Age+=dt;
            if (cue.Age>1.67f)
            {
                cue.Active=false;
                if (_cans[i]!=null) _cans[i].Visible=false;
                continue;
            }
            _hasActive = true;
            if (cue.Water) DrawWater(cue,_cans[i]); else DrawSowing(cue);
        }
        _water.Flush(); _seed.Flush(); _earth.Flush();
    }

    public void Clear()
    {
        if (!_hasActive) return;
        _hasActive = false;
        for (int i=0; i<_cues.Length; i++)
        {
            _cues[i].Active=false;
            if (_cans[i]!=null) _cans[i].Visible=false;
        }
        _water.Flush(); _seed.Flush(); _earth.Flush();
    }

    private static Transform3D CanPose(Vector3 bed,float t)
    {
        float pour = Mathf.SmoothStep(.05f,.33f,t) * (1f-Mathf.SmoothStep(.92f,1.27f,t));
        float appear = Mathf.SmoothStep(0f,.12f,t) * (1f-Mathf.SmoothStep(1.27f,1.53f,t));
        var basis = new Basis(Vector3.Back,-.48f*pour).Scaled(Vector3.One*MathF.Max(.001f,appear));
        float sweep = Mathf.SmoothStep(.24f, .95f, t);
        return new Transform3D(basis,bed+CanOffset+new Vector3(.20f*sweep,.08f*pour,.08f*sweep));
    }

    private void DrawWater(Cue cue,Node3D can)
    {
        can.Transform=CanPose(cue.Bed,cue.Age);
        for (int i=0; i<29; i++)
        {
            float launch=.21f+i*.025f;
            var pose=CanPose(cue.Bed,launch);
            var source=pose*GodotWateringCanMesh.Rose;
            float contactY=cue.Bed.Y+.093f;
            float flight=MathF.Sqrt(2f*(source.Y-contactY+.035f)/9.81f);
            float t=(cue.Age-launch)/flight;
            if (t<0f || t>1.85f) continue;
            var land=new Vector3(source.X+.34f+.003f*i,contactY,source.Z+.05f);
            for (int j=0; j<5; j++)
            {
                var outlet=pose*GodotWateringCanMesh.Perforation(j);
                DrawJet(outlet,land,i,j,t,flight);
            }
        }
    }

    private void DrawJet(Vector3 source, Vector3 land, int pulse, int strand,float t,float flight)
    {
        float angle = strand * Mathf.Tau / 5f;
        land+=new Vector3(Mathf.Cos(angle)*.055f,0,Mathf.Sin(angle)*.092f);
        if(t<=1f)
        {
            float gravity=.5f*9.81f*flight*flight;
            var here=source.Lerp(land,t)+Vector3.Up*(gravity*t*(1f-t));
            var tangent=land-source+Vector3.Up*(gravity*(1f-2f*t));
            float length=Mathf.Clamp(tangent.Length()*.026f/flight,.031f,.108f);
            var stretch=Basis.LookingAt(tangent.Normalized(),Vector3.Up).ScaledLocal(new Vector3(.011f,.011f,length));
            _water.Add(here,stretch,DropColor);
        }
        else
        {
            float a=(t-1f)*flight;
            var direction=new Vector3(Mathf.Cos(pulse+strand*2f),0,Mathf.Sin(pulse+strand*2f));
            float h=.81f*a-3.8f*a*a;
            if (h<=0f) return;
            var pos=land+direction*(.50f*a)+Vector3.Up*h;
            _water.Add(pos,Basis.Identity.Scaled(new Vector3(.016f,.026f,.016f)),DropColor);
        }
    }

    private void DrawSowing(Cue cue)
    {
        for(int i=0;i<14;i++)
        {
            float phase=Noise(i+11);
            float release=.07f+i*.045f;
            float t=(cue.Age-release)/(.31f+.08f*phase);
            if(t<0f) continue;
            var target=cue.Bed+new Vector3(-.51f+(i%7)*.17f,.11f+(i%2)*.012f,(i<7?-.14f:.18f)+(phase-.5f)*.15f);
            var src=target+new Vector3(-.15f,.39f+.10f*phase,-.11f);
            float flight=MathF.Min(t,1f);
            var pos=src.Lerp(target,flight)+Vector3.Up*(.34f*flight*(1f-flight));
            float size=.034f+.015f*phase;
            float bury=1f-Mathf.SmoothStep(1.12f,1.7f,t);
            if(bury>0f)
            {
                var turn=Basis.FromEuler(new Vector3(.35f+t*1.7f,phase*6f,.4f+t));
                var col=KernelBrown.Lerp(KernelCream,phase);
                _seed.Add(pos,turn.ScaledLocal(new Vector3(size*.74f,size*bury,size*1.42f)),col);
            }
            if(t>=1f && t<1.9f) DrawSoil(target,i,(t-1f)*.34f);
        }
    }

    private void DrawSoil(Vector3 target,int i,float age)
    {
        for(int j=0;j<3;j++)
        {
            float a=i*1.7f+j*2.1f, phase=Noise(i*3+j);
            float h=(.47f+.27f*phase)*age-2.4f*age*age;
            if(h<=0f) continue;
            var pos=target+new Vector3(Mathf.Cos(a)*age*.49f,h,Mathf.Sin(a)*age*.49f);
            var basis=Basis.FromEuler(new Vector3(a+age*4f,phase*4f,age*7f)).ScaledLocal(Vector3.One*(.025f+phase*.029f));
            _earth.Add(pos,basis,Colors.White);
        }
    }

    private static float Noise(int i) => Mathf.PosMod(Mathf.Sin(i*78.233f+1.7f)*4375.8545f,1f);

    private Node3D CreateCan(int index)
    {
        _canMesh ??= GodotWateringCanMesh.Build();
        var can=new MeshInstance3D { Name=$"FarmWateringCan{index+1}", Mesh=_canMesh, VisibilityRangeEnd=60f };
        _root.AddChild(can);
        return can;
    }
}

