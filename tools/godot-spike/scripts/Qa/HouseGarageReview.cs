// Focused normal garage collision tests exercise a fitted car, closed shutter, undersized vehicle apertures and other walls.
using System;
using System.IO;
using Godot;

namespace Zombera.GodotSpike
{
    internal static class HouseGarageReview
    {
        private static bool _verified;
        internal static void CheckOnce()
        {
            if (_verified) return;
            var floor = new KitGroundFloor
            {
                Outlines = new float[][][] { new float[][] { new[] {-4f,-4f},new[] {4f,-4f},new[] {4f,4f},new[] {-4f,4f} } },
                Doors = new[] { new KitEntrance {X=0,Y=0.4f,Z=-4, Nx=0,Nz=-1,Profile="sectional",Width=3.2f,Height=2.7f} }
            };
            const float yaw=0.73f;
            var xf=new Transform3D(new Basis(Vector3.Up,yaw),new(30f,11f,-15f));
            var proxy=new EnterableBuildingProxy {Origin=xf.Origin,YawRad=yaw,WidthM=8,DepthM=8};
            if (!AuthoredBuildingPerimeter.TryFit(floor,xf,proxy)) throw new InvalidDataException("Garage fixture perimeter failed.");
            var perimeter=proxy.Perimeter;
            Vector2 At(float x,float z) { var point=xf*new Vector3(x,0,z); return new(point.X,point.Z); }
            bool Blocks(float x,float z,float width=1.90f,float height=1.5f)
            {
                if (!perimeter.TryGarageCollision(proxy,At(x,z),yaw,width*0.5f,2.05f,height,out bool blocked))
                    throw new InvalidDataException("Garage collision lost its aperture.");
                return blocked;
            }
            if (!Blocks(0,-4) || Blocks(0,-7)) throw new InvalidDataException("Closed shutter or drive approach failed.");
            proxy.Doors[0].State=EnterableDoorState.Open;
            for (int i=0;i<=9;i++)
                if (Blocks(0,-6f+i*0.6f)) throw new InvalidDataException("An open shutter blocked a fitting vehicle.");
            if (!Blocks(0,-4,3.5f) || !Blocks(0,-4,1.9f,3f) || !Blocks(0,3.2f))
                throw new InvalidDataException("Vehicle clipped the jamb, lintel or rear wall.");
            if (!perimeter.TryGarageFloor(proxy,At(0,-2),out float y) || MathF.Abs(y-11.4f)>0.002f)
                throw new InvalidDataException("Garage floor discontinuity.");
            if (perimeter.TryGarageCollision(proxy,At(7,-5),yaw,0.95f,2f,1.5f,out _))
                throw new InvalidDataException("Garage override extends beyond the bay.");
            _verified=true;
            GD.Print("[HouseEntryAccess] Garage=PASS OpenBay=True ClosedGate=True WideBodyBlocked=True TallBodyBlocked=True InteriorFloor=True");
        }
    }
}
