// Locate the rocky shoreline on the same rendered triangles and interpolated bedrock mask as the near terrain.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    internal static class GodotCliffSurfEdges
    {
        private const float Coverage = 0.10f;
        private const float Tile = GodotTerrainAndWaterBuilder.TileM;
        private const int Side = (int)(Tile/GodotTerrainAndWaterBuilder.StepM)+1;

        internal static IReadOnlyList<GodotSurfEdge> FromTile(int gx, int gz, Vector3[] vertices, GodotCoastalBluffs bluffs)
        {
            if (bluffs == null || vertices.Length < Side*Side || !bluffs.Touches(gx*Tile,gz*Tile,(gx+1)*Tile,(gz+1)*Tile))
                return Array.Empty<GodotSurfEdge>();
            List<GodotSurfEdge> edges = null;
            for (int z=0; z<Side-1; z++)
            for (int x=0; x<Side-1; x++)
            {
                int i=z*Side+x;
                var a=vertices[i]; var b=vertices[i+1];
                var c=vertices[i+Side]; var d=vertices[i+Side+1];
                Append(a,b,c,bluffs,ref edges);
                Append(d,c,b,bluffs,ref edges);
            }
            return edges == null ? Array.Empty<GodotSurfEdge>() : edges;
        }

        private static void Append(Vector3 a,Vector3 b,Vector3 c,GodotCoastalBluffs bluffs,ref List<GodotSurfEdge> edges)
        {
            if (!GodotSurfIntersection.TryCut(a,b,c,out var cut)) return;
            // The first vertex is the right angle in both triangles of each heightfield quad.
            float atA=bluffs.Rock(a.X,a.Z);
            float acrossX=(bluffs.Rock(b.X,b.Z)-atA)/(b.X-a.X);
            float acrossZ=(bluffs.Rock(c.X,c.Z)-atA)/(c.Z-a.Z);
            float left=atA+acrossX*(cut.A.X-a.X)+acrossZ*(cut.A.Y-a.Z);
            float right=atA+acrossX*(cut.B.X-a.X)+acrossZ*(cut.B.Y-a.Z);
            if (left < Coverage && right < Coverage) return;
            var start=cut.A; var end=cut.B;
            if (left < Coverage) start=start.Lerp(end,(Coverage-left)/(right-left));
            else if (right < Coverage) end=start.Lerp(end,(Coverage-left)/(right-left));
            if (start == end) return;
            var normal = (b-a).Cross(c-a);
            if (normal.Y<0f) normal=-normal;
            var seaward=new Vector2(normal.X,normal.Z).Normalized();
            (edges ??= new()).Add(new GodotSurfEdge(start,end,seaward));
        }
    }
}
