// Picks a gutter inlet from a short reach of unobstructed kerb on the low side of its collection area.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike;

public sealed partial class GodotStreetscapeDresser
{
    private struct DrainCandidate
    {
        internal Vector3 Center,Right,Up,Forward;
        internal float PriorY,Offset;
        internal bool HasSite,HadPrior;
    }

    private readonly Dictionary<int,DrainCandidate> _roadDrainage=new();
    private int _drainInstalled,_drainLower,_drainRecovered;
    private float _drainTotalDrop;

    private void ConsiderRoadDrain(int side,float station,bool scheduled,int oldSlot,Vector3 center,Vector3 right,Vector3 up,Vector3 forward)
    {
        int sideOffset=side>0?1:0;
        var slot=2*(int)MathF.Round((station/18f-sideOffset)*.5f)+sideOffset;
        float delta=MathF.Abs(station-slot*18f);
        if(slot<0||delta>6f)return;
        _roadDrainage.TryGetValue(slot,out var best);
        if(scheduled&&oldSlot==slot){best.HadPrior=true;best.PriorY=center.Y;}
        bool clear=_residentialAccess?.Contains(new(center.X,center.Z),.55f)!=true;
        if(clear && (!best.HasSite || center.Y<best.Center.Y-.005f || (MathF.Abs(center.Y-best.Center.Y)<=.005f&&delta<best.Offset)))
        {
            best.HasSite=true;best.Offset=delta;best.Center=center;
            best.Right=right;best.Up=up;best.Forward=forward;
        }
        _roadDrainage[slot]=best;
    }

    private void FlushRoadDrains(List<Transform3D> transforms,List<Color> colors)
    {
        foreach(var site in _roadDrainage.Values)
        {
            if(!site.HasSite)continue;
            var p=site.Center;
            EmitStormDrainGrate(p.X,p.Y,p.Z,site.Right,site.Up,site.Forward,transforms,colors);
            _drainInstalled++;
            if(!site.HadPrior){_drainRecovered++;continue;}
            float drop=site.PriorY-p.Y;
            if(drop<=.01f)continue;
            _drainLower++;_drainTotalDrop+=drop;
        }
        _roadDrainage.Clear();
    }
}
