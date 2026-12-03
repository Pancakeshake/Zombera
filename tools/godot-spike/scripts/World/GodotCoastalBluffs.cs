// Grade coherent rock promontories into exposed coastlines and mark their actual terrain triangles as bedrock.
using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    internal sealed partial class GodotCoastalBluffs
    {
        private const int BucketM = 128;
        private readonly Dictionary<Vector2I, List<Site>> _buckets = new();
        internal readonly List<Site> Sites = new();
        internal sealed record Site(Vector2 Origin, Vector2 Inland, Vector2 Along, float HalfLength,
            float[] Shore, float Crest, float Phase, float Exposure);
        private readonly record struct Candidate(Vector2 Center, Vector2 Inland, float Rise, float Exposure, float Score, uint Seed);

        internal static GodotCoastalBluffs Build(GodotWorldSceneData data, GodotCoastField coast, WorldTerrainSampler ground, GodotLotGrader grader)
        {
            var bluffs = new GodotCoastalBluffs();
            var candidates = new List<Candidate>();
            for (int z=1; z<data.GridH-1; z+=2)
            for (int x=1; x<data.GridW-1; x+=2)
            {
                var center = new Vector2(data.OriginX + (x+0.5f)*data.Cell, data.OriginZ + (z+0.5f)*data.Cell);
                if (FindCandidate(center, coast, ground, out var candidate)) candidates.Add(candidate);
            }
            candidates.Sort((a,b) => b.Score.CompareTo(a.Score));
            foreach (var candidate in candidates) bluffs.Fit(candidate, ground, grader);
            return bluffs;
        }

        private static bool FindCandidate(Vector2 p, GodotCoastField coast, WorldTerrainSampler ground, out Candidate candidate)
        {
            candidate = default;
            if (!coast.TrySample(p.X,p.Y,out float distance,out float exposure) || MathF.Abs(distance)>18f || exposure<0.30f) return false;
            coast.TrySample(p.X+7f,p.Y,out float east,out _);
            coast.TrySample(p.X-7f,p.Y,out float west,out _);
            coast.TrySample(p.X,p.Y+7f,out float south,out _);
            coast.TrySample(p.X,p.Y-7f,out float north,out _);
            var inland = new Vector2(east-west,south-north).Normalized();
            if (inland.LengthSquared()<0.9f) return false;
            p -= inland*distance;
            if (!Crossing(p,inland,ground,out float zero)) return false;
            p += inland*zero;
            if (!coast.TrySample(p.X-inland.X*18f,p.Y-inland.Y*18f,out var open,out _) || open > -1f) return false;
            float rise = Height(ground,p+inland*24f);
            if (rise<6.8f || Height(ground,p+inland*44f)<11f || Height(ground,p-inland*17f)>-1.15f) return false;
            uint seed = unchecked((uint)Mathf.RoundToInt(p.X)*73856093u ^ (uint)Mathf.RoundToInt(p.Y)*19349663u);
            float variety = (seed%1024u)/1024f;
            float score = MathF.Min(22f,rise)*(0.69f+0.31f*exposure)*(0.76f+0.24f*variety);
            candidate = new Candidate(p,inland,rise,exposure,score,seed);
            return true;
        }

        private static float Height(WorldTerrainSampler terrain, Vector2 p) => terrain.Sample(p.X,p.Y);

        private static bool Crossing(Vector2 point, Vector2 inland, WorldTerrainSampler terrain, out float zero)
        {
            float sea=-26f, land=26f;
            zero=0f;
            if (Height(terrain,point+inland*sea)>=0f || Height(terrain,point+inland*land)<=0f) return false;
            for (int step=0;step<6;step++)
            {
                float mid=(sea+land)*0.5f;
                if (Height(terrain,point+inland*mid)>0f) land=mid;
                else sea=mid;
            }
            zero=(sea+land)*0.5f;
            return true;
        }

        private void Fit(Candidate c, WorldTerrainSampler ground, GodotLotGrader grader)
        {
            float gap = 178f+(c.Seed%95u);
            foreach (var site in Sites)
                if (site.Origin.DistanceSquaredTo(c.Center)<gap*gap) return;
            float half = 32f+(c.Seed%29u);
            var along = new Vector2(-c.Inland.Y,c.Inland.X);
            var shore = new float[9];
            int steep = 0;
            for (int i=0;i<shore.Length;i++)
            {
                var p = c.Center + along*((i/4f-1f)*half);
                if (!Crossing(p,c.Inland,ground,out shore[i])) return;
                var edge = p+c.Inland*shore[i];
                if (!grader.ClearForSeaCliff(edge.X,edge.Y) || !grader.ClearForSeaCliff(edge.X+17f*c.Inland.X,edge.Y+17f*c.Inland.Y)) return;
                if (Height(ground,edge+c.Inland*22f)>5.2f) steep++;
            }
            if (steep<6) return;
            var fitted = new Site(c.Center,c.Inland,along,half,shore,Math.Clamp(c.Rise*0.85f,5.5f,16f),c.Seed%97u,c.Exposure);
            Sites.Add(fitted);
            var key = Bucket(c.Center.X,c.Center.Y);
            for (int x=key.X-1;x<=key.X+1;x++)
            for (int z=key.Y-1;z<=key.Y+1;z++)
            {
                var cell=new Vector2I(x,z);
                if (!_buckets.TryGetValue(cell,out var sites)) _buckets[cell]=sites=new();
                sites.Add(fitted);
            }
        }

        private static Vector2I Bucket(float x,float z) => new(Mathf.FloorToInt(x/BucketM),Mathf.FloorToInt(z/BucketM));

        internal bool Touches(float x0,float z0,float x1,float z1)
        {
            var lo=Bucket(x0,z0); var hi=Bucket(x1,z1);
            for (int z=lo.Y;z<=hi.Y;z++)
            for (int x=lo.X;x<=hi.X;x++)
                if (_buckets.ContainsKey(new(x,z))) return true;
            return false;
        }

        internal float Grade(float x,float z,float original)
        {
            if (!_buckets.TryGetValue(Bucket(x,z),out var sites)) return original;
            float y=original;
            foreach (var site in sites)
            {
                if (!Profile(site,x,z,out float across,out float along,out float envelope)) continue;
                // Keep the face wide enough for the 4 m walkable grid to resolve the rolled upper lip.
                float head = MathF.Sin(along*0.042f + site.Phase);
                float toe = -6.4f - 1.15f*head - 0.38f*MathF.Sin(along*0.078f + site.Phase*0.61f);
                float faceWidth = 12.2f + 1.35f*head;
                float face = Mathf.SmoothStep(toe,toe+faceWidth,across);
                float joints = 0.84f + 0.11f*MathF.Sin(along*0.060f+site.Phase) + 0.035f*MathF.Sin(along*0.115f+site.Phase*0.67f);
                float cap = Mathf.Lerp(-2.1f,site.Crest*joints,face) + 0.065f*MathF.Max(0f,across-6f);
                y = MathF.Max(y,Mathf.Lerp(original,cap,envelope));
            }
            return y;
        }

        internal float Rock(float x,float z)
        {
            if (!_buckets.TryGetValue(Bucket(x,z),out var sites)) return 0f;
            float rock=0;
            foreach (var site in sites)
            {
                if (!Profile(site,x,z,out float across,out float along,out float envelope)) continue;
                float landEdge=11f+3.4f*MathF.Sin(along*0.17f+site.Phase);
                rock=MathF.Max(rock,envelope*(1f-Mathf.SmoothStep(landEdge,landEdge+10f,across)));
            }
            return rock;
        }

        private static bool Profile(Site site,float x,float z,out float across,out float along,out float envelope)
        {
            var delta = new Vector2(x,z)-site.Origin;
            along=delta.Dot(site.Along);
            across=envelope=0f;
            if (MathF.Abs(along)>=site.HalfLength) return false;
            float fraction=(along/site.HalfLength+1f)*4f;
            int index=Math.Clamp((int)fraction,0,7);
            float offset=Mathf.Lerp(site.Shore[index],site.Shore[index+1],fraction-index);
            across=delta.Dot(site.Inland)-offset;
            if (across < -11f || across>35f) return false;
            envelope=Mathf.SmoothStep(0f,0.28f,1f-MathF.Abs(along)/site.HalfLength)
                * Mathf.SmoothStep(-11f,-6f,across)*(1f-Mathf.SmoothStep(19f,35f,across));
            return true;
        }

        internal Vector2[] RockCoordinates(Vector3[] vertices)
        {
            Vector2[] values=null;
            for (int i=0;i<vertices.Length;i++)
            {
                float coverage=Rock(vertices[i].X,vertices[i].Z);
                if (coverage<=0f) continue;
                values??=new Vector2[vertices.Length];
                values[i]=new Vector2(coverage,0f);
            }
            return values;
        }
    }
}
