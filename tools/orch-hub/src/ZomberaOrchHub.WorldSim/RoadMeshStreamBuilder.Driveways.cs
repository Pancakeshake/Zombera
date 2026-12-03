// Splits the existing sidewalk at a vehicle entrance and carries its footway behind a tapered dropped kerb.
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace ZomberaOrchHub.WorldSim;

public static partial class RoadMeshStreamBuilder
{
    public sealed class DrivewayFrontages
    {
        private readonly record struct Entrance(Vector2 Mouth,Vector2 Out,float HalfWidth);
        private readonly Dictionary<int,List<Entrance>> _byRoad;
        public DrivewayFrontages() => _byRoad=new();
        private DrivewayFrontages(Dictionary<int,List<Entrance>> source) => _byRoad=source;
        internal DrivewayFrontages NewWorker()=>new(_byRoad);
        private readonly List<Entrance> _active=new();
        internal readonly List<float> Cuts=new();
        public void Add(int road, float x, float z,float outX,float outZ,float halfWidth)
        {
            if(!_byRoad.TryGetValue(road,out var list))_byRoad[road]=list=new();
            list.Add(new(new(x,z),new(outX,outZ),halfWidth));
        }

        internal bool Split(int road,Vector2 p0,Vector2 p1,float ta,float tb)
        {
            if(!_byRoad.TryGetValue(road,out var entrances))return false;
            Cuts.Clear();_active.Clear();
            foreach(var entrance in entrances)SplitAt(entrance,p0,p1,ta,tb);
            if(_active.Count==0)return false;
            Cuts.Add(ta);Cuts.Add(tb);Cuts.Sort();
            return true;
        }

        private void SplitAt(Entrance entrance,Vector2 p0,Vector2 p1,float ta,float tb)
        {
            var along=new Vector2(-entrance.Out.y,entrance.Out.x);
            float t0=Vector2.Dot(p0-entrance.Mouth,along),dt=Vector2.Dot(p1-p0,along);
            if(MathF.Abs(dt)<.001f)return;
            float near=Math.Clamp(-t0/dt,ta,tb);
            var delta=Vector2.Lerp(p0,p1,near)-entrance.Mouth;
            if(MathF.Abs(Vector2.Dot(delta,entrance.Out))>1.05f || MathF.Abs(Vector2.Dot(delta,along))>entrance.HalfWidth+.78f)return;
            _active.Add(entrance);
            AddCut((-entrance.HalfWidth-.75f-t0)/dt,ta,tb);
            AddCut((-entrance.HalfWidth-t0)/dt,ta,tb);
            AddCut((entrance.HalfWidth-t0)/dt,ta,tb);
            AddCut((entrance.HalfWidth+.75f-t0)/dt,ta,tb);
        }

        private void AddCut(float t,float a,float b){if(t>a&&t<b)Cuts.Add(t);}

        internal float Weight(Vector2 p)
        {
            float weight=0f;
            foreach(var entry in _active)
            {
                var d=p-entry.Mouth;
                float lateral=MathF.Abs(-d.x*entry.Out.y+d.y*entry.Out.x);
                weight=MathF.Max(weight,Math.Clamp(1f-(lateral-entry.HalfWidth)/.75f,0f,1f));
            }
            return weight;
        }
    }

    // ZRM1 keeps float colors losslessly. This concrete shade identifies the fitted driveway walk after decoding.
    public const float DrivewaySlabRed = .5424f;

    private static void EmitDroppedKerb(List<float> verts,bool isLeft,Vector2 p0,Vector2 p1,Vector2 c0,Vector2 c1,
        Vector2 b0,Vector2 b1,float road0,float road1,float walk0,float walk1,float wa,float wb)
    {
        float lip0=walk0+(road0+.018f-walk0)*wa,lip1=walk1+(road1+.018f-walk1)*wb;
        EmitQuad(verts,p0,road0,p0,lip0,p1,lip1,p1,road1,.342f,.334f,.319f);
        var curb=new Vector3(.45f,.44f,.42f); var slab=new Vector3(DrivewaySlabRed,.5324f,.5024f);var up=Vector3.up;
        EmitSmoothColoredOrientedQuad(verts,p0,lip0,up,curb,c0,lip0,up,curb,c1,lip1,up,curb,p1,lip1,up,curb,isLeft);
        var ramp0=Vector2.Lerp(c0,b0,.48f);var ramp1=Vector2.Lerp(c1,b1,.48f);
        EmitSmoothColoredOrientedQuad(verts,c0,lip0,up,slab,ramp0,walk0,up,slab,ramp1,walk1,up,slab,c1,lip1,up,slab,isLeft);
        EmitSmoothColoredOrientedQuad(verts,ramp0,walk0,up,slab,b0,walk0,up,slab,b1,walk1,up,slab,ramp1,walk1,up,slab,isLeft);
    }
        private static void EmitSidePiece(List<float> verts, RoadGeom g, bool isLeft, int s, int e, SideClipInfo clip,
            bool isNoParkZone, bool suppressVerge, bool emitRail, List<Vector2> edges, List<Vector2> curbs, Vector2[] bars,
            float ta, float tb, float apronA, float apronB)
        {
            var secA = LerpCrossSection(g.Sections[s], g.Sections[e], ta);
            var secB = LerpCrossSection(g.Sections[s], g.Sections[e], tb);
            var p0 = Vector2.Lerp(edges[s], edges[e], ta); var p1 = Vector2.Lerp(edges[s], edges[e], tb);
            var c0 = Vector2.Lerp(curbs[s], curbs[e], ta); var c1 = Vector2.Lerp(curbs[s], curbs[e], tb);
            var b0 = Vector2.Lerp(bars[s], bars[e], ta); var b1 = Vector2.Lerp(bars[s], bars[e], tb);
            var n0 = Vector2.Lerp(g.Normals[s], g.Normals[e], ta); var n1 = Vector2.Lerp(g.Normals[s], g.Normals[e], tb);
            var out0 = (isLeft ? -n0 : n0).normalized; var out1 = (isLeft ? -n1 : n1).normalized;
            var yE0 = isLeft ? secA.YLeft : secA.YRight; var yE1 = isLeft ? secB.YLeft : secB.YRight;
            var yS0 = isLeft ? secA.YSideL : secA.YSideR; var yS1 = isLeft ? secB.YSideL : secB.YSideR;

            if (apronA > 0.0001f || apronB > 0.0001f)
            {
                EmitDroppedKerb(verts,isLeft,p0,p1,c0,c1,b0,b1,yE0,yE1,yS0,yS1,apronA,apronB);
                return;
            }

            var (kr, kg, kb) = !g.HasSidewalk ? (0.32f, 0.31f, 0.28f)
                : isNoParkZone ? (0.80f, 0.62f, 0.17f) : (0.45f, 0.44f, 0.42f);
            EmitQuad(verts, p0, yE0, p0, yS0, p1, yS1, p1, yE1, kr * 0.76f, kg * 0.76f, kb * 0.76f);

            var d0 = g.Cum[s] + (g.Cum[e] - g.Cum[s]) * ta;
            var d1 = g.Cum[s] + (g.Cum[e] - g.Cum[s]) * tb;
            var slabShade = (((int)(0.5f * (d0 + d1) / 6.4f)) & 1) == 0 ? 1.0f : 0.945f;
            var (sr, sg, sb) = g.HasSidewalk ? (0.54f * slabShade, 0.53f * slabShade, 0.50f * slabShade) : (0.31f, 0.30f, 0.27f);
            var hasRailBar = g.HasSidewalk && emitRail && (b0 - c0).sqrMagnitude > 1.0f;
            var hasVerge = !suppressVerge && g.Road.roadClass == RoadClass.Local && (b0 - c0).sqrMagnitude >= 0.81f;
            var cIn = new Vector3(kr, kg, kb); var cOut = new Vector3(sr, sg, sb);

            if (!isNoParkZone && hasRailBar)
            {
                var w0 = b0 - out0 * GuardrailBarrierStripM; var w1 = b1 - out1 * GuardrailBarrierStripM;
                EmitSmoothColoredOrientedQuad(verts, p0, yS0, Vector3.up, cIn, w0, yS0, Vector3.up, cOut,
                    w1, yS1, Vector3.up, cOut, p1, yS1, Vector3.up, cIn, isLeft);
                var yb0 = yS0 + GuardrailBarrierLipM; var yb1 = yS1 + GuardrailBarrierLipM;
                EmitQuad(verts, w0, yS0, w0, yb0, w1, yb1, w1, yS1, 0.31f, 0.31f, 0.30f);
                EmitOrientedStripQuad(verts, w0, w1, b0, b1, yb0, yb1, isLeft, 0.38f, 0.38f, 0.37f);
            }
            else if (!isNoParkZone && !hasVerge)
            {
                EmitSmoothColoredOrientedQuad(verts, p0, yS0, Vector3.up, cIn, b0, yS0, Vector3.up, cOut,
                    b1, yS1, Vector3.up, cOut, p1, yS1, Vector3.up, cIn, isLeft);
            }
            else
            {
                EmitOrientedStripQuad(verts, p0, p1, c0, c1, yS0, yS1, isLeft, kr, kg, kb);
                var turfShade = (((int)(0.5f * (d0 + d1) / 8.0f)) & 1) == 0 ? 1.0f : 0.94f;
                EmitSingleSidewalkOrBarrier(verts, g.Road.roadClass, g.HasSidewalk, isLeft, suppressVerge, emitRail,
                    c0, c1, b0, b1, out0, out1, yS0, yS1, sr, sg, sb, 0.24f * turfShade, 0.36f * turfShade, 0.17f * turfShade);
            }

            if (e == s + 1 && !clip.AcuteFork && (clip.CapAtA || clip.CapAtB))
            {
                var segDir = (g.Pts[e] - g.Pts[s]).sqrMagnitude > 1e-4f ? (g.Pts[e] - g.Pts[s]).normalized : Vector2.right;
                if (clip.CapAtA) EmitBullnoseCurbCap(verts, p0, b0, -segDir, yE0, yS0);
                if (clip.CapAtB) EmitBullnoseCurbCap(verts, p1, b1, segDir, yE1, yS1);
            }
        }

}
