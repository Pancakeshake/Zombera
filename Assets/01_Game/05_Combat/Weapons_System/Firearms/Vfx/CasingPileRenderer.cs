// Draws every pile with at most five meshes each and one instanced call per mesh class (four total,
// flights included). Matrices are rebuilt only when the pile table changes; otherwise the cached
// buffers are re-submitted. Nothing is drawn when there are no piles and no flights.
using UnityEngine;
using UnityEngine.Rendering;

namespace Zombera.Combat.Firearms
{
    public sealed class CasingPileRenderer : MonoBehaviour
    {
        private const int MeshClasses = CasingSpec.MeshClassCount;
        private const int PileMeshCapacity = 512 * 5;
        private const int Capacity = PileMeshCapacity + 64;
        private const float VerticalLift = 0.004f;

        private static readonly Vector3[] Scatter =
        {
            new Vector3(0f, 0f, 0f),
            new Vector3(0.052f, 0f, 0.028f),
            new Vector3(-0.045f, 0f, 0.061f),
            new Vector3(-0.068f, 0f, -0.042f),
            new Vector3(0.034f, 0f, -0.071f)
        };

        private static CasingPileRenderer _shared;

        public static CasingPileRenderer Shared
        {
            get
            {
                if (_shared != null)
                {
                    return _shared;
                }

                var host = new GameObject("CasingPileRenderer");
                DontDestroyOnLoad(host);
                _shared = host.AddComponent<CasingPileRenderer>();
                return _shared;
            }
        }

        private readonly Matrix4x4[][] _matrices = new Matrix4x4[MeshClasses][];
        private readonly int[] _pileCounts = new int[MeshClasses];
        private readonly RenderParams[] _params = new RenderParams[MeshClasses];
        private Transform _view;
        private int _version = -1;

        private void Awake()
        {
            if (_shared != null && _shared != this)
            {
                Destroy(gameObject);
                return;
            }

            _shared = this;
            for (var meshClass = 0; meshClass < MeshClasses; meshClass++)
            {
                _matrices[meshClass] = new Matrix4x4[Capacity];
                var caliber = MeshClassCaliber(meshClass);
                _params[meshClass] = new RenderParams(CasingMeshes.MaterialFor(caliber))
                {
                    shadowCastingMode = ShadowCastingMode.Off,
                    receiveShadows = false,
                    layer = 0
                };
            }
        }

        private static CasingCaliber MeshClassCaliber(int meshClass)
        {
            switch (meshClass)
            {
                case 1: return CasingCaliber.R556;
                case 2: return CasingCaliber.Sg;
                case 3: return CasingCaliber.B50;
                default: return CasingCaliber.P9;
            }
        }

        private void Update()
        {
            var table = CasingPiles.Table;
            var flights = CasingFlightPool.Shared;
            if (table.Alive == 0 && flights.Active == 0)
            {
                return;
            }

            var view = ResolveView();
            if (view != null)
            {
                CasingPiles.SetView(view.position);
            }

            if (table.Version != _version)
            {
                Rebuild(table, view);
                _version = table.Version;
            }

            Submit(flights);
        }

        private Transform ResolveView()
        {
            if (_view == null)
            {
                var camera = Camera.main;
                _view = camera != null ? camera.transform : null;
            }

            return _view;
        }

        private void Rebuild(CasingTable table, Transform view)
        {
            for (var meshClass = 0; meshClass < MeshClasses; meshClass++)
            {
                _pileCounts[meshClass] = 0;
            }

            var radiusSquared = CasingPiles.Settings.drawRadius * CasingPiles.Settings.drawRadius;
            var viewX = view != null ? view.position.x : table.CameraX;
            var viewZ = view != null ? view.position.z : table.CameraZ;
            for (var i = 0; i < table.SlotCount; i++)
            {
                if (!table.TryGetPile(i, out var pile))
                {
                    continue;
                }

                var dx = pile.X - viewX;
                var dz = pile.Z - viewZ;
                if ((dx * dx) + (dz * dz) > radiusSquared)
                {
                    continue;
                }

                WritePile(pile);
            }
        }

        private void WritePile(CasingPile pile)
        {
            var meshClass = (int)CasingSpec.MeshClass((CasingCaliber)pile.Caliber);
            var dimensions = CasingSpec.Dimensions((CasingCaliber)pile.Caliber);
            var count = CasingTable.InstancesFor(pile.Count);
            if (_pileCounts[meshClass] + count > PileMeshCapacity)
            {
                return;
            }

            var normal = new Vector3(pile.NormalX, pile.NormalY, pile.NormalZ);
            if (normal.sqrMagnitude < 0.0001f)
            {
                normal = Vector3.up;
            }

            var tilt = Quaternion.FromToRotation(Vector3.up, normal.normalized);
            var scale = new Vector3(dimensions.DiameterMeters, dimensions.LengthMeters, dimensions.DiameterMeters);
            for (var slot = 0; slot < count; slot++)
            {
                var yaw = ((pile.Serial * 73856093) ^ (slot * 19349663)) & 1023;
                var rotation = tilt * Quaternion.Euler(90f, yaw * 0.3515625f, 0f);
                var position = new Vector3(pile.X + Scatter[slot].x, pile.Y + VerticalLift, pile.Z + Scatter[slot].z);
                _matrices[meshClass][_pileCounts[meshClass] + slot] = Matrix4x4.TRS(position, rotation, scale);
            }

            _pileCounts[meshClass] += count;
        }

        private void Submit(CasingFlightPool flights)
        {
            for (var meshClass = 0; meshClass < MeshClasses; meshClass++)
            {
                var total = _pileCounts[meshClass];
                total += flights.WriteMatrices(meshClass, _matrices[meshClass], total);
                if (total == 0)
                {
                    continue;
                }

                Graphics.RenderMeshInstanced(_params[meshClass], CasingMeshes.MeshFor((CasingMeshClass)meshClass),
                    0, _matrices[meshClass], total);
            }
        }
    }
}
