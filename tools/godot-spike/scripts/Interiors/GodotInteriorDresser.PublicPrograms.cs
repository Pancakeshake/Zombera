// Fit education, medical, transport, civic, sports and plant fixtures to genuine room geometry.
using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotInteriorDresser
    {
        private string FitPublicProgram(CutawayRoomInfo room, PlaceCivicAt at, PlaceFixture wall)
        {
            foreach (var program in CivicProgram.InKit(_authoredKitId))
                if (program.Owns(room.RoomId, room.Role)) return InstallPublicProgram(program, room, at, wall);
            return null;
        }

        private string InstallPublicProgram(CivicProgram p, CutawayRoomInfo room, PlaceCivicAt at, PlaceFixture wall)
        {
            Vector3 size = _propLibrary.FittedSize(p.Primary, Vector3.Zero);
            if (size == Vector3.Zero) return null;
            int count = p.Layout switch
            {
                CivicLayout.Chamber => FitChamber(p,room,at,size),
                CivicLayout.Bowling => FitBowlingHall(p,room,at,size),
                CivicLayout.Ward => FitRows(room,at,p.Primary,size,3,2,1.1f,1.4f),
                CivicLayout.Imaging => FitScanner(p,room,at,size),
                CivicLayout.Classroom => FitClassroom(p,room,at,size),
                CivicLayout.Court => FitCourt(p,room,at,size),
                CivicLayout.Nave => FitNave(room,at,p.Primary,size),
                CivicLayout.Bikes => FitRows(room,at,p.Primary,size,4,3,1.02f,1.05f),
                CivicLayout.Presses => FitRows(room,at,p.Primary,size,2,2,1.8f,1.9f),
                CivicLayout.Tanks => FitRows(room,at,p.Primary,size,2,3,1.30f,1.20f),
                CivicLayout.Benches => FitRows(room,at,p.Primary,size,3,2,1.5f,1.40f),
                CivicLayout.Chancel => FitChancel(p,room,at,size),
                _ => 0
            };
            if (p.Layout is CivicLayout.Presses or CivicLayout.Tanks)
                count += FitPlantPerimeter(p, wall, size, count);
            if (count == 0 && wall(p.Primary,size)) count = 1;
            if (count == 0) return null;
            if (p.Layout is CivicLayout.Walls or CivicLayout.Waiting) wall(p.Primary,size,1);
            if (p.Layout is CivicLayout.Waiting or CivicLayout.Court or CivicLayout.Chancel)
                wall(p.Companion,_propLibrary.FittedSize(p.Companion,Vector3.Zero),2);
            return p.Primary;
        }

        private static int FitPlantPerimeter(CivicProgram p, PlaceFixture wall, Vector3 size, int fitted)
        {
            // A through-route may remove every central site. Offer the long wall to the press
            // line or vessels while the same door, stair and room-footprint checks are active.
            int wanted = p.Layout == CivicLayout.Tanks ? 3 : 2;
            int added = 0;
            for (int side = 0; side < 4 && fitted + added < wanted; side++)
                if (wall(p.Primary, size, side)) added++;
            return added;
        }

        private static int FitRows(CutawayRoomInfo r, PlaceCivicAt at, string key, Vector3 size, int maxCols,
            int maxRows,float gapX,float gapZ,float yaw=0f,float shiftZ=0f)
        {
            float px=size.X+gapX,pz=size.Z+gapZ;
            int cols=Mathf.Clamp(Mathf.FloorToInt((r.Width-.60f)/px),1,maxCols);
            int rows=Mathf.Clamp(Mathf.FloorToInt((r.Depth-Mathf.Abs(shiftZ)*2f-.65f)/pz),1,maxRows);
            int count=0;
            for(int i=0;i<rows;i++)
            for(int j=0;j<cols;j++)
            {
                var x=r.CenterX+(j-(cols-1)*.5f)*px;
                var z=r.CenterZ+shiftZ+(i-(rows-1)*.5f)*pz;
                if(at(key,size,x,z,yaw)) count++;
            }
            return count;
        }

        private static int FitScanner(CivicProgram p, CutawayRoomInfo r, PlaceCivicAt at, Vector3 size)
        {
            // Freestanding CT table, with staff space on its working side. Offer alternatives
            // around the existing routes to the scanner/control room before trying the wall.
            foreach (var fraction in ScannerSites)
            foreach (var yaw in FixtureAngles)
            {
                float x = r.CenterX + r.Width*fraction.X, z = r.CenterZ + r.Depth*fraction.Y;
                if (at(p.Primary,size,x,z,yaw)) return 1;
            }
            return 0;
        }

        private static readonly Vector2[] ScannerSites = {new(0,0),new(.24f,0),new(-.24f,0),
            new(.25f,.18f), new(-.25f,.18f),new(.25f,-.18f),new(-.25f,-.18f)};

        private int FitCourt(CivicProgram p, CutawayRoomInfo r, PlaceCivicAt at, Vector3 size)
        {
            var seat = _propLibrary.FittedSize(p.Seating,Vector3.Zero);
            foreach (float sign in ChairSides)
            {
                float z = r.CenterZ - sign*(r.Depth*.5f-1.1f);
                // Magistrate furniture faces local -Z. The gallery faces the magistrate.
                float yaw = sign>0f ? 180f : 0f;
                if (!FitBoard(p.Primary,size,r,at,z,yaw)) continue;
                FitRows(r,at,p.Seating,seat,2,3,1.1f,1.1f,yaw,sign*1.12f);
                return 1;
            }
            return 0;
        }

        private int FitClassroom(CivicProgram p, CutawayRoomInfo r, PlaceCivicAt at, Vector3 size)
        {
            var board = _propLibrary.FittedSize(p.Companion,Vector3.Zero);
            foreach (float sign in ChairSides)
            {
                float z = r.CenterZ - sign*(r.Depth*.5f-.62f);
                float yaw = sign>0f ? 0f : 180f;
                if (!FitBoard(p.Companion,board,r,at,z,yaw)) continue;
                return FitRows(r,at,p.Primary,size,4,3,.92f,1.0f,yaw,sign*.65f);
            }
            return 0;
        }

        private static bool FitBoard(string key,Vector3 size,CutawayRoomInfo r,PlaceCivicAt at,float z,float yaw)
        {
            if (at(key,size,r.CenterX,z,yaw)) return true;
            float offset=MathF.Min(1.6f,r.Width*.18f);
            return at(key,size,r.CenterX-offset,z,yaw) || at(key,size,r.CenterX+offset,z,yaw);
        }

        private int FitNave(CutawayRoomInfo r, PlaceCivicAt at, string key, Vector3 size)
        {
            var chancel=_activeRooms.Find(c=>c.RoomId=="l0_chancel");
            float yaw = chancel.CenterZ >= r.CenterZ ? 0f : 180f;
            float pitch=size.Z+1.02f;
            int rows=Mathf.Clamp(Mathf.FloorToInt((r.Depth-2f)/pitch),1,8);
            int count=0;
            for(int i=0;i<rows;i++)
            foreach(float sign in ChairSides)
            {
                float z=r.CenterZ+(i-(rows-1)*.5f)*pitch;
                float x=r.CenterX+sign*(.76f+size.X*.5f);
                if(at(key,size,x,z,yaw))count++;
            }
            return count;
        }

        private int FitChancel(CivicProgram p,CutawayRoomInfo r,PlaceCivicAt at,Vector3 size)
        {
            var nave=_activeRooms.Find(c=>c.RoomId=="l0_nave");
            float sign=nave.CenterZ>=r.CenterZ?1f:-1f;
            float z=r.CenterZ-sign*r.Depth*.24f;
            return FitBoard(p.Primary,size,r,at,z,sign>0f?0f:180f) ? 1 : 0;
        }
    }
}
