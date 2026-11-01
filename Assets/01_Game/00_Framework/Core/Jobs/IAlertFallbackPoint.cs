// Host seam for the Alert fall-back point. The jobs core knows only that a point may exist; the
// runtime host supplies one (the leading squad member's position) and returns false when it has none.
namespace Zombera.Jobs
{
    public interface IAlertFallbackPoint
    {
        bool TryGetPoint(out float x, out float z);
    }
}
