using System.Collections.Generic;
using UnityEngine;
using Zombera.Visibility;

namespace Zombera.World.Traffic
{
    /// <summary>
    ///     Caches one pooled instance's renderers (all LODs and wheels) and its animator once at bind time,
    ///     then applies the gate's hidden flag with <see cref="Renderer.forceRenderingOff" /> and
    ///     <see cref="AnimatorCullingMode.CullCompletely" />. Never deactivates the instance, so transforms
    ///     and animation parameter writes keep running while the agent is hidden.
    /// </summary>
    public sealed class AgentVisualView
    {
        private readonly GameObject _root;
        private readonly Transform _excludedSubtree;
        private Renderer[] _renderers = System.Array.Empty<Renderer>();
        private Animator _animator;
        private AnimatorCullingMode _restoreCullingMode;
        private bool _hidden;

        /// <param name="root">The pooled instance root.</param>
        /// <param name="excludedSubtree">
        ///     Optional child whose renderers are not owned by this view (a bike's attached rider), so hiding
        ///     the bike can never hide or show the rider.
        /// </param>
        public AgentVisualView(GameObject root, Transform excludedSubtree = null)
        {
            _root = root;
            _excludedSubtree = excludedSubtree;
            Refresh();
        }

        /// <summary>True while the gated renderers are off.</summary>
        public bool IsHidden => _hidden;

        /// <summary>
        ///     Re-reads the renderers and animator. Called on bind/take so a body built (or rebuilt) after the
        ///     previous bind is cached; the instance is left visible first, so a remembered pose never leaks
        ///     into the next owner.
        /// </summary>
        public void Refresh()
        {
            SetHidden(false);
            if (_root == null)
            {
                _renderers = System.Array.Empty<Renderer>();
                _animator = null;
                return;
            }

            _renderers = CollectRenderers();
            _animator = FindAnimator();
        }

        /// <summary>Applies the gate's answer. Call only on a flip; a repeated value costs one compare.</summary>
        public void SetHidden(bool hidden)
        {
            if (_hidden == hidden) return;

            _hidden = hidden;
            if (hidden)
            {
                HideRenderers();
                HideAnimator();
                return;
            }

            ShowRenderers();
            ShowAnimator();
        }

        /// <summary>Pool return: always leaves the instance visible and drops the gate's state for the id.</summary>
        public void Release(IAgentVisualGate gate, AgentVisualKind kind, int agentId)
        {
            SetHidden(false);
            gate?.Forget(kind, agentId);
        }

        private Renderer[] CollectRenderers()
        {
            var found = _root.GetComponentsInChildren<Renderer>(true);
            if (_excludedSubtree == null) return found;

            var kept = new List<Renderer>(found.Length);
            for (var i = 0; i < found.Length; i++)
            {
                var renderer = found[i];
                if (renderer != null && !IsExcluded(renderer.transform)) kept.Add(renderer);
            }

            return kept.ToArray();
        }

        private Animator FindAnimator()
        {
            var animators = _root.GetComponentsInChildren<Animator>(true);
            for (var i = 0; i < animators.Length; i++)
            {
                var animator = animators[i];
                if (animator == null || IsExcluded(animator.transform)) continue;
                return animator;
            }

            return null;
        }

        private bool IsExcluded(Transform candidate)
        {
            return _excludedSubtree != null &&
                   (candidate == _excludedSubtree || candidate.IsChildOf(_excludedSubtree));
        }

        private void HideRenderers()
        {
            for (var i = 0; i < _renderers.Length; i++)
            {
                if (_renderers[i] != null) _renderers[i].forceRenderingOff = true;
            }
        }

        private void ShowRenderers()
        {
            for (var i = 0; i < _renderers.Length; i++)
            {
                if (_renderers[i] != null) _renderers[i].forceRenderingOff = false;
            }
        }

        private void HideAnimator()
        {
            if (_animator == null) return;

            _restoreCullingMode = _animator.cullingMode;
            _animator.cullingMode = AnimatorCullingMode.CullCompletely;
        }

        private void ShowAnimator()
        {
            if (_animator != null) _animator.cullingMode = _restoreCullingMode;
        }
    }
}
