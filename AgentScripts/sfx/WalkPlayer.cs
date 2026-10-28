// Play-mode only: orders the player unit to walk to a NavMesh-sampled point ~12 m ahead, so SfxFootstepTracker has a
// moving, listened-to unit to step for. Status() reports the distance covered since Go().
public static class WalkPlayer
{
    private static UnityEngine.Vector3 _start;

    public static string Go()
    {
        if (!UnityEngine.Application.isPlaying) return "not in play mode";
        var manager = Zombera.Systems.UnitManager.Instance;
        if (manager == null) return "no UnitManager";
        var player = manager.FindFirstUnitByRole(Zombera.Characters.UnitRole.Player);
        if (player == null) return "no player unit";
        var controller = player.GetComponent<Zombera.Characters.UnitController>();
        if (controller == null) return "player has no UnitController";

        _start = player.transform.position;
        var forward = player.transform.forward;
        foreach (var angle in new[] { 0f, 90f, 180f, 270f })
        {
            var target = _start + UnityEngine.Quaternion.Euler(0f, angle, 0f) * forward * 12f;
            if (!UnityEngine.AI.NavMesh.SamplePosition(target, out var hit, 3f, UnityEngine.AI.NavMesh.AllAreas)) continue;
            controller.MoveTo(hit.position);
            return "moving id=" + player.GetInstanceID() + " from " + _start + " to " + hit.position;
        }

        return "no NavMesh point within 12 m";
    }

    public static string Status()
    {
        var manager = Zombera.Systems.UnitManager.Instance;
        var player = manager != null ? manager.FindFirstUnitByRole(Zombera.Characters.UnitRole.Player) : null;
        if (player == null) return "no player unit";
        return "moved=" + UnityEngine.Vector3.Distance(_start, player.transform.position).ToString("F2") + " m";
    }
}
