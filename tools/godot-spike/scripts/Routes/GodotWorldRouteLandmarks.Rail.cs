// Place one station beside each distinct rail junction or terminus using its track grade and tangent.
using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotWorldRouteLandmarks
    {
        private GodotRailway _authoredRailway;
        private GodotRailway _platformOwner;
        private StaticBody3D _platformBody;
        private RailwayPlatformFittings _platformFittings;

        private void AddAuthoredStations(Node3D parent, GodotRailway railway)
        {
            RailSegmentCount = railway.SegmentCount;
            if(_platformOwner!=null)_platformOwner.StationsChanged-=RefreshPlatforms;
            parent.GetNodeOrNull<Node3D>("StationPlatforms")?.Free();
            _platformBody=new StaticBody3D { Name="StationPlatforms",CollisionLayer=1,CollisionMask=0 };
            parent.AddChild(_platformBody);
            _platformFittings=new RailwayPlatformFittings();
            _platformOwner=railway;
            railway.StationsChanged+=RefreshPlatforms;
            _platformBody.TreeExiting+=()=>railway.StationsChanged-=RefreshPlatforms;
            RefreshPlatforms();
            foreach (var line in railway.Lines)
            {
                if (line.BufferFirst) AddBuffer(line.Points[line.First],line.Points[line.First+1]);
                if (line.BufferLast) AddBuffer(line.Points[line.Last],line.Points[line.Last-1]);
            }
        }

        private void RefreshPlatforms()
        {
            foreach(var child in _platformBody.GetChildren())child.Free();
            StationCount=_platformOwner.Stations.Count;
            foreach(var station in _platformOwner.Stations)
            {
                var rot=station.StructureBasis;
                AddStationCollision(_platformBody,rot,station.Position+rot.Y*.35f,new Vector3(4.2f,1.15f,24f));
                AddStationSteps(_platformBody,station,rot);
                _platformFittings.AddTo(_platformBody,station);
            }
        }

        private void AddBuffer(Vector3 end,Vector3 approach)
        {
            var rot=Basis.FromEuler(new Vector3(0,MathF.Atan2(end.X-approach.X,end.Z-approach.Z),0));
            foreach (var side in new[] {-0.75f, 0.75f})
                AddBox(rot,end+rot.X*side+Vector3.Up*0.6f,new Vector3(0.2f,1.2f,0.26f),BollardIron);
            AddBox(rot,end+Vector3.Up*1.12f,new Vector3(2.2f,0.32f,0.36f),PierTimber);
        }

        private void AddStationSteps(StaticBody3D body, GodotRailway.Station station, Basis rot)
        {
            var rise = station.Position.Y + 0.925f - station.Foot.Y;
            int count = Math.Max(1,Mathf.CeilToInt(rise/0.17f));
            float tread = 3.5f/count;
            for (int i=0;i<count;i++)
            {
                float height = rise*(i+1)/count;
                var center = station.Position + rot*new Vector3(5.6f-(i+.5f)*tread,station.Foot.Y-station.Position.Y+height*.5f-.08f,0f);
                var size = new Vector3(tread,height+0.16f,2.4f);
                AddStationCollision(body,rot,center,size);
            }
        }

        private static void AddStationCollision(StaticBody3D body, Basis rotation, Vector3 center, Vector3 size)
        {
            body.AddChild(new CollisionShape3D { Transform = new Transform3D(rotation,center),
                Shape = new BoxShape3D { Size = size } });
        }

        private bool RailProfileOk() => _authoredRailway == null
            ? RailSegmentCount >= 12 && StationCount >= 2
            : _authoredRailway.ValidProfile() && RailwayTrackMeshes.CheckCellSeam() && RailwayTrackMeshes.CheckLevelCrossing()
                && RailSegmentCount == _authoredRailway.SegmentCount
                && StationCount == _authoredRailway.Stations.Count;
    }
}
