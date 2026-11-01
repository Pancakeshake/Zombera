#region

using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Serialization;

#endregion

// ReSharper disable MemberCanBePrivate.Global

namespace Zombera.BuildingSystem
{
    /// <summary>
    ///     Attach to the door panel (the swinging mesh child) of a door wall prefab.
    ///     Call Toggle() to open or close. Swings the door pivot around the Y axis.
    ///     Setup in prefab:
    ///     SM_DoorWall_A  (root — has StructureHealth, MeshCollider)
    ///     └─ DoorPanel   (child mesh — add this component HERE, no other colliders needed)
    ///     If your door panel is not a separate child yet:
    ///     1. Select the door wall prefab → Open Prefab
    ///     2. Create an empty child named "DoorPanel"
    ///     3. Move the door mesh into "DoorPanel"
    ///     4. Add DoorController to "DoorPanel"
    /// </summary>
    /// <remarks>
    ///     THIS IS THE ONLY DOOR IMPLEMENTATION on generated buildings. It replaced
    ///     <c>DoorScript.Door</c> (Free Wood Door Pack), which the generator used to instantiate and which
    ///     could only be driven through <c>ThirdPartyDoorBridge</c> — a separate assembly that reached a
    ///     private <c>DoorOpenAngle</c> field BY REFLECTION. The third-party component's only capability
    ///     this class lacked was a settable swing direction, and its price was an unused
    ///     <c>AudioSource</c> on every door leaf plus the whole adapter assembly. Both are gone.
    /// </remarks>
    public sealed class DoorController : MonoBehaviour
    {
        [Header("Swing")]
        [Tooltip("Degrees to rotate open around local Y axis. Sign is applied through openAngleSign.")]
        [SerializeField]
        private float openAngle = 90f;

        [Tooltip("Which way the leaf swings. The generator picks it per door so the leaf opens away from " +
                 "its own wall rather than into it. -1 mirrors the swing; only the sign matters.")]
        [SerializeField]
        private int openAngleSign = 1;

        [SerializeField] [Min(0.05f)] private float swingDuration = 0.25f;

        [Header("State")] [FormerlySerializedAs("StartsOpen")] [SerializeField]
        private bool startsOpen;

        [Tooltip("v1 lock source: a locked leaf never opens by E or by click-path auto-open.")]
        [SerializeField]
        private bool _startsLocked;

        [Header("Audio")]
        [Tooltip("Optional. Played through an AudioSource already on this object — none is added if absent.")]
        [SerializeField]
        private AudioClip openClip;

        [Tooltip("Optional. Played through an AudioSource already on this object — none is added if absent.")]
        [SerializeField]
        private AudioClip closeClip;

        private Quaternion _closedRot;
        private Quaternion _openRot;
        private bool _closedRotCaptured;
        private Coroutine _swingCoroutine;
        private AudioSource _audioSource;

        // ── Runtime state ──────────────────────────────────────────────────
        // ReSharper disable once UnusedMember.Global
        public bool IsOpen { get; private set; }

        /// <summary>
        ///     Raised whenever the open/closed state changes. <see cref="DoorBlocker" /> uses this instead of
        ///     polling <see cref="IsOpen" /> every frame — a streamed city holds hundreds of doors and a door
        ///     only changes state when someone interacts with it.
        /// </summary>
        public event Action<bool> OpenStateChanged;

        /// <summary>+1 or -1. The generator sets this; 0 is treated as +1.</summary>
        public int SwingSign => openAngleSign >= 0 ? 1 : -1;

        /// <summary>Lock flag read by the registry when this leaf binds to a house door. No prefab sets it in v1.</summary>
        public bool IsLocked => _startsLocked;

        private void Awake()
        {
            _audioSource = GetComponent<AudioSource>();
            RebuildRotations();

            if (startsOpen)
            {
                transform.localRotation = _openRot;
                IsOpen = true;
            }
        }

        /// <summary>
        ///     Recomputes the closed/open targets. <see cref="SetSwingSign" /> must call this, otherwise a
        ///     sign applied after <c>Awake</c> would keep swinging to the stale angle.
        /// </summary>
        /// <remarks>
        ///     The closed pose is captured ONCE. Re-reading <c>transform.localRotation</c> on a later call
        ///     would record an already-open door as its closed state — the same stale-baseline trap that
        ///     <c>PlayerSpawnWiringService.CapturePreWorldDisplayState</c> documents for the gameplay camera.
        /// </remarks>
        private void RebuildRotations()
        {
            if (!_closedRotCaptured)
            {
                _closedRot = transform.localRotation;
                _closedRotCaptured = true;
            }

            _openRot = _closedRot * Quaternion.Euler(0f, openAngle * SwingSign, 0f);
        }

        /// <summary>Sets the swing direction and rebuilds the targets. Safe to call from editor tooling.</summary>
        public void SetSwingSign(int sign)
        {
            openAngleSign = sign < 0 ? -1 : 1;
            RebuildRotations();
        }

        /// <summary>Opens or closes the door. Safe to call from any context.</summary>
        public void Toggle()
        {
            // A coroutine cannot start on an inactive leaf. Keep the state and pose right without one; no swing, no clip.
            if (!isActiveAndEnabled)
            {
                SetOpenImmediate(!IsOpen);
                OpenStateChanged?.Invoke(IsOpen);
                return;
            }

            if (_swingCoroutine != null)
                StopCoroutine(_swingCoroutine);

            IsOpen = !IsOpen;
            PlaySwingClip();
            _swingCoroutine = StartCoroutine(Swing(IsOpen ? _openRot : _closedRot));
            OpenStateChanged?.Invoke(IsOpen);
        }

        // ReSharper disable once UnusedMember.Global
        public void Open()
        {
            if (!IsOpen) Toggle();
        }

        // ReSharper disable once UnusedMember.Global
        public void Close()
        {
            if (IsOpen) Toggle();
        }

        /// <summary>
        ///     Snaps the leaf to a state with no swing. Used when a chunk is rented and the registry already holds an
        ///     open door; no event is raised because the persistent blocker, not this leaf, owns the NavMesh carve.
        /// </summary>
        public void SetOpenImmediate(bool open)
        {
            if (_swingCoroutine != null)
            {
                StopCoroutine(_swingCoroutine);
                _swingCoroutine = null;
            }

            RebuildRotations();
            IsOpen = open;
            transform.localRotation = open ? _openRot : _closedRot;
        }

        private void PlaySwingClip()
        {
            if (_audioSource == null) return;

            var clip = IsOpen ? openClip : closeClip;
            if (clip == null) return;

            _audioSource.clip = clip;
            _audioSource.Play();
        }

        private IEnumerator Swing(Quaternion target)
        {
            var start = transform.localRotation;
            var elapsed = 0f;

            while (elapsed < swingDuration)
            {
                elapsed += Time.deltaTime;
                transform.localRotation = Quaternion.Slerp(start, target, elapsed / swingDuration);
                yield return null;
            }

            transform.localRotation = target;
            _swingCoroutine = null;
        }
    }
}
