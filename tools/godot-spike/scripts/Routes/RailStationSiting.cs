// Select a clear, level platform footprint beside each rail hub and cut obsolete terminal tails back to their stop.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    internal sealed class RailStationSiting
    {
        private readonly Dictionary<Vector2I,List<Rect2>> _buildings = new();
        private readonly Func<float,float,float> _ground;
        private readonly record struct Arm(GodotRailway.Line Line, int End, int Step);
        private readonly record struct Site(Arm Arm, int Index, GodotRailway.Station Station, float Distance);

        internal RailStationSiting(SceneBuildingRec[] buildings, Func<float,float,float> ground)
        {
            _ground = ground;
            foreach (var b in buildings)
            {
                var size = RotatedExtent(new Vector2(Mathf.Sin(b.YawRad), Mathf.Cos(b.YawRad)), b.D/2f,b.W/2f);
                var bounds = new Rect2(new Vector2(b.Cx,b.Cz)-size, 2f*size).Grow(1.35f);
                var lo = Cell(bounds.Position); var hi = Cell(bounds.End);
                for (int x=lo.X;x<=hi.X;x++)
                for (int z=lo.Y;z<=hi.Y;z++)
                {
                    var key = new Vector2I(x,z);
                    if (!_buildings.TryGetValue(key,out var list)) _buildings[key]=list=new();
                    list.Add(bounds);
                }
            }
        }

        internal List<GodotRailway.Station> Place(List<GodotRailway.Line> lines,bool rendered=false)
        {
            var hubs = new Dictionary<Vector2,List<Arm>>();
            foreach (var line in lines)
            {
                Add(new Arm(line,0,1));
                Add(new Arm(line,line.Points.Length-1,-1));
            }
            var stations = new List<GodotRailway.Station>();
            foreach (var arms in hubs.Values)
            {
                Site? best = null;
                foreach (var arm in arms)
                    if (FindSite(arm,rendered) is { } candidate && (best == null || candidate.Distance < best.Value.Distance)) best = candidate;
                if (best is not { } site)
                {
                    if (!rendered && arms.Count == 1) FindClearBuffer(arms[0]);
                    continue;
                }
                if (!rendered && arms.Count == 1) TrimTerminus(site);
                stations.Add(site.Station);
            }
            return stations;

            void Add(Arm arm)
            {
                var key = Xz(arm.Line.Points[arm.End]);
                if (!hubs.TryGetValue(key,out var arms)) hubs[key] = arms = new();
                arms.Add(arm);
            }
        }

        private Site? FindSite(Arm arm,bool rendered)
        {
            var line = arm.Line;
            var limit = Math.Min(1800f,line.Distance[^1]*0.45f);
            float next = 16f;
            for (int i=arm.End+arm.Step; i>0 && i<line.Points.Length-1; i+=arm.Step)
            {
                float distance = Math.Abs(line.Distance[i]-line.Distance[arm.End]);
                if (distance > limit) break;
                if (distance < next) continue;
                next = distance + 6f;
                float grade=0f;
                if(rendered && !UsableTrack(line,i,out grade))continue;
                var forward = (Xz(line.Points[i+arm.Step])-Xz(line.Points[i-arm.Step])).Normalized();
                float bed=rendered ? RenderedBed(line,i) : line.Points[i].Y;
                if (TryPlatform(arm,i,forward,1f,bed,grade,out var station) || TryPlatform(arm,i,forward,-1f,bed,grade,out station))
                    return new Site(arm,i,station,distance);
            }
            return null;
        }

        private bool UsableTrack(GodotRailway.Line line,int index,out float grade)
        {
            grade=0f;
            float at=line.Distance[index];
            if(at-line.Distance[line.First]<12f || line.Distance[line.Last]-at<12f)return false;
            foreach(var cross in line.Crossings)
                if(Math.Abs(cross.Station-at)<cross.HalfSpan+14f)return false;
            int a=Array.BinarySearch(line.Distance,at-12f), b=Array.BinarySearch(line.Distance,at+12f);
            a=a<0 ? Math.Max(line.First,~a-1) : a;
            b=b<0 ? Math.Min(line.Last,~b) : b;
            var tangent=Xz(line.Points[b]-line.Points[a]).Normalized();
            float center=RenderedBed(line,index);
            grade=(RenderedBed(line,b)-RenderedBed(line,a))/(line.Distance[b]-line.Distance[a]);
            if(Math.Abs(grade)>.05f)return false;
            for(int i=a;i<=b;i++)
            {
                if(i<line.Last && line.Bore?[i]==true)return false;
                float predicted=center+(line.Distance[i]-at)*grade;
                if(Math.Abs(RenderedBed(line,i)-predicted)>.14f)return false;
                if(Math.Abs(Xz(line.Points[i]-line.Points[index]).Cross(tangent))>.25f)return false;
            }
            return true;
        }

        private float RenderedBed(GodotRailway.Line line,int index)
        {
            var p=line.Points[index];
            return GodotRailway.RoadAdjustedBed(line,line.Distance[index],Math.Max(p.Y,_ground(p.X,p.Z)+.2f));
        }

        private bool TryPlatform(Arm arm,int i,Vector2 forward,float sign,float bed,float grade,out GodotRailway.Station station)
        {
            station = default;
            var track = arm.Line.Points[i];
            track.Y=bed;
            var side = new Vector2(-forward.Y,forward.X)*sign;
            var pos = Xz(track) + side*3.8f;
            var extent = RotatedExtent(forward,15f,5.5f);
            var bounds = new Rect2(pos + side*1.8f - extent,2f*extent);
            if (!IsClear(bounds)) return false;
            float center = Ground(pos), left = Ground(pos-forward*11f), right=Ground(pos+forward*11f);
            if (Math.Abs(track.Y-center)>1.25f || Math.Max(Math.Abs(left-center),Math.Abs(right-center))>1f) return false;
            var foot = pos + side*5.6f;
            float footY = Ground(foot);
            if (track.Y + 0.925f - footY is < 0.15f or > 2.35f) return false;
            var localZ=new Vector2(-side.Y,side.X);
            station = new GodotRailway.Station(At(pos,track.Y),At(forward,0f),At(side,0f),At(foot,footY))
                { DeckGrade=grade*arm.Step*localZ.Dot(forward) };
            return true;
        }

        private static void TrimTerminus(Site site)
        {
            var line = site.Arm.Line;
            int i = site.Index;
            while (i != site.Arm.End && Math.Abs(line.Distance[i]-line.Distance[site.Index]) < 12f) i -= site.Arm.Step;
            SetEnd(site.Arm,i);
        }

        private void FindClearBuffer(Arm arm)
        {
            if (FindBufferApproach(arm,16f,2f,180f)) return;
            if (FindBufferApproach(arm,16f,float.PositiveInfinity,300f)) return;
            FindBufferApproach(arm,6f,float.PositiveInfinity,float.PositiveInfinity);
        }

        private bool FindBufferApproach(Arm arm,float setback,float maxFill,float maxTrim)
        {
            var line=arm.Line;
            int clearStart=-1;
            int limit=arm.Step>0 ? line.Last : line.First;
            for (int i=arm.End;i!=limit;i+=arm.Step)
            {
                var p=Xz(line.Points[i]);
                var bounds=new Rect2(p-Vector2.One*3.6f,Vector2.One*7.2f);
                float fill=line.Points[i].Y-Ground(p);
                if (!IsClear(bounds) || fill < -0.1f) { clearStart=-1; continue; }
                if (clearStart<0)
                {
                    if (Math.Abs(line.Distance[i]-line.Distance[arm.End])>maxTrim) return false;
                    var clearance=new Rect2(p-Vector2.One*setback,Vector2.One*(2f*setback));
                    if (fill>maxFill || !IsClear(clearance)) continue;
                    clearStart=i;
                }
                if (Math.Abs(line.Distance[i]-line.Distance[clearStart])<42f) continue;
                SetEnd(arm,clearStart);
                return true;
            }
            return false;
        }

        private static void SetEnd(Arm arm,int i)
        {
            if (arm.Step>0) { arm.Line.First=i; arm.Line.BufferFirst=true; }
            else { arm.Line.Last=i; arm.Line.BufferLast=true; }
        }

        private bool IsClear(Rect2 rect)
        {
            var lo=Cell(rect.Position); var hi=Cell(rect.End);
            for (var x=lo.X;x<=hi.X;x++)
            for (var z=lo.Y;z<=hi.Y;z++)
            {
                if (!_buildings.TryGetValue(new Vector2I(x,z),out var footprints)) continue;
                foreach (var footprint in footprints) if (footprint.Intersects(rect)) return false;
            }
            return true;
        }

        private float Ground(Vector2 p) => _ground(p.X,p.Y);
        private static Vector2I Cell(Vector2 p) => (Vector2I)(p/64f).Floor();
        private static Vector2 Xz(Vector3 p) => new(p.X,p.Z);
        private static Vector3 At(Vector2 p,float y) => new(p.X,y,p.Y);
        private static Vector2 RotatedExtent(Vector2 forward,float length,float width) =>
            forward.Abs()*length + forward.Orthogonal().Abs()*width;
    }
}
