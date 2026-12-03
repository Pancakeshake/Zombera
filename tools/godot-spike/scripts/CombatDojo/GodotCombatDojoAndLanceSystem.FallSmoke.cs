// Samples the mixed-squad fall as its authored pose advances through the result hold.
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotCombatDojoAndLanceSystem
    {
        private void CheckMixedFallGround(GodotNpcDuelFighter view, Skeleton3D rig)
        {
            var contacts = new GodotNpcFallContacts(rig);
            var points = new Vector3[contacts.Count];
            float lowest = float.PositiveInfinity, last = float.PositiveInfinity;
            for (int i = 0; i < 135 && view.ClipProgress < 0.99f; i++)
            {
                AdvanceNpcDuel(DuelFrameSeconds * 0.5);
                contacts.Pose(points);
                last = float.PositiveInfinity;
                foreach (var point in points)
                    last = Mathf.Min(last, point.Y - DuelGround(point.X, point.Z));
                lowest = Mathf.Min(lowest, last);
            }
            CheckDuel(_duelFinished && view.ClipProgress >= 0.99f, "mixed squad never reached its settled death pose");
            CheckDuel(lowest >= -0.02f && Mathf.Abs(last) < 0.08f,
                $"mixed fall clearance reached {lowest:F3} m and settled at {last:F3} m");
            GD.Print($"[NpcMixedFallGround] SelfTest=PASS SettledTick={_duel.Tick} MinM={lowest:F4} RestM={last:F4}");
        }
    }
}
