namespace Zombera.Vfx.Runtime
{
    /// <summary>One category's hard limits. A zero/negative overdraw cap means "not limited".</summary>
    public readonly struct VfxCategoryCap
    {
        public readonly int MaxActive;
        public readonly int MaxNewPerFrame;
        public readonly float OverdrawCap;

        public VfxCategoryCap(int maxActive, int maxNewPerFrame, float overdrawCap)
        {
            MaxActive = maxActive < 0 ? 0 : maxActive;
            MaxNewPerFrame = maxNewPerFrame < 0 ? 0 : maxNewPerFrame;
            OverdrawCap = overdrawCap < 0f ? 0f : overdrawCap;
        }
    }

    /// <summary>The §2 category table, copied into fixed storage at construction.</summary>
    public sealed class VfxCategoryCaps
    {
        public const int CategoryCount = 11;

        private readonly int[] _maxActive;
        private readonly int[] _maxNewPerFrame;
        private readonly float[] _overdrawCap;

        public VfxCategoryCaps()
            : this(null, null, null)
        {
        }

        public VfxCategoryCaps(int[] maxActive, int[] maxNewPerFrame, float[] overdrawCap)
        {
            _maxActive = new int[CategoryCount];
            _maxNewPerFrame = new int[CategoryCount];
            _overdrawCap = new float[CategoryCount];

            for (var i = 0; i < CategoryCount; i++)
            {
                var defaults = Default((VfxCategory)i);
                _maxActive[i] = defaults.MaxActive;
                _maxNewPerFrame[i] = defaults.MaxNewPerFrame;
                _overdrawCap[i] = defaults.OverdrawCap;
            }

            Copy(maxActive, _maxActive);
            Copy(maxNewPerFrame, _maxNewPerFrame);
            Copy(overdrawCap, _overdrawCap);
        }

        public VfxCategoryCap Get(VfxCategory category)
        {
            var index = (int)category;
            if (index < 0 || index >= CategoryCount) index = 0;
            return new VfxCategoryCap(_maxActive[index], _maxNewPerFrame[index], _overdrawCap[index]);
        }

        public int MaxActive(VfxCategory category) => Get(category).MaxActive;

        public int MaxNewPerFrame(VfxCategory category) => Get(category).MaxNewPerFrame;

        public float OverdrawCap(VfxCategory category) => Get(category).OverdrawCap;

        public static VfxCategoryCap Default(VfxCategory category)
        {
            switch (category)
            {
                case VfxCategory.Impact: return new VfxCategoryCap(32, 12, 0.3f);
                case VfxCategory.Weapon: return new VfxCategoryCap(24, 8, 0.2f);
                case VfxCategory.Blood: return new VfxCategoryCap(24, 6, 0.2f);
                case VfxCategory.Decal: return new VfxCategoryCap(96, 12, 0f);
                case VfxCategory.Movement: return new VfxCategoryCap(24, 6, 0.15f);
                case VfxCategory.Fire: return new VfxCategoryCap(12, 2, 0.5f);
                case VfxCategory.Explosion: return new VfxCategoryCap(6, 2, 1.2f);
                case VfxCategory.Building: return new VfxCategoryCap(12, 3, 0.2f);
                case VfxCategory.Ambient: return new VfxCategoryCap(20, 2, 0.2f);
                case VfxCategory.Water: return new VfxCategoryCap(8, 4, 0.1f);
                case VfxCategory.Rts: return new VfxCategoryCap(40, 8, 0.05f);
                default: return new VfxCategoryCap(32, 8, 0.2f);
            }
        }

        private static void Copy(int[] source, int[] target)
        {
            if (source == null) return;
            var count = source.Length < target.Length ? source.Length : target.Length;
            for (var i = 0; i < count; i++)
            {
                target[i] = source[i] < 0 ? 0 : source[i];
            }
        }

        private static void Copy(float[] source, float[] target)
        {
            if (source == null) return;
            var count = source.Length < target.Length ? source.Length : target.Length;
            for (var i = 0; i < count; i++)
            {
                target[i] = source[i] < 0f ? 0f : source[i];
            }
        }
    }
}
