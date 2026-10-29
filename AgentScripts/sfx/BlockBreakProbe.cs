// Play-mode only: drives Direct Control's REAL block publisher on the player, so the SFX bridge hears a genuine
// UnitBlockBrokenEvent. Raise() first, then Break() in a later call (a separate frame); SfxProbe.Dump should then show
// a `block.break` entry.
public static class BlockBreakProbe
{
    public static string Raise()
    {
        var defense = FindPlayerDefense(out var error);
        if (defense == null) return error;
        defense.SetBlockHeld(true);
        return "raised isBlocking=" + defense.IsBlocking;
    }

    public static string Break()
    {
        var defense = FindPlayerDefense(out var error);
        if (defense == null) return error;
        var wasBlocking = defense.IsBlocking;
        defense.ForceBlockBreak(1f);
        defense.SetBlockHeld(false);
        return "broke wasBlocking=" + wasBlocking + " (an event is published only when a live block was up)";
    }

    private static Zombera.Characters.DirectControl.UnitDirectDefense FindPlayerDefense(out string error)
    {
        error = null;
        if (!UnityEngine.Application.isPlaying)
        {
            error = "not in play mode";
            return null;
        }

        var manager = Zombera.Systems.UnitManager.Instance;
        var player = manager != null ? manager.FindFirstUnitByRole(Zombera.Characters.UnitRole.Player) : null;
        if (player == null)
        {
            error = "no player unit";
            return null;
        }

        var defense = player.GetComponent<Zombera.Characters.DirectControl.UnitDirectDefense>();
        if (defense == null) error = "player has no UnitDirectDefense";
        return defense;
    }
}
