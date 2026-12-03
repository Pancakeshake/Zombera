// Deposit rockfall in small fans where the smoothed foot of a selected headland meets the sea.
using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    internal sealed partial class GodotShoreRockScatter
    {
        private const string TalusSuffix = "_Talus";

        internal void FillCliffTalus(GodotCoastalBluffs bluffs, WorldTerrainSampler terrain)
        {
            foreach (var site in bluffs.Sites)
            {
                var origin = site.Origin;
                uint seed = Mix(unchecked((uint)Mathf.RoundToInt(origin.X*4f)*73856093u ^ (uint)Mathf.RoundToInt(origin.Y*4f)*19349663u));
                if (seed % 5 == 0) continue;
                float side = Next(ref seed) < 0.5f ? -1f : 1f;
                Deposit(site, side * site.HalfLength * (0.16f + 0.31f * Next(ref seed)), bluffs, terrain, ref seed);
                if (site.HalfLength >= 41f && Next(ref seed) < 0.68f)
                    Deposit(site, -side * site.HalfLength * (0.26f + 0.27f * Next(ref seed)), bluffs, terrain, ref seed);
            }
        }

        private void Deposit(GodotCoastalBluffs.Site site, float along, GodotCoastalBluffs bluffs, WorldTerrainSampler terrain, ref uint seed)
        {
            float target = -0.72f + Next(ref seed) * 0.95f;
            if (!LocateToe(site,along,target,bluffs,terrain,out var anchor)) return;
            if (bluffs.Rock(anchor.X,anchor.Y) < 0.25f) return;
            var lead = Next(ref seed) < 0.55f ? "SM_Rock_Boulder_XL_A" : "SM_Rock_Boulder_XL_B";
            AddTalusStone(lead, anchor, 0.86f + 0.43f * Next(ref seed), ref seed);
            float phase = Mathf.Tau * Next(ref seed);
            int count = 8 + (int)(Next(ref seed)*7f);
            for (int i = 0; i < count; i++)
                DepositFragment(site, along, anchor, phase, i, count, bluffs, terrain, ref seed);
        }

        private void DepositFragment(GodotCoastalBluffs.Site site, float along, Vector2 anchor, float phase, int i, int count,
            GodotCoastalBluffs bluffs, WorldTerrainSampler terrain, ref uint seed)
        {
            float angle = phase + i*2.399963f + (Next(ref seed) - 0.5f)*0.62f;
            float radius = 2.4f + 5.4f * MathF.Sqrt((i + Next(ref seed))/count);
            float flank = ((i & 1) == 0 ? 1f : -1f) * MathF.CopySign(1f,MathF.Cos(phase));
            float offset = i < 7 ? flank*(2.45f+0.80f*i+0.95f*Next(ref seed)) : MathF.Cos(angle)*radius*1.24f;
            var p = anchor + site.Along*offset + site.Inland*(MathF.Sin(angle)*radius*0.54f);
            if (i < 7)
            {
                // Fit larger fragments to the swash where the cliff drops several metres in one stride.
                float level = -0.30f + 0.41f*MathF.Sin(angle) + 0.23f*(Next(ref seed)-0.5f);
                if (!LocateToe(site,along+offset,level,bluffs,terrain,out p)) return;
            }
            float bed = CliffBed(p, bluffs, terrain);
            float size = 0.81f + Next(ref seed)*0.60f;
            var (name,height) = i switch
            {
                < 3 => ("SM_Shore_Boulder_Round_L",2.15f),
                < 7 => ("SM_Shore_Boulder_Round_M",1.2f),
                _ => ("SM_Shore_Boulder_Round_S",0.60f)
            };
            if (bed < -height*size*0.65f || bed > 1.85f || bluffs.Rock(p.X,p.Y) < 0.16f) return;
            AddTalusStone(name,p,size,ref seed);
        }

        private void AddTalusStone(string name, Vector2 p, float size, ref uint seed)
        {
            float yaw = Next(ref seed)*Mathf.Tau;
            var scale = new Vector3(size*(1.00f+0.32f*Next(ref seed)),size*(0.68f+0.24f*Next(ref seed)),size);
            uint form = Mix(unchecked((uint)Mathf.RoundToInt(p.X*4f)*73856093u ^ (uint)Mathf.RoundToInt(p.Y*4f)*19349663u)) % 3;
            Add(name+TalusSuffix+form, new Stone(new Vector3(p.X,0f,p.Y), yaw, scale, 0f, true));
        }

        private static bool LocateToe(GodotCoastalBluffs.Site site, float along, float level, GodotCoastalBluffs bluffs,
            WorldTerrainSampler terrain, out Vector2 point)
        {
            var line = site.Origin + site.Along*along;
            float sea = -34f, land = 32f;
            point = default;
            if (CliffBed(line+site.Inland*sea,bluffs,terrain) >= level || CliffBed(line+site.Inland*land,bluffs,terrain) <= level) return false;
            for (int i=0; i<9; i++)
            {
                float mid = (sea+land)*0.5f;
                if (CliffBed(line+site.Inland*mid,bluffs,terrain) < level) sea=mid;
                else land=mid;
            }
            point=line+site.Inland*((sea+land)*0.5f);
            return true;
        }

        private static float CliffBed(Vector2 p, GodotCoastalBluffs bluffs, WorldTerrainSampler terrain)
        {
            const float step = GodotTerrainAndWaterBuilder.StepM;
            var cell = (p/step).Floor()*step;
            var f = (p-cell)/step;
            float Height(float x,float z) => bluffs.Horizon(x,z,terrain.Sample(x,z));
            float east = Height(cell.X+step,cell.Y), south = Height(cell.X,cell.Y+step);
            if (f.X+f.Y <= 1f)
                return (1f-f.X-f.Y)*Height(cell.X,cell.Y) + f.X*east + f.Y*south;
            return (f.X+f.Y-1f)*Height(cell.X+step,cell.Y+step) + (1f-f.Y)*east + (1f-f.X)*south;
        }

        private Vector3[] TalusFaces(Mesh mesh)
        {
            // Share local face arrays and bake each visual transform exactly into the owning tile's static body.
            if (!_talusFaces.TryGetValue(mesh, out var local)) _talusFaces[mesh] = local = mesh.GetFaces();
            return local;
        }

        private Mesh TalusMesh(string name)
        {
            if (_talusMeshes.TryGetValue(name, out var weathered)) return weathered;
            int suffix = name.LastIndexOf(TalusSuffix, StringComparison.Ordinal);
            var source = _kit.Raw(name[..suffix]);
            return _talusMeshes[name] = source == null ? null : GodotWeatheredBoulder.Build(source, name[^1]-'0');
        }

        private static void AddTalusCollider(Node3D tile, Vector3 center, List<Vector3> faces)
        {
            var body = new StaticBody3D { Name = "CliffTalusCollision", CollisionLayer = 1, CollisionMask = 1, Position = center };
            body.AddChild(new CollisionShape3D { Shape = new ConcavePolygonShape3D { Data = faces.ToArray() } });
            tile.AddChild(body);
        }
    }
}
