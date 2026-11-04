namespace Zombera.Vfx.Runtime
{
    /// <summary>Result of a one-shot budget request.</summary>
    public enum VfxAdmission
    {
        Admit = 0,
        AdmitEvicting = 1,
        Reject = 2
    }

    /// <summary>One long-lived grant change written into a caller-owned array.</summary>
    public readonly struct VfxGrantChange
    {
        public readonly int Slot;
        public readonly VfxGrant Grant;

        public VfxGrantChange(int slot, VfxGrant grant)
        {
            Slot = slot;
            Grant = grant;
        }
    }

    /// <summary>
    ///     Category and global budget. One-shots can replace (evict) a lower-or-equal-priority one-shot of the
    ///     same category; long-lived entries are never evicted, only have their visual/light grants culled.
    ///     During rebalance all live entries compete by priority, so a higher-priority long-lived entry can
    ///     displace lower-priority one-shots instead of being starved by them.
    /// </summary>
    public sealed partial class VfxBudget
    {
        private const float Epsilon = 0.00001f;
        private readonly VfxCategoryCaps _caps;
        private readonly int _capacity;
        private readonly int _maxLights;
        private readonly int _globalActiveCap;
        private readonly float _globalOverdrawCap;

        private readonly bool[] _live;
        private readonly bool[] _longLived;
        private readonly bool[] _visual;
        private readonly bool[] _visualEligible;
        private readonly bool[] _lightRequested;
        private readonly bool[] _hasLight;
        private readonly bool[] _selected;
        private readonly bool[] _examined;
        private readonly bool[] _selectedLight;
        private readonly VfxCategory[] _category;
        private readonly VfxPriority[] _priority;
        private readonly float[] _screenFill;
        private readonly int[] _sequence;
        private readonly float[] _lightDistance;
        private readonly VfxPriority[] _lightPriority;
        private readonly VfxGrant[] _grant;

        private readonly int[] _categoryActive;
        private readonly int[] _categoryNew;
        private readonly int[] _oneShotCount;
        private readonly float[] _categoryOverdraw;
        private readonly float[] _oneShotOverdraw;
        private readonly int[] _scratchCatCount;
        private readonly float[] _scratchCatFill;

        private int _frame = -1;
        private int _totalActive;
        private float _totalOverdraw;
        private int _nextSequence;

        public VfxBudget(
            VfxCategoryCaps caps,
            int capacity = 128,
            int maxLights = 6,
            float globalOverdrawCap = 1.5f,
            int globalActiveCap = 64)
        {
            _caps = caps ?? new VfxCategoryCaps();
            _capacity = capacity < 8 ? 8 : capacity;
            _maxLights = maxLights < 0 ? 0 : maxLights;
            _globalActiveCap = globalActiveCap < 1 ? 1 : globalActiveCap;
            _globalOverdrawCap = globalOverdrawCap <= 0f ? 1.5f : globalOverdrawCap;

            _live = new bool[_capacity];
            _longLived = new bool[_capacity];
            _visual = new bool[_capacity];
            _visualEligible = new bool[_capacity];
            _lightRequested = new bool[_capacity];
            _hasLight = new bool[_capacity];
            _selected = new bool[_capacity];
            _examined = new bool[_capacity];
            _selectedLight = new bool[_capacity];
            _category = new VfxCategory[_capacity];
            _priority = new VfxPriority[_capacity];
            _screenFill = new float[_capacity];
            _sequence = new int[_capacity];
            _lightDistance = new float[_capacity];
            _lightPriority = new VfxPriority[_capacity];
            _grant = new VfxGrant[_capacity];

            _categoryActive = new int[VfxCategoryCaps.CategoryCount];
            _categoryNew = new int[VfxCategoryCaps.CategoryCount];
            _oneShotCount = new int[VfxCategoryCaps.CategoryCount];
            _categoryOverdraw = new float[VfxCategoryCaps.CategoryCount];
            _oneShotOverdraw = new float[VfxCategoryCaps.CategoryCount];
            _scratchCatCount = new int[VfxCategoryCaps.CategoryCount];
            _scratchCatFill = new float[VfxCategoryCaps.CategoryCount];
        }

        public int Capacity => _capacity;

        public int MaxLights => _maxLights;

        public int ActiveCount => _totalActive;

        public float ActiveOverdraw => _totalOverdraw;

        public void CopyCategoryActive(int[] into)
        {
            if (into == null) return;
            var count = into.Length < VfxCategoryCaps.CategoryCount ? into.Length : VfxCategoryCaps.CategoryCount;
            for (var i = 0; i < count; i++) into[i] = _categoryActive[i];
        }

        public int LastAdmittedSlot { get; private set; } = -1;

        public void BeginFrame(int frame)
        {
            if (_frame == frame) return;
            _frame = frame;
            for (var i = 0; i < _categoryNew.Length; i++) _categoryNew[i] = 0;
        }

        public VfxAdmission TryAdmit(
            VfxCategory category,
            VfxPriority priority,
            float screenFill,
            out int evictSlot)
        {
            var cat = Index(category);
            if (_categoryNew[cat] >= _caps.MaxNewPerFrame(category))
            {
                evictSlot = -1;
                return VfxAdmission.Reject;
            }

            var slot = FirstFreeSlot();
            if (slot >= 0) return TryAdmitAt(slot, category, priority, screenFill, out evictSlot);

            if (!CanEvictFor(category))
            {
                evictSlot = -1;
                return VfxAdmission.Reject;
            }

            var victim = FindEvictionCandidate(cat, priority);
            if (victim < 0 || !FitsAfterReplacing(cat, screenFill, victim))
            {
                evictSlot = -1;
                return VfxAdmission.Reject;
            }

            evictSlot = victim;
            RemoveEntry(victim);
            AddOneShot(victim, cat, priority, screenFill);
            return VfxAdmission.AdmitEvicting;
        }

        public VfxAdmission TryAdmitAt(
            int slot,
            VfxCategory category,
            VfxPriority priority,
            float screenFill,
            out int evictSlot)
        {
            evictSlot = -1;
            if (!IsFree(slot)) return VfxAdmission.Reject;

            var cat = Index(category);
            if (_categoryNew[cat] >= _caps.MaxNewPerFrame(category)) return VfxAdmission.Reject;

            if (!NeedsEviction(cat, screenFill))
            {
                AddOneShot(slot, cat, priority, screenFill);
                return VfxAdmission.Admit;
            }

            if (!CanEvictFor(category)) return VfxAdmission.Reject;
            var victim = FindEvictionCandidate(cat, priority);
            if (victim < 0 || !FitsAfterReplacing(cat, screenFill, victim)) return VfxAdmission.Reject;

            evictSlot = victim;
            RemoveEntry(victim);
            AddOneShot(slot, cat, priority, screenFill);
            return VfxAdmission.AdmitEvicting;
        }

        public bool Register(
            int slot,
            VfxCategory category,
            VfxPriority priority,
            float screenFill,
            float cameraDistance = 0f,
            bool startVisible = true,
            bool visualEligible = true)
        {
            if (!IsFree(slot)) return false;

            var cat = Index(category);
            var visible = startVisible && visualEligible;
            _live[slot] = true;
            _longLived[slot] = true;
            _visual[slot] = visible;
            _visualEligible[slot] = visualEligible;
            _category[slot] = category;
            _priority[slot] = priority;
            _screenFill[slot] = screenFill < 0f ? 0f : screenFill;
            _sequence[slot] = _nextSequence++;
            _lightDistance[slot] = cameraDistance < 0f ? 0f : cameraDistance;
            _lightPriority[slot] = priority;
            _grant[slot] = visible ? VfxGrant.Visual : VfxGrant.None;
            _lightRequested[slot] = false;
            _hasLight[slot] = false;

            if (!visible) return true;

            _categoryActive[cat]++;
            _categoryOverdraw[cat] += _screenFill[slot];
            _totalActive++;
            _totalOverdraw += _screenFill[slot];
            return true;
        }

        public bool Unregister(int slot)
        {
            if (slot < 0 || slot >= _capacity || !_live[slot]) return false;
            RemoveEntry(slot);
            return true;
        }

        public bool IsLive(int slot) => slot >= 0 && slot < _capacity && _live[slot];

        public VfxGrant GetGrant(int slot)
        {
            return IsLive(slot) ? _grant[slot] : VfxGrant.None;
        }

        public bool IsVisual(int slot) => IsLive(slot) && _visual[slot];

        /// <summary>Lets the director exclude a long-lived entry while LOD or quality says it must be culled.</summary>
        public bool SetVisualEligible(int slot, bool eligible)
        {
            if (!IsLive(slot) || !_longLived[slot]) return false;
            if (_visualEligible[slot] == eligible) return false;

            _visualEligible[slot] = eligible;
            return true;
        }

        public bool RequestLight(int slot, VfxPriority priority, float distance)
        {
            if (!IsLive(slot) || !_longLived[slot]) return false;
            return SetLightRequest(slot, priority, distance);
        }

        /// <summary>
        ///     A spawn-time light for a one-shot (explosions, zap). The director releases it after its short
        ///     lifetime, so it uses the same grant queue and maxLights as every other light.
        /// </summary>
        public bool RequestOneShotLight(int slot, VfxPriority priority, float distance)
        {
            if (!IsLive(slot) || _longLived[slot]) return false;
            return SetLightRequest(slot, priority, distance);
        }

        private bool SetLightRequest(int slot, VfxPriority priority, float distance)
        {
            _lightRequested[slot] = true;
            _lightPriority[slot] = priority;
            _lightDistance[slot] = distance < 0f ? 0f : distance;
            return true;
        }

        public bool ReleaseLight(int slot)
        {
            if (!IsLive(slot)) return false;

            var hadLight = _hasLight[slot];
            _lightRequested[slot] = false;
            _hasLight[slot] = false;
            if (hadLight)
            {
                _grant[slot] &= ~VfxGrant.Light;
            }

            return hadLight;
        }

        public bool HasLight(int slot) => IsLive(slot) && _hasLight[slot];

        public int Rebalance(float[] cameraDistances, VfxGrantChange[] changes, int changeCapacity)
        {
            SelectVisuals();
            SelectLights(cameraDistances);

            var written = 0;
            for (var slot = 0; slot < _capacity; slot++)
            {
                if (!_live[slot]) continue;

                if (_longLived[slot])
                {
                    var next = VfxGrant.None;
                    if (_selected[slot]) next |= VfxGrant.Visual;
                    if (_hasLight[slot]) next |= VfxGrant.Light;
                    if (next == _grant[slot]) continue;

                    ApplyGrant(slot, next);
                    written = WriteChange(slot, next, changes, changeCapacity, written);
                    continue;
                }

                // One-shots keep their light for LightSeconds; the director releases it, and the next rebalance
                // writes the Visual-only grant that switches the instance light off.
                var oneShotNext = VfxGrant.None;
                if (_selected[slot]) oneShotNext |= VfxGrant.Visual;
                if (_selected[slot] && _hasLight[slot]) oneShotNext |= VfxGrant.Light;
                if (oneShotNext == _grant[slot]) continue;

                ApplyGrant(slot, oneShotNext);
                written = WriteChange(slot, oneShotNext, changes, changeCapacity, written);
            }

            return written;
        }

        private static int WriteChange(
            int slot,
            VfxGrant grant,
            VfxGrantChange[] changes,
            int changeCapacity,
            int written)
        {
            if (changes == null || written >= changeCapacity || written >= changes.Length) return written;
            changes[written] = new VfxGrantChange(slot, grant);
            return written + 1;
        }

        private void ApplyGrant(int slot, VfxGrant next)
        {
            var cat = Index(_category[slot]);
            var wasVisual = _visual[slot];
            var nowVisual = (next & VfxGrant.Visual) != 0;

            if (wasVisual != nowVisual)
            {
                if (nowVisual)
                {
                    _categoryActive[cat]++;
                    _categoryOverdraw[cat] += _screenFill[slot];
                    _totalActive++;
                    _totalOverdraw += _screenFill[slot];
                }
                else
                {
                    _categoryActive[cat]--;
                    _categoryOverdraw[cat] -= _screenFill[slot];
                    _totalActive--;
                    _totalOverdraw -= _screenFill[slot];
                }
            }

            _visual[slot] = nowVisual;
            _grant[slot] = next;
        }

        private bool NeedsEviction(int cat, float screenFill)
        {
            return _categoryActive[cat] + 1 > _caps.MaxActive((VfxCategory)cat)
                   || !FitsOverdraw(_caps.OverdrawCap((VfxCategory)cat), _categoryOverdraw[cat], screenFill)
                   || _totalActive + 1 > _globalActiveCap
                   || !FitsOverdraw(_globalOverdrawCap, _totalOverdraw, screenFill);
        }

        private bool FitsAfterReplacing(int cat, float screenFill, int victim)
        {
            if (_categoryActive[cat] > _caps.MaxActive((VfxCategory)cat)) return false;
            if (_totalActive > _globalActiveCap) return false;

            var victimFill = _screenFill[victim];
            if (!FitsOverdraw(_caps.OverdrawCap((VfxCategory)cat), _categoryOverdraw[cat] - victimFill, screenFill))
                return false;
            return FitsOverdraw(_globalOverdrawCap, _totalOverdraw - victimFill, screenFill);
        }

        private static bool FitsOverdraw(float cap, float current, float added)
        {
            return cap <= 0f || current + added <= cap + Epsilon;
        }

        private void AddOneShot(int slot, int cat, VfxPriority priority, float screenFill)
        {
            _live[slot] = true;
            _longLived[slot] = false;
            _visual[slot] = true;
            _category[slot] = (VfxCategory)cat;
            _priority[slot] = priority;
            _screenFill[slot] = screenFill < 0f ? 0f : screenFill;
            _sequence[slot] = _nextSequence++;
            _grant[slot] = VfxGrant.Visual;
            _lightRequested[slot] = false;
            _hasLight[slot] = false;

            _categoryActive[cat]++;
            _categoryNew[cat]++;
            _categoryOverdraw[cat] += _screenFill[slot];
            _oneShotCount[cat]++;
            _oneShotOverdraw[cat] += _screenFill[slot];
            _totalActive++;
            _totalOverdraw += _screenFill[slot];
            LastAdmittedSlot = slot;
        }

        private void RemoveEntry(int slot)
        {
            var cat = Index(_category[slot]);
            var fill = _screenFill[slot];
            if (_visual[slot])
            {
                _categoryActive[cat]--;
                _categoryOverdraw[cat] -= fill;
                _totalActive--;
                _totalOverdraw -= fill;
            }

            if (!_longLived[slot] && _live[slot] && _visual[slot])
            {
                _oneShotCount[cat]--;
                _oneShotOverdraw[cat] -= fill;
            }

            _live[slot] = false;
            _longLived[slot] = false;
            _visual[slot] = false;
            _visualEligible[slot] = false;
            _lightRequested[slot] = false;
            _hasLight[slot] = false;
            _grant[slot] = VfxGrant.None;
        }

        private int FirstFreeSlot()
        {
            for (var slot = 0; slot < _capacity; slot++)
            {
                if (!_live[slot]) return slot;
            }

            return -1;
        }

        private bool IsFree(int slot) => slot >= 0 && slot < _capacity && !_live[slot];

        /// <summary>RTS markers use free slots only: a new marker never priority-evicts a live marker.</summary>
        private static bool CanEvictFor(VfxCategory category) => category != VfxCategory.Rts;

        private static int Index(VfxCategory category)
        {
            var index = (int)category;
            return index < 0 || index >= VfxCategoryCaps.CategoryCount ? 0 : index;
        }
    }
}
