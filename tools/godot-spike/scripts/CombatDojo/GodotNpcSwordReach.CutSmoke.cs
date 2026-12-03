// Measures the mounted cutting span against a confirmed contact in world space.
using Godot;

namespace Zombera.GodotSpike
{
    internal sealed partial class GodotNpcSwordReach
    {
        internal float DistanceToCuttingSpan(Vector3 point)
        {
            var mesh = MeshWorld;
            float gap = float.PositiveInfinity;
            for (int i = 1; i < _cuttingEdge.Length; i++)
            {
                var nearest = Geometry3D.GetClosestPointToSegment(point,
                    mesh * _cuttingEdge[i - 1], mesh * _cuttingEdge[i]);
                gap = Mathf.Min(gap, nearest.DistanceTo(point));
            }
            return gap;
        }
    }
}
