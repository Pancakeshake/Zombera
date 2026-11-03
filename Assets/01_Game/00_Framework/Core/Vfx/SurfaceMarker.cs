using UnityEngine;

namespace Zombera.Vfx
{
    /// <summary>Authored surface kind on a collider hierarchy. Building and prop tooling can add this in Core.</summary>
    public sealed class SurfaceMarker : MonoBehaviour
    {
        [SerializeField] private SurfaceKind _kind;

        public SurfaceKind Kind
        {
            get => _kind;
            set => _kind = value;
        }
    }
}
