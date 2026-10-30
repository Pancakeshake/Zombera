// BreachRunner.cs — §5: a T1 door_barricade in front of a door under N zombies' damage per second.
using System;
using Zombera.Building;

namespace Zombera.BuildingLab.Sim
{
    internal static class BreachRunner
    {
        private const float TickSeconds = 1f / 240f;

        public static void Run(LabScenario scenario, LabRunResult result, MetricBag metrics)
        {
            BreachDef def = scenario.Breach;
            BuildPieceDef barricade = BuildCatalog.Get(def.BarricadePieceId);
            var board = StructureHealthModel.ForTier(barricade, def.BarricadeTier);
            var door = new StructureHealthModel(def.DoorHp, def.DoorHp, 1);
            float dps = def.Attackers * def.DamagePerSecond;
            float totalSeconds = (board.MaxHp + door.MaxHp) / dps;

            float t = 0f;
            float boardBreak = -1f;
            float doorBreak = -1f;
            const float doorDamageBeforeBreak = 0f;
            int frameCount = (int)MathF.Ceiling(totalSeconds / def.FrameEverySeconds) + 2;

            for (int frame = 0; frame < frameCount; frame++)
            {
                float target = frame * def.FrameEverySeconds;
                while (t + 1e-6f < target)
                {
                    ApplyTick(board, door, dps * TickSeconds, t, ref boardBreak, ref doorBreak);
                    t += TickSeconds;
                }
                result.Frames.Add(new LabFrame("breach", new BreachFrame
                {
                    Seconds = target,
                    BoardFraction = board.HpFraction,
                    DoorFraction = door.HpFraction,
                    BoardHp = board.Hp,
                    DoorHp = door.Hp,
                    BoardMaxHp = board.MaxHp,
                    DoorMaxHp = door.MaxHp,
                    BoardBroken = board.IsBroken,
                    DamagePerSecond = dps
                }));
            }

            metrics.Add("breach.barricadePiece", def.BarricadePieceId);
            metrics.Add("breach.barricadeTier", def.BarricadeTier);
            metrics.Add("breach.boardMaxHp", board.MaxHp);
            metrics.Add("breach.doorMaxHp", door.MaxHp);
            metrics.Add("breach.attackers", def.Attackers);
            metrics.Add("breach.damagePerSecond", def.DamagePerSecond);
            metrics.Add("breach.dps", dps);
            metrics.Add("breach.boardBreakSeconds", boardBreak);
            metrics.Add("breach.doorBreakSeconds", doorBreak);
            metrics.Add("breach.totalSeconds", totalSeconds);
            metrics.Add("breach.doorDamageBeforeBoardBreak", doorDamageBeforeBreak);
            metrics.Add("breach.boardBroken", board.IsBroken);
            metrics.Add("breach.doorBroken", door.IsBroken);
            metrics.Add("breach.order", "door_barricade>door");
            metrics.Add("breach.frameCount", frameCount);
        }

        private static void ApplyTick(StructureHealthModel board, StructureHealthModel door, float damage,
            float timeNow, ref float boardBreak, ref float doorBreak)
        {
            if (!board.IsBroken)
            {
                board.TakeDamage(damage);
                if (board.IsBroken) boardBreak = timeNow + TickSeconds;
                return;
            }
            if (door.IsBroken) return;
            door.TakeDamage(damage);
            if (door.IsBroken) doorBreak = timeNow + TickSeconds;
        }
    }
}
