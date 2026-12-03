// Fits two cross-sloped parking elevations to all three measured sidewalk heights and both longitudinal grade limits.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike;

internal sealed partial class ResidentialStreetAccess
{
    private readonly record struct ParkingPlane(Vector2 Front,Vector2 Back);
    private readonly Dictionary<int,ParkingPlane> _parkingGrades=new();

    private ParkingPlane ParkingGradeFor(Run run,SurfaceFit fit)
    {
        float half=run.HalfWidth,length=run.Start.DistanceTo(run.Mouth);
        var depth=new Vector3(fit.At(-1).X,fit.BackDepth,fit.At(1).X);
        var seam=new Vector3(fit.At(-1).Y,fit.BackY,fit.At(1).Y)+Vector3.One*.004f;
        var approach=(Vector3.One*(length-BayLength)-depth).Max(Vector3.Zero)*.15f;
        var frontTarget=CrossProfile(run.Start+run.Along*BayLength,run);
        var backTarget=CrossProfile(run.Start,run);
        var plane=FitParkingEnds(frontTarget,backTarget,seam,approach,half);
        // A broad crest can lie between the endpoints. Raise the feasible grade plane over its highest sample.
        float lift=RequiredCrestLift(run,fit,plane);
        return lift<=.001f?plane:FitParkingEnds(frontTarget+Vector3.One*lift,backTarget+Vector3.One*lift,seam,approach,half);
    }

    private static ParkingPlane FitParkingEnds(Vector3 frontTarget,Vector3 backTarget,Vector3 seam,Vector3 approach,float half)
    {
        var front=ChooseParkingPlane(frontTarget,seam,approach,half);
        var parkingFront=new Vector3(front.X-front.Y*half,front.X,front.X+front.Y*half);
        var back=ChooseParkingPlane(backTarget,parkingFront,Vector3.One*(BayLength*.08f),half);
        return new(front,back);
    }

    private float RequiredCrestLift(Run run,SurfaceFit fit,ParkingPlane plane)
    {
        float rise=0f;
        for(int i=-2;i<=2;i++)
        {
            float lateral=i*.5f*run.HalfWidth;
            var anchor=fit.At(i*.5f);
            float length=run.Start.DistanceTo(run.Mouth)-anchor.X;
            float front=plane.Front.X+plane.Front.Y*lateral, back=plane.Back.X+plane.Back.Y*lateral;
            for(float d=0f;d<length;d+=.5f)
            {
                var p=run.Start+run.Along*d+run.Across*lateral;
                float influence=d<=BayLength?1f:(length-d)/MathF.Max(.001f,length-BayLength);
                float designed=d<=BayLength?Mathf.Lerp(back,front,d/BayLength):Mathf.Lerp(anchor.Y+.004f,front,influence);
                rise=MathF.Max(rise,(Ground(p)+.025f-designed)/MathF.Max(.15f,influence));
            }
        }
        return rise;
    }

    private Vector3 CrossProfile(Vector2 point,Run run)
    {
        var span=run.Across*run.HalfWidth;
        return new Vector3(Ground(point-span),Ground(point),Ground(point+span))+Vector3.One*.052f;
    }

    private static Vector2 ChooseParkingPlane(Vector3 target,Vector3 anchor,Vector3 maxRise,float half)
    {
        float natural=Math.Clamp((target.Z-target.X)/(2f*half),-.08f,.08f);
        float best=float.PositiveInfinity;
        Vector2 section=default;
        // The shared height at the centre must satisfy the grade envelope of both ends.
        for(int i=0;i<=17;i++)
        {
            float slope=i==0?natural:-.08f+(i-1)*.01f;
            var lateral=new Vector3(-half,0f,half)*slope;
            var low=anchor-maxRise-lateral;var high=anchor+maxRise-lateral;
            float min=MathF.Max(low.X,MathF.Max(low.Y,low.Z)),max=MathF.Min(high.X,MathF.Min(high.Y,high.Z));
            float center=min<=max?Math.Clamp(target.Y,min,max):(min+max)*.5f;
            float cost=MathF.Max(0f,min-max)*1000f+MathF.Abs(slope-natural)+.1f*MathF.Abs(center-target.Y);
            if(cost>=best)continue;
            best=cost;section=new(center,slope);
        }
        return section;
    }
}
