using System.Buffers.Binary;
using UnityEngine;
using Xunit;
using Zombera.World.Roads;
using ZomberaOrchHub.WorldSim;

namespace ZomberaOrchHub.Tests;

public class DrivewayFrontageTests
{
    [Fact]
    public void VehicleEntranceDropsOnlyItsKerbAndKeepsTheBackOfTheFootwayLevel()
    {
        var road = new RoadPolyline { id = 23, widthMeters = 8, roadClass = RoadClass.Local,
            pointsXZ = [new Vector2(16,120),new Vector2(210,120)], profileY = [0,0] };
        var scene = new LoadedWorldSimScene { Terrain = new WorldTerrainSampler(new float[64*64],64,64,4,0,0),
            Polylines=[road], Buildings=[],RoadGrid=new Dictionary<long,List<int>>{[0]=[0]} };
        var entrances = new RoadMeshStreamBuilder.DrivewayFrontages();
        entrances.Add(road.id,100,116,0,-1,1.55f);
        var original = RoadMeshStreamBuilder.BuildBinary(scene,100,120,150,out _,out _,out _);
        var ramp = RoadMeshStreamBuilder.BuildBinary(scene,100,120,150,out _,out _,out _,null,entrances);
        float roadY = TopAt(ramp,100,116.02f);
        float lip = TopAt(ramp,100,115.85f);
        float back = TopAt(ramp,100,114.60f);
        Assert.InRange(lip-roadY,.012f,.023f);
        Assert.InRange(TopAt(original,100,115.85f)-lip,.06f,.28f);
        Assert.InRange(Math.Abs(TopAt(original,100,114.60f)-back),0f,.005f);
        Assert.InRange(Math.Abs(TopAt(ramp,103,115.85f)-TopAt(original,103,115.85f)),0f,.005f);
        Assert.InRange(Math.Abs(TopAt(ramp,100,124.15f)-TopAt(original,100,124.15f)),0f,.005f);
        Assert.InRange(TopAt(ramp,101.90f,115.85f),lip+.015f,back-.010f);
    }

    private static float TopAt(byte[] mesh,float x,float z)
    {
        float top = float.NegativeInfinity;
        for(int i=16;i<mesh.Length;i+=108)
        {
            Vector3 a=Vertex(mesh,i),b=Vertex(mesh,i+36),c=Vertex(mesh,i+72);
            float ax=b.x-a.x,az=b.z-a.z,bx=c.x-a.x,bz=c.z-a.z;
            float determinant=ax*bz-az*bx;
            if(Math.Abs(determinant)<.00001f)continue;
            float u=((x-a.x)*bz-(z-a.z)*bx)/determinant;
            float v=(ax*(z-a.z)-az*(x-a.x))/determinant;
            if(u<-.0001f||v<-.0001f||u+v>1.0001f)continue;
            top=Math.Max(top,a.y+(b.y-a.y)*u+(c.y-a.y)*v);
        }
        return top;
    }

    private static Vector3 Vertex(byte[] mesh,int offset) =>
        new(BinaryPrimitives.ReadSingleLittleEndian(mesh.AsSpan(offset)),
            BinaryPrimitives.ReadSingleLittleEndian(mesh.AsSpan(offset+4)),
            BinaryPrimitives.ReadSingleLittleEndian(mesh.AsSpan(offset+8)));
}
