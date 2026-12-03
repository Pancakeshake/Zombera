// Fit sparse boulder pockets to the exposed banks of spill-adjusted lakes.
using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    internal sealed partial class GodotShoreRockScatter
    {
        private readonly record struct Bank(Vector2 Point, Vector2 Tangent, Vector2 Inland, float Level, uint Seed);

        internal void FillLakeBanks(GodotInlandWater water, WorldTerrainSampler terrain, GodotLotGrader grader)
        {
            var banks = new List<Bank>();
            foreach (var face in water.Triangles)
            {
                if (!face.IsLake) continue;
                FindBank(face.A, face.B, face.C, water, banks);
                FindBank(face.B, face.C, face.A, water, banks);
                FindBank(face.C, face.A, face.B, water, banks);
            }
            banks.Sort((a,b) => a.Seed.CompareTo(b.Seed));
            foreach (var bank in banks)
            {
                var p = bank.Point;
                if (HasNearbyStone(p, 45f + bank.Seed % 29)) continue;
                float ground = grader.Grade(p.X, p.Y, terrain.Sample(p.X, p.Y));
                if (MathF.Abs(ground - bank.Level) > 0.40f || grader.IsNearRoad(p.X, p.Y, 10f)) continue;
                PlacePocket(bank);
            }
        }

        private static void FindBank(Vector3 a, Vector3 b, Vector3 third, GodotInlandWater water, List<Bank> banks)
        {
            var delta = new Vector2(b.X-a.X, b.Z-a.Z);
            float length = delta.Length();
            if (length < 1.6f || length > 16f) return;
            var p = new Vector2(a.X+b.X, a.Z+b.Z)*0.5f;
            uint seed = Mix(unchecked((uint)Mathf.RoundToInt(p.X*8f)*73856093u ^ (uint)Mathf.RoundToInt(p.Y*8f)*19349663u));
            if (seed % 3 != 0) return;
            var along = delta/length;
            var land = new Vector2(-along.Y, along.X);
            if (land.Dot(new Vector2(third.X, third.Z) - p) > 0f) land = -land;
            if (water.TrySample(p + land*0.55f, out _) || !water.TrySample(p - land*0.55f, out _)) return;
            banks.Add(new Bank(p, along, land, a.Y, seed));
        }

        private bool HasNearbyStone(Vector2 point, float gap)
        {
            var lo = (Vector2I)((point - Vector2.One*gap)/TileM).Floor();
            var hi = (Vector2I)((point + Vector2.One*gap)/TileM).Floor();
            for (int z = lo.Y; z <= hi.Y; z++)
            for (int x = lo.X; x <= hi.X; x++)
            {
                if (_tiles.TryGetValue(new Vector2I(x,z), out var groups) && ContainsStone(groups, point, gap*gap)) return true;
            }
            return false;
        }

        private static bool ContainsStone(Dictionary<string,List<Stone>> groups, Vector2 point, float gapSquared)
        {
            foreach (var group in groups.Values)
            foreach (var stone in group)
            {
                var other = new Vector2(stone.Position.X, stone.Position.Z);
                // Allow a new waterside pocket where the exported shoreline shifted inland.
                float clearance = float.IsFinite(stone.BankLevel) ? gapSquared : 18f*18f;
                if (other.DistanceSquaredTo(point) < clearance) return true;
            }
            return false;
        }

        private void PlacePocket(Bank bank)
        {
            uint state = bank.Seed;
            var anchor = bank.Point + bank.Inland * (Next(ref state) - 0.4f);
            float scale = 0.72f + 0.54f*Next(ref state);
            string name = Next(ref state) < 0.24f ? "SM_Shore_Platform_B" : "SM_Shore_Boulder_Round_L";
            float yaw = Mathf.Atan2(-bank.Tangent.Y, bank.Tangent.X) + (Next(ref state)-0.5f)*0.85f;
            Add(name, new Stone(new Vector3(anchor.X,bank.Level,anchor.Y), yaw,
                new Vector3(scale*1.14f,scale*(0.72f+0.22f*Next(ref state)),scale), bank.Level));
            int count = 3+(int)(Next(ref state)*5f);
            for (int i = 0; i < count; i++)
            {
                float step = (i % 2 == 0 ? 1f : -1f) * (1.5f+i*0.88f+0.85f*Next(ref state));
                var point = anchor + bank.Tangent*step + bank.Inland*(Next(ref state)*3.8f-1.85f);
                float size = 0.65f+0.65f*Next(ref state);
                string cobble = i < 2 ? "SM_Shore_Boulder_Round_M" : Next(ref state) < 0.45f ? "SM_Rock_River_B" : "SM_Shore_Boulder_Round_S";
                Add(cobble, new Stone(new Vector3(point.X,bank.Level,point.Y), Next(ref state)*Mathf.Tau,
                    new Vector3(size,size*(0.66f+0.29f*Next(ref state)),size), bank.Level));
            }
        }

        private static uint Mix(uint seed)
        {
            seed ^= seed >> 16;
            seed *= 0x7feb352du;
            seed ^= seed >> 15;
            return seed * 0x846ca68bu;
        }

        private static float Next(ref uint seed)
        {
            seed = Mix(seed+0x9e3779b9u);
            return (seed >> 8) / 16777216f;
        }
    }
}
