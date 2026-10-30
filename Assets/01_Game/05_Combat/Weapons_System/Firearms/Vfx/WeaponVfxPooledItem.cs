using UnityEngine;
using UnityEngine.Pool;

namespace Zombera.Combat
{
    public enum WeaponVfxKind
    {
        MuzzleFlash = 0,
        Tracer = 1,
        ImpactDust = 2,
        ImpactBlood = 3
    }

    /// <summary>
    ///     One pooled firearm VFX instance. It counts its own lifetime down in <see cref="Update" /> and
    ///     returns itself to the pool that created it - no coroutine and no per-shot allocation.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class WeaponVfxPooledItem : MonoBehaviour
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int LegacyColorId = Shader.PropertyToID("_Color");

        private ObjectPool<WeaponVfxPooledItem> _pool;
        private WeaponVfxPool _owner;
        private WeaponVfxKind _kind;
        private Transform _transform;
        private Renderer _renderer;
        private Light _light;
        private LineRenderer _line;
        private MaterialPropertyBlock _block;
        private Camera _camera;
        private Color _tint = Color.white;
        private float _life;
        private float _visualLife;
        private float _visualTotal;
        private float _lightLife;
        private float _startScale;
        private float _endScale;
        private bool _billboard;
        private bool _lightHeld;

        private void Awake()
        {
            _transform = transform;
            if (_block == null) _block = new MaterialPropertyBlock();
        }

        internal void Configure(
            WeaponVfxPool owner,
            ObjectPool<WeaponVfxPooledItem> pool,
            WeaponVfxKind kind,
            Renderer renderer,
            LineRenderer line,
            Light light,
            bool billboard)
        {
            _owner = owner;
            _pool = pool;
            _kind = kind;
            _renderer = renderer;
            _line = line;
            _light = light;
            _billboard = billboard;
            _transform = transform;
            if (_block == null) _block = new MaterialPropertyBlock();

            if (_renderer != null) _renderer.enabled = false;
            if (_line != null) _line.enabled = false;
            if (_light != null) _light.enabled = false;
        }

        internal void PlayMuzzle(WeaponVfxSettings settings, Vector3 position, Vector3 forward, Camera camera)
        {
            _kind = WeaponVfxKind.MuzzleFlash;
            _camera = camera;
            _transform.position = position;
            ApplyMuzzleRotation(position, forward, camera);

            var scale = Mathf.Max(0.001f, settings.muzzleScale);
            _transform.localScale = new Vector3(scale, scale, scale);

            _visualTotal = Mathf.Max(0.001f, settings.muzzleFlashSeconds);
            _visualLife = _visualTotal;
            _lightLife = Mathf.Max(0f, settings.muzzleLightSeconds);
            _life = Mathf.Max(_visualTotal, _lightLife);

            if (_renderer != null) _renderer.enabled = true;
            EnableLight(settings);
        }

        internal void PlayTracer(WeaponVfxSettings settings, Vector3 start, Vector3 end)
        {
            _kind = WeaponVfxKind.Tracer;
            _life = Mathf.Max(0.001f, settings.tracerSeconds);
            if (_line == null) return;

            _line.useWorldSpace = true;
            _line.positionCount = 2;
            _line.SetPosition(0, start);
            _line.SetPosition(1, end);
            _line.widthMultiplier = Mathf.Max(0.001f, settings.tracerWidth);
            _line.startColor = settings.tracerColor;
            _line.endColor = settings.tracerColor;
            _line.enabled = true;
        }

        internal void PlayImpact(WeaponVfxSettings settings, Vector3 point, Vector3 normal, bool blood, Camera camera)
        {
            _kind = blood ? WeaponVfxKind.ImpactBlood : WeaponVfxKind.ImpactDust;
            _camera = camera;
            _billboard = true;
            _tint = blood ? settings.bloodColor : settings.dustColor;

            var scale = Mathf.Max(0.01f, blood ? settings.bloodScale : settings.impactScale);
            _startScale = scale * 0.35f;
            _endScale = scale * 1.35f;
            _visualTotal = Mathf.Max(0.01f, blood ? settings.bloodSeconds : settings.impactSeconds);
            _life = _visualTotal;

            _transform.position = point + normal * 0.01f;
            _transform.localScale = new Vector3(_startScale, _startScale, _startScale);
            if (normal.sqrMagnitude > 0.000001f && camera == null)
                _transform.rotation = Quaternion.LookRotation(-normal, Vector3.up);
            if (_renderer != null) _renderer.enabled = true;
            ApplyFade(1f);
        }

        private void Update()
        {
            if (_life <= 0f) return;

            var deltaTime = Time.deltaTime;
            _life -= deltaTime;

            if (_kind == WeaponVfxKind.MuzzleFlash) UpdateMuzzle(deltaTime);
            else if (_kind == WeaponVfxKind.ImpactDust || _kind == WeaponVfxKind.ImpactBlood) UpdateImpact();

            if (_life <= 0f) ReturnToPool();
        }

        private void UpdateMuzzle(float deltaTime)
        {
            UpdateBillboard();
            if (_visualLife > 0f)
            {
                _visualLife -= deltaTime;
                if (_visualLife <= 0f && _renderer != null) _renderer.enabled = false;
            }

            if (_lightLife <= 0f) return;
            _lightLife -= deltaTime;
            if (_lightLife <= 0f) DisableLight();
        }

        private void UpdateImpact()
        {
            UpdateBillboard();
            var remaining = _visualTotal > 0f ? Mathf.Clamp01(_life / _visualTotal) : 0f;
            var scale = Mathf.Lerp(_startScale, _endScale, 1f - remaining);
            _transform.localScale = new Vector3(scale, scale, scale);
            ApplyFade(remaining);
        }

        private void UpdateBillboard()
        {
            if (!_billboard || _camera == null) return;

            var toCamera = _camera.transform.position - _transform.position;
            if (toCamera.sqrMagnitude < 0.000001f) return;
            _transform.rotation = Quaternion.LookRotation(toCamera, Vector3.up);
        }

        private void ApplyMuzzleRotation(Vector3 position, Vector3 forward, Camera camera)
        {
            if (_billboard && camera != null)
            {
                var toCamera = camera.transform.position - position;
                if (toCamera.sqrMagnitude > 0.000001f)
                {
                    _transform.rotation = Quaternion.LookRotation(toCamera, Vector3.up);
                    return;
                }
            }

            if (forward.sqrMagnitude > 0.000001f)
                _transform.rotation = Quaternion.LookRotation(forward, Vector3.up);
        }

        private void EnableLight(WeaponVfxSettings settings)
        {
            if (_light == null) return;

            _light.color = settings.muzzleColor;
            _light.intensity = settings.muzzleLightIntensity;
            _light.range = settings.muzzleLightRange;
            _lightHeld = _lightLife > 0f && _owner != null && _owner.TryAcquireMuzzleLight();
            _light.enabled = _lightHeld;
        }

        private void DisableLight()
        {
            if (_lightHeld)
            {
                _lightHeld = false;
                if (_owner != null) _owner.ReleaseMuzzleLight();
            }

            if (_light != null) _light.enabled = false;
        }

        private void ApplyFade(float alpha)
        {
            if (_renderer == null || _block == null) return;

            var tint = _tint;
            tint.a *= Mathf.Clamp01(alpha);
            _block.SetColor(BaseColorId, tint);
            _block.SetColor(LegacyColorId, tint);
            _renderer.SetPropertyBlock(_block);
        }

        private void ReturnToPool()
        {
            _life = 0f;
            DisableLight();
            if (_pool == null)
            {
                gameObject.SetActive(false);
                return;
            }

            _pool.Release(this);
        }

        private void OnDisable()
        {
            _life = 0f;
            DisableLight();
            if (_renderer != null) _renderer.enabled = false;
            if (_line != null) _line.enabled = false;
        }
    }
}
