using UnityEngine;

namespace Zombera.Vfx.Runtime
{
    /// <summary>Per-prefab pool of deactivated instances. Growth is capped at the definition's max.</summary>
    public sealed class VfxPool
    {
        private readonly GameObject _prefab;
        private readonly Transform _root;
        private readonly VfxInstance[] _idle;
        private readonly int _max;
        private readonly VfxVariant _variant;
        private int _idleCount;
        private int _created;

        public VfxPool(GameObject prefab, Transform root, int prewarm, int max)
            : this(prefab, root, prewarm, max, VfxVariant.Full)
        {
        }

        public VfxPool(GameObject prefab, Transform root, int prewarm, int max, VfxVariant variant)
        {
            _prefab = prefab;
            _root = root;
            _max = max < 1 ? 1 : max;
            _variant = variant;
            _idle = new VfxInstance[_max];
            Lifetime = VfxInstance.MeasureLifetime(prefab);

            var warm = prewarm < 0 ? 0 : prewarm > _max ? _max : prewarm;
            for (var i = 0; i < warm; i++)
            {
                var instance = Create();
                if (instance == null) break;
                Return(instance);
            }
        }

        public float Lifetime { get; }

        public VfxVariant Variant => _variant;

        public int Created => _created;

        public int IdleCount => _idleCount;

        public VfxInstance Get()
        {
            if (_idleCount > 0)
            {
                var instance = _idle[--_idleCount];
                _idle[_idleCount] = null;
                return instance;
            }

            return _created < _max ? Create() : null;
        }

        public void Release(VfxInstance instance)
        {
            if (instance == null) return;
            Return(instance);
        }

        public void Clear()
        {
            for (var i = 0; i < _idleCount; i++)
            {
                if (_idle[i] == null) continue;
                Object.Destroy(_idle[i].GameObject);
                _idle[i] = null;
            }

            _idleCount = 0;
            _created = 0;
        }

        private VfxInstance Create()
        {
            if (_prefab == null) return null;

            var gameObject = Object.Instantiate(_prefab, _root);
            gameObject.name = _prefab.name;
            var instance = new VfxInstance(gameObject, _variant);
            instance.Owner = this;
            _created++;
            return instance;
        }

        private void Return(VfxInstance instance)
        {
            instance.Stop();
            if (_idleCount < _idle.Length)
            {
                _idle[_idleCount++] = instance;
                return;
            }

            Object.Destroy(instance.GameObject);
        }
    }
}
