// Support rockfall on its underside at the centre and across the seaward half of its footprint.
using System;
using Godot;

namespace Zombera.GodotSpike
{
    internal sealed partial class GodotShoreRockScatter
    {
        private static float SupportedTalusY(Vector3 p, Basis basis, Aabb bounds, Vector3 size, Vector3 normal,
            Vector3[] faces, GodotTerrainAndWaterBuilder terrain)
        {
            var center=basis*bounds.GetCenter();
            var mid=new Vector2(center.X,center.Z);
            var sea=new Vector2(normal.X,normal.Z).Normalized();
            if (sea.LengthSquared()<0.5f) sea=Vector2.Right;
            float radius=0.5f*MathF.Min(size.X,size.Z);
            var lip=mid+sea*(0.53f*radius);
            var side=new Vector2(-sea.Y,sea.X)*(0.34f*radius);
            Span<Vector2> probes=stackalloc Vector2[]{mid,lip,lip+side,lip-side};
            Span<float> bottom=stackalloc float[4];
            bottom.Fill(float.PositiveInfinity);
            for(int i=0;i<faces.Length;i+=3)
                SampleBottom(basis*faces[i],basis*faces[i+1],basis*faces[i+2],probes,bottom);
            float y=p.Y, burial=Mathf.Clamp(size.Y*0.09f,0.06f,0.17f);
            for(int i=0;i<probes.Length;i++)
            {
                if(!float.IsFinite(bottom[i])) continue;
                float bed=terrain.SampleEntrySurface(p.X+probes[i].X,p.Z+probes[i].Y);
                // The seaward edge stays below the wash even where the dry slope rises behind the rock.
                if(i>0) bed=MathF.Min(bed,-0.16f);
                y=MathF.Min(y,bed-burial-bottom[i]);
            }
            return y;
        }

        private static void SampleBottom(Vector3 a,Vector3 b,Vector3 c,ReadOnlySpan<Vector2> probes,Span<float> bottom)
        {
            var origin=new Vector2(a.X,a.Z);
            var ab=new Vector2(b.X-a.X,b.Z-a.Z);
            var ac=new Vector2(c.X-a.X,c.Z-a.Z);
            float det=ab.Cross(ac);
            if(MathF.Abs(det)<1e-7f) return;
            for(int i=0;i<probes.Length;i++)
            {
                var delta=probes[i]-origin;
                float u=delta.Cross(ac)/det, v=ab.Cross(delta)/det;
                if(u<0f || v<0f || u+v>1f) continue;
                bottom[i]=MathF.Min(bottom[i],a.Y+u*(b.Y-a.Y)+v*(c.Y-a.Y));
            }
        }
    }
}
