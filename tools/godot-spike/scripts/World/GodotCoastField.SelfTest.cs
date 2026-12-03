// Exercises marine connectivity, shoreline interpolation and the outward-facing visual ocean perimeter.
using System;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    internal sealed partial class GodotCoastField
    {
        internal static (bool Ok, string Detail) RunSelfTest()
        {
            const int width = 53, height = 23;
            const float cell = 15f;
            var scene = new GodotWorldSceneData { GridW = width, GridH = height, Cell = cell, OriginX = -240f, OriginZ = 135f,
                WaterMask = new byte[width*height], WaterSurface = new float[width*height] };
            var bed = new float[width*height];
            for (int i = 0; i < bed.Length; i++)
            {
                int x = i % width, z = i / width;
                bed[i] = x == 42 && z == 11 ? -2f : (x-16.25f)*0.6f;
                scene.WaterMask[i] = bed[i] < 0f ? (byte)1 : (byte)0;
                scene.WaterSurface[i] = bed[i] < 0f ? 0f : float.NaN;
            }
            var terrain = new WorldTerrainSampler(bed,width,height,cell,scene.OriginX,scene.OriginZ);
            var coast = new GodotCoastField(scene,terrain);
            float line = scene.OriginX + 16.75f * cell, mid = scene.OriginZ + 11.5f * cell;
            if (!coast.TrySample(line+15f,mid,out float dry,out float exposure) || MathF.Abs(dry-15f)>0.8f || exposure < 0.1f)
                return (false,"Upper beach missed the subcell sea contour");
            if (!coast.TrySample(line-15f,mid,out float wet,out _) || MathF.Abs(wet+15f)>0.8f)
                return (false,"Offshore distance has the wrong sign or origin");
            if (coast.TrySample(scene.OriginX+42.5f*cell,mid,out _,out _)) return (false,"Enclosed pond classified as beach");
            using var ocean = coast.BuildOceanHorizon();
            if (ocean == null || !HorizonFacesOcean(ocean)) return (false,"Invalid ocean perimeter");
            scene.WaterSurface = null;
            var older = new GodotCoastField(scene,terrain);
            if (!older.TrySample(line,mid,out float legacy,out _) || MathF.Abs(legacy)>0.8f)
                return (false,"Legacy water mask lost its marine shoreline");
            if (!GodotSeaStacks.PassageMatchesWaterline()) return (false,"Boat passage disagrees with the sea stack footprint");
            return (true,$"MarineOnly=True InlandM={dry:F2} OffshoreM={wet:F2} Legacy=True Horizon=True StackPassage=True");
        }

        private static bool HorizonFacesOcean(ArrayMesh ocean)
        {
            using var arrays = ocean.SurfaceGetArrays(0);
            var points = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            for (int k = 0; k < points.Length; k+=3)
            {
                if ((points[k+1]-points[k]).Cross(points[k+2]-points[k]).Y >= 0f) return false;
            }
            return points.Length > 0;
        }
    }
}
