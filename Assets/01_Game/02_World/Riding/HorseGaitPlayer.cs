// Scope: plays the five gait clips through a PlayableGraph mixer on the horse's own Animator, with no controller asset.
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using Zombera.Characters;
using Zombera.Riding;

namespace Zombera.World.Riding
{
    /// <summary>
    ///     Builds an <see cref="AnimationMixerPlayable" /> from the five gait clips and blends their weights from
    ///     the horse's speed between its own gait speeds (<see cref="GaitBlend" />). Playback rate is speed divided by each clip's own ground speed, so the hooves track
    ///     the terrain instead of skating. The horse's own Animator is re-found with a retry interval while the
    ///     reference is missing or dies, never the seated rider's. Unset clips are skipped silently, so a clipless
    ///     placeholder still runs.
    /// </summary>
    public sealed class HorseGaitPlayer : MonoBehaviour
    {
        private const int ClipCount = GaitBlend.ClipCount;
        private const int IdleIndex = 0;
        private const float MinPlaybackRate = 0.25f;
        private const float MaxPlaybackRate = 3f;
        private const float MinSpeed = 0.0001f;
        private const float AnimatorRetryInterval = 1f;

        [SerializeField] private Animator _animator;
        [SerializeField] private AnimationClip _idleClip;
        [SerializeField] private AnimationClip _walkClip;
        [SerializeField] private AnimationClip _trotClip;
        [SerializeField] private AnimationClip _canterClip;
        [SerializeField] private AnimationClip _gallopClip;

        [Header("Clip ground speeds")]
        [SerializeField] private float _walkClipSpeed = 1.8f;
        [SerializeField] private float _trotClipSpeed = 4f;
        [SerializeField] private float _canterClipSpeed = 7.5f;
        [SerializeField] private float _gallopClipSpeed = 13f;

        private readonly float[] _weights = new float[ClipCount];

        private RideableHorse _horse;
        private GaitAnimatorLookup<Animator> _animatorLookup;
        private PlayableGraph _graph;
        private AnimationMixerPlayable _mixer;
        private AnimationClipPlayable[] _clips;
        private bool _skipped;

        private void OnEnable()
        {
            _horse = GetComponent<RideableHorse>();
            ResolveAnimator();
            TryCreateGraph();
        }

        private void Update()
        {
            if (!_graph.IsValid())
            {
                ResolveAnimator();
                TryCreateGraph();
                return;
            }

            if (_animator == null)
            {
                DestroyGraph();
                return;
            }

            var horse = _horse;
            ApplyGaitBlend(horse != null ? horse.Speed : 0f);
        }

        /// <summary>Resolves the horse's Animator through the retry-gated lookup and warns once if none exists.</summary>
        private void ResolveAnimator()
        {
            var lookup = _animatorLookup;
            if (lookup == null)
            {
                lookup = new GaitAnimatorLookup<Animator>(FindHorseAnimator, IsAnimatorAlive, AnimatorRetryInterval);
                _animatorLookup = lookup;
            }

            if (lookup.TryResolve(Time.unscaledTime, out var found)) _animator = found;

            if (lookup.ConsumeMissingWarning())
            {
                Debug.LogWarning("[Riding] HorseGaitPlayer on '" + name +
                                 "': no horse Animator found; gait clips will not play.", this);
            }
        }

        /// <summary>The serialized Animator, else the first child Animator that is not the seated rider's.</summary>
        private Animator FindHorseAnimator()
        {
            if (_animator != null) return _animator;

            var animators = GetComponentsInChildren<Animator>(true);
            for (var i = 0; i < animators.Length; i++)
            {
                if (animators[i].GetComponentInParent<Unit>() == null) return animators[i];
            }

            return null;
        }

        private static bool IsAnimatorAlive(Animator animator)
        {
            return animator != null;
        }

        private void OnDisable()
        {
            DestroyGraph();
        }

        private void OnDestroy()
        {
            DestroyGraph();
        }

        private void TryCreateGraph()
        {
            if (_graph.IsValid() || _skipped) return;
            if (_animator == null) return;
            if (!HasAllClips())
            {
                _skipped = true;
                return;
            }

            _graph = PlayableGraph.Create("HorseGaitPlayer");
            _graph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
            var output = AnimationPlayableOutput.Create(_graph, "HorseGait", _animator);
            _mixer = AnimationMixerPlayable.Create(_graph, ClipCount);
            _clips = new AnimationClipPlayable[ClipCount];
            _clips[0] = CreateClipPlayable(_idleClip);
            _clips[1] = CreateClipPlayable(_walkClip);
            _clips[2] = CreateClipPlayable(_trotClip);
            _clips[3] = CreateClipPlayable(_canterClip);
            _clips[4] = CreateClipPlayable(_gallopClip);

            for (var i = 0; i < ClipCount; i++)
            {
                _graph.Connect(_clips[i], 0, _mixer, i);
                _mixer.SetInputWeight(i, 0f);
            }

            output.SetSourcePlayable(_mixer);
            _graph.Play();
        }

        private AnimationClipPlayable CreateClipPlayable(AnimationClip clip)
        {
            var playable = AnimationClipPlayable.Create(_graph, clip);
            playable.SetApplyFootIK(false);
            return playable;
        }

        private bool HasAllClips()
        {
            return _idleClip != null
                   && _walkClip != null
                   && _trotClip != null
                   && _canterClip != null
                   && _gallopClip != null;
        }

        /// <summary>
        ///     Blends the two adjacent gaits between the horse's own gait speeds, so a held gait plays one clip,
        ///     then writes every weight and a rate of speed / clip ground speed. Gallop's anchor is its clip speed.
        /// </summary>
        private void ApplyGaitBlend(float speed)
        {
            var tuning = _horse != null ? _horse.Tuning : null;
            if (tuning != null)
                GaitBlend.Weights(speed, tuning.WalkSpeed, tuning.TrotSpeed, tuning.CanterSpeed, _gallopClipSpeed, _weights);
            else
                GaitBlend.Weights(speed, _walkClipSpeed, _trotClipSpeed, _canterClipSpeed, _gallopClipSpeed, _weights);

            for (var i = 0; i < ClipCount; i++)
            {
                _mixer.SetInputWeight(i, _weights[i]);
                _clips[i].SetSpeed(ClipRate(i, speed));
            }
        }

        private float ClipRate(int index, float speed)
        {
            if (index == IdleIndex) return 1f;

            var nominal = NominalSpeed(index);
            if (nominal <= MinSpeed) return 1f;

            return Mathf.Clamp(speed / nominal, MinPlaybackRate, MaxPlaybackRate);
        }

        private float NominalSpeed(int index)
        {
            switch (index)
            {
                case 1: return _walkClipSpeed;
                case 2: return _trotClipSpeed;
                case 3: return _canterClipSpeed;
                case 4: return _gallopClipSpeed;
                default: return 0f;
            }
        }

        private void DestroyGraph()
        {
            if (_graph.IsValid()) _graph.Destroy();

            _clips = null;
            _skipped = false;
        }
    }
}
