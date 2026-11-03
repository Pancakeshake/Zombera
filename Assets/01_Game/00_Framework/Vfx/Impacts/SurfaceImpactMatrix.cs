namespace Zombera.Vfx.Runtime
{
    /// <summary>Dense [SurfaceKind × ImpactClass] table with one fallback row for Unknown/out-of-range lookups.</summary>
    public sealed class SurfaceImpactMatrix
    {
        public const int SurfaceCount = 15;
        public const int ClassCount = 14;

        private readonly SurfaceImpactRow[] _rows;
        private SurfaceImpactRow _fallback;

        public SurfaceImpactMatrix()
        {
            _rows = new SurfaceImpactRow[SurfaceCount * ClassCount];
            _fallback = new SurfaceImpactRow(new VfxKey(-1), new VfxKey(-1), null, 1f);
            for (var i = 0; i < _rows.Length; i++) _rows[i] = _fallback;
        }

        public int CellCount => _rows.Length;

        public void Set(SurfaceKind kind, ImpactClass impactClass, in SurfaceImpactRow row)
        {
            var index = Index(kind, impactClass);
            if (index >= 0) _rows[index] = row;
        }

        public void SetFallback(in SurfaceImpactRow row)
        {
            _fallback = row;
        }

        public SurfaceImpactRow Get(SurfaceKind kind, ImpactClass impactClass)
        {
            if (kind == SurfaceKind.Unknown) return _fallback;
            var index = Index(kind, impactClass);
            return index < 0 ? _fallback : _rows[index];
        }

        public SurfaceImpactRow GetFallback() => _fallback;

        private static int Index(SurfaceKind kind, ImpactClass impactClass)
        {
            var surface = (int)kind;
            var cls = (int)impactClass;
            if (surface < 0 || surface >= SurfaceCount || cls < 0 || cls >= ClassCount) return -1;
            return surface * ClassCount + cls;
        }
    }
}
