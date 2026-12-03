// Arrange delegate seating around a central aisle and bowling lanes along the measured long axis.
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotInteriorDresser
    {
        private static int FitChamber(CivicProgram p, CutawayRoomInfo r, PlaceCivicAt at, Vector3 size)
        {
            var across = Mathf.Min(4.1f,r.Width*.30f);
            int count = 0;
            for (int side=-1; side<=1; side+=2)
            for (int row=-1; row<=1; row++)
            {
                float x = r.CenterX+side*across, z=r.CenterZ+row*(size.X+.65f);
                if (at(p.Primary,size,x,z,90f*side)) count++;
            }
            for (int side = -1; side <= 1; side+=2)
                if (at(p.Primary,size,r.CenterX+side*(size.X*.5f+.16f),r.CenterZ-r.Depth*.32f,180f)) count++;
            return count;
        }

        private static int FitBowlingHall(CivicProgram p,CutawayRoomInfo r,PlaceCivicAt at,Vector3 size)
        {
            var alongX = r.Width >= r.Depth;
            float span = alongX ? r.Width : r.Depth, across = alongX ? r.Depth : r.Width;
            if (span < size.Z+.60f) return 0;
            const float pitch = 1.78f;
            int slots = Mathf.Min(12,Mathf.FloorToInt((across-1.2f)/pitch));
            int count=0;
            for (int i=0;i<slots && count<8;i++)
            {
                var side=(i-(slots-1)*.5f)*pitch;
                float x = r.CenterX+(alongX ? 0f : side), z = r.CenterZ+(alongX ? side : 0f);
                float yaw=alongX ? 90f : 0f;
                if (at(p.Primary,size,x,z,yaw)) count++;
            }
            return count;
        }
    }
}
