#if UNITY_EDITOR
// Editor-only A/B toggle for the zombie body source during a play test. The value is kept in
// SessionState, which survives the domain reload that entering play mode triggers, and mirrored
// into ZombieBodySourceOverride.SessionOverride. Nothing is ever saved to an asset, scene or prefab.
//
// Guarded by UNITY_EDITOR because tools/offline/uma-tests links this folder without a UnityEditor
// reference; the offline harness tests the pure precedence in ZombieBodySource.cs instead.

using System;
using UnityEditor;
using Zombera.AI;

namespace Zombera.Editor
{
    /// <summary>
    ///     Carries a play-test body-source choice across the play-mode domain reload: reads the
    ///     <see cref="SessionState" /> key on every domain load, and lets a CLI <c>eval</c> set it without
    ///     editing and saving a scene or prefab.
    /// </summary>
    [InitializeOnLoad]
    public static class ZombieBodySourceSessionBridge
    {
        /// <summary><see cref="SessionState" /> key; survives domain reloads for the rest of the Editor session.</summary>
        public const string Key = "Zombera.ZombieBodies";

        private const string Uma = "uma";
        private const string Retopo = "retopo";

        static ZombieBodySourceSessionBridge()
        {
            ZombieBodySourceOverride.SessionOverride = Parse(SessionState.GetString(Key, string.Empty));
        }

        /// <summary>
        ///     Sets the play-test override: <c>"uma"</c> or <c>"retopo"</c>; <c>""</c> or <c>null</c> clears it.
        ///     An unknown value is rejected and leaves the current override unchanged. Returns a one-line status.
        /// </summary>
        public static string Set(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                Apply(null);
                return "Zombie body source: session override cleared (command line, then serialized).";
            }

            var parsed = Parse(value);
            if (!parsed.HasValue) return "Zombie body source: rejected '" + value + "'; expected uma, retopo or empty.";

            Apply(parsed);
            return "Zombie body source: " + Describe(parsed.Value) + " via session override (not saved).";
        }

        /// <summary>One-line description of the current session override, if any.</summary>
        public static string Status()
        {
            var current = ZombieBodySourceOverride.SessionOverride;
            if (!current.HasValue) return "Zombie body source: no session override (command line, then serialized).";

            return "Zombie body source: " + Describe(current.Value) + " via session override.";
        }

        private static void Apply(ZombieBodySource? source)
        {
            ZombieBodySourceOverride.SessionOverride = source;

            if (source.HasValue) SessionState.SetString(Key, Describe(source.Value));
            else SessionState.EraseString(Key);
        }

        private static ZombieBodySource? Parse(string raw)
        {
            if (string.Equals(raw, Uma, StringComparison.OrdinalIgnoreCase)) return ZombieBodySource.UmaBaked;
            if (string.Equals(raw, Retopo, StringComparison.OrdinalIgnoreCase)) return ZombieBodySource.Retopo;

            return null;
        }

        private static string Describe(ZombieBodySource source)
        {
            return source == ZombieBodySource.UmaBaked ? Uma : Retopo;
        }
    }
}

#endif
