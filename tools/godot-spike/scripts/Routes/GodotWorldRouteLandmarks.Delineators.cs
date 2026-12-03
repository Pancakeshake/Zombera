// Passive striped portal plates and wall delineators share one metal mesh and one draw per bore.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike;

public sealed partial class GodotWorldRouteLandmarks
{
    private ShaderMaterial[] _tunnelFinishes = Array.Empty<ShaderMaterial>();
    internal void SetTunnelPower(bool powered)
    {
        foreach (var material in _tunnelFinishes) material.SetShaderParameter("grid_power",powered);
    }

    private static int LampBays(float length) => Math.Max(1,Mathf.CeilToInt(length / 14f));

    internal static List<Transform3D> LampTransforms(RoadCrossing span)
    {
        var delta=span.B-span.A;
        var along=new Vector3(delta.X,0,delta.Z).Normalized();
        var side=Vector3.Up.Cross(along);
        int bays=LampBays(delta.Length());
        var result=new List<Transform3D>(bays*2);
        for(int i=0;i<bays;i++)
        {
            var center=delta*((i+0.5f)/bays)+Vector3.Up*2.42f;
            for(int k=-1;k<=1;k+=2)
            {
                var mount=center+side*k*(span.Width*0.5f-0.065f);
                result.Add(new Transform3D(new Basis(side*0.16f,Vector3.Up*0.22f,along*0.82f),mount));
            }
        }
        return result;
    }

    private static BoxMesh TunnelGuideMesh()
    {
        var steel = GD.Load<ShaderMaterial>("res://assets/shared_surface_library/Metal/painted_metal/painted_metal.tres");
        var finish = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/route_tunnel.gdshader") };
        finish.SetShaderParameter("surface_color",steel.GetShaderParameter("albedo_map"));
        finish.SetShaderParameter("surface_normal",steel.GetShaderParameter("normal_map"));
        finish.SetShaderParameter("surface_mask",steel.GetShaderParameter("slot_mask"));
        finish.SetShaderParameter("delineator",true);
        return new BoxMesh { Size = Vector3.One, Material = finish };
    }

    internal static List<Transform3D> GuideTransforms(RoadCrossing span)
    {
        var delta = span.B - span.A;
        var axis = new Vector3(delta.X,0,delta.Z).Normalized();
        var side = Vector3.Up.Cross(axis);
        float length = span.Start.DistanceTo(span.End);
        int bays = Math.Max(1, Mathf.CeilToInt(length / 15f));
        var transforms = new List<Transform3D>((bays+1)*2);
        for (int i = 0; i <= bays; i++)
        {
            bool portal = i == 0 || i == bays;
            float t = Mathf.Lerp(0.36f/length, 1f-0.36f/length, i/(float)bays);
            float width = portal ? 0.32f : 0.17f;
            for (int k=-1;k<=1;k+=2)
            {
                var center = delta*t + side*k*(span.Width*0.5f - width*0.5f + 0.014f)
                    + Vector3.Up*(portal ? 1.12f : 0.92f);
                var basis = new Basis(side*k*width, Vector3.Up*(portal ? 1.28f : 0.24f), axis*k*0.075f);
                transforms.Add(new Transform3D(basis,center));
            }
        }
        return transforms;
    }

    private static void AddTunnelGuides(Node3D structure, RoadCrossing span, Mesh prototype)
    {
        AddBatch(structure,span,prototype,GuideTransforms(span),"TunnelDelineators");
    }

    private static void AddTunnelLamps(Node3D structure,RoadCrossing span,Mesh prototype) =>
        AddBatch(structure,span,prototype,LampTransforms(span),"TunnelBulkheadLights");

    private static void AddBatch(Node3D structure,RoadCrossing span,Mesh prototype,List<Transform3D> transforms,string name)
    {
        var batch = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = prototype,
            InstanceCount = transforms.Count };
        for (int i = 0; i < transforms.Count; i++) batch.SetInstanceTransform(i,transforms[i]);
        var node = new MultiMeshInstance3D { Name = name, Multimesh = batch,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        structure.AddChild(node);
        SetPortalDistances(node,span);
    }
}
