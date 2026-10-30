#region

using System;
using System.Collections.Generic;
#if UNITY_EDITOR
using UnityEditor;
#endif
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using Zombera.Combat;
using Zombera.Core;
using Random = UnityEngine.Random;

#endregion

namespace Zombera.Characters
{
    public sealed partial class PlayerAnimationController
    {
        private static class ClipMatchHelper
        {
            public static bool ContainsAny(string value, params string[] tokens)
            {
                if (string.IsNullOrEmpty(value) || tokens == null) return false;

                var normalizedValue = value.ToLowerInvariant();

                foreach (var token in tokens)
                    if (!string.IsNullOrEmpty(token) && normalizedValue.Contains(token.ToLowerInvariant()))
                        return true;

                return false;
            }

            public static AnimationClip FindBestMatchingClip(AnimationClip[] clips, string desiredName,
                bool skipPreviewClips)
            {
                if (clips == null || clips.Length == 0) return null;

                var hasDesiredName = !string.IsNullOrWhiteSpace(desiredName);
                AnimationClip fallback = null;

                foreach (var clip in clips)
                {
                    if (clip == null) continue;

                    if (skipPreviewClips && clip.name.StartsWith("__preview__", StringComparison.OrdinalIgnoreCase))
                        continue;

                    fallback ??= clip;

                    if (hasDesiredName && string.Equals(clip.name, desiredName, StringComparison.OrdinalIgnoreCase))
                        return clip;
                }

                if (hasDesiredName)
                    foreach (var clip in clips)
                    {
                        if (clip == null) continue;

                        if (skipPreviewClips &&
                            clip.name.StartsWith("__preview__", StringComparison.OrdinalIgnoreCase))
                            continue;

                        if (clip.name.IndexOf(desiredName, StringComparison.OrdinalIgnoreCase) >= 0) return clip;
                    }

                return fallback;
            }
        }
    }
}