using UnityEngine;

namespace Zombera.World.Roads
{
    // Wilderness access uses the same mesh pipeline with its own width and surface.
    public sealed partial class RoadNetworkSettings
    {
        [Header("Camp access")]
        [SerializeField, Min(2f)] private float _dirtTrackWidthMeters = 4.5f;
        [SerializeField, Range(1f, 25f)] private float _dirtTrackMaxGradeDegrees = 16f;
        [SerializeField] private Material _dirtTrackMaterial;

        public float DirtTrackWidthMeters => Mathf.Max(2f, _dirtTrackWidthMeters);
        public float DirtTrackMaxGradeDegrees => Mathf.Clamp(_dirtTrackMaxGradeDegrees, 1f, 25f);
        public Material DirtTrackMaterial => _dirtTrackMaterial;
    }
}
