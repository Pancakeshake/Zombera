#if UNITY_EDITOR || DEVELOPMENT_BUILD
using UnityEngine;

namespace Zombera.Vfx.Runtime.Dev
{
    /// <summary>Play-mode VFX stress driver used by the queue slot probe. Editor/development builds only.</summary>
    public sealed partial class VfxStressDriver : MonoBehaviour, IVfxGrantListener
    {
        private const int ControlFrames = 120;
        private const int WarmupFrames = 30;
        private const int StressFrames = 120;
        private const int HandleCount = 8;

        public string ReportPath;

        private readonly long[] _controlAlloc = new long[ControlFrames];
        private readonly long[] _stressAlloc = new long[StressFrames];
        private readonly VfxHandle[] _handles = new VfxHandle[HandleCount];
        private readonly VfxKey[] _keys = new VfxKey[2];
        private readonly SurfaceKind[] _surfaces =
        {
            SurfaceKind.Concrete, SurfaceKind.Metal, SurfaceKind.Wood,
            SurfaceKind.Dirt, SurfaceKind.Flesh, SurfaceKind.Water
        };

        private readonly int[] _categoryMax = new int[VfxCategoryCaps.CategoryCount];
        private readonly int[] _categoryScratch = new int[VfxCategoryCaps.CategoryCount];
        private readonly GrantLogEntry[] _grantLog = new GrantLogEntry[512];

        private Camera _camera;
        private int _callIndex;
        private int _grantCount;
        private int _exceptions;
        private int _maxLights;
        private long _callAlloc;
        private long _tickAllocBytes;
        private int _poolGrowths;
        private int _rejects;
        private int _evictions;

        public static VfxStressDriver Start(string reportPath)
        {
            var root = new GameObject("~VfxProbeDriver");
            root.hideFlags = HideFlags.DontSave;
            var driver = root.AddComponent<VfxStressDriver>();
            if (driver == null)
            {
                Destroy(root);
                return null;
            }

            driver.ReportPath = reportPath;
            return driver;
        }

        private void Start()
        {
            StartCoroutine(RunProbe());
        }

        public void OnVfxGrantChanged(VfxHandle handle, VfxGrant grant)
        {
            if (_grantCount >= _grantLog.Length) return;
            _grantLog[_grantCount++] = new GrantLogEntry
            {
                Slot = handle.Slot,
                Grant = grant,
                Frame = Time.frameCount
            };
        }

        private struct GrantLogEntry
        {
            public int Slot;
            public VfxGrant Grant;
            public int Frame;
        }
    }
}
#endif
