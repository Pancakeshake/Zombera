using UnityEngine;

namespace Zombera.Audio
{
    /// <summary>
    ///     Keeps the single existing <see cref="AudioListener" /> on the gameplay camera without moving the
    ///     listener's owner in the [GameManager] prefab. Put this on the listener object.
    /// </summary>
    [AddComponentMenu("Zombera/Audio/Audio Listener Follow")]
    public sealed class AudioListenerFollow : MonoBehaviour
    {
        private const float CameraResolveInterval = 1f;

        [SerializeField] private Camera _target;

        private float _nextCameraResolveTime;

        private void LateUpdate()
        {
            if (_target == null && Time.time >= _nextCameraResolveTime)
            {
                _target = Camera.main;
                _nextCameraResolveTime = Time.time + CameraResolveInterval;
            }

            if (_target == null) return;
            var targetTransform = _target.transform;
            transform.position = targetTransform.position;
            transform.rotation = targetTransform.rotation;
        }
    }
}
