#region

using System;

#endregion

namespace Zombera.AI
{
    /// <summary>Which prefab family the zombie spawner draws bodies from.</summary>
    public enum ZombieBodySource
    {
        /// <summary>The old authored retopo prefabs. Now the explicit opt-out, not the default.</summary>
        Retopo = 0,

        /// <summary>UMA-baked civilian bodies from the runtime catalogue. The default source.</summary>
        UmaBaked = 1
    }

    /// <summary>
    ///     Reads the <c>-zombieBodies uma|retopo</c> command-line override, so an A/B run can switch body
    ///     sources without editing a scene.
    /// </summary>
    /// <remarks>
    ///     PURE PARSING, like <c>OutbreakGate.ParseCommandLine</c>: no Unity and no process. The caller passes
    ///     <c>Environment.GetCommandLineArgs()</c>; the Editor never reads it here. The one mutable piece is
    ///     <see cref="SessionOverride" />, which the Editor-only session bridge sets for a play test.
    ///
    ///     Both spellings are accepted, matched case-insensitively: <c>-zombieBodies uma</c> and
    ///     <c>-zombieBodies=uma</c>. The last well-formed occurrence wins; a missing value or an unknown value
    ///     is ignored, so a typo leaves the previous occurrence (and <see cref="Resolve" /> leaves the
    ///     serialized setting) in charge rather than guessing.
    ///
    ///     UMA IS THE DEFAULT. <see cref="Default" /> is <see cref="ZombieBodySource.UmaBaked" />, so a fresh
    ///     spawner asks for UMA bodies with nothing authored. The authored setting, the command line and
    ///     <see cref="SessionOverride" /> remain the escape hatches, and <see cref="ResolveEffective" /> adds
    ///     the one guard that matters: a missing/empty catalogue never silently selects UMA and then spawns
    ///     nothing.
    /// </remarks>
    public static class ZombieBodySourceOverride
    {
        /// <summary>Command-line flag; matched case-insensitively.</summary>
        public const string Flag = "-zombieBodies";

        /// <summary>
        ///     The source a spawner uses when nothing overrides it. UMA is the default so the retopo prefabs
        ///     are out of use unless a run explicitly asks for them.
        /// </summary>
        public const ZombieBodySource Default = ZombieBodySource.UmaBaked;

        private const string InlinePrefix = Flag + "=";

        /// <summary>
        ///     Play-test override that outranks the command line and the serialized setting. Null by default,
        ///     so a build with nothing set behaves exactly as before. The Editor session bridge repopulates it
        ///     after the domain reload that entering play mode triggers.
        /// </summary>
        public static ZombieBodySource? SessionOverride { get; set; }

        /// <summary>
        ///     Reads the last well-formed body-source override out of a process command-line argument array.
        ///     Returns false when the flag is absent, has no value, or carries an unknown value.
        /// </summary>
        public static bool TryParse(string[] args, out ZombieBodySource source)
        {
            source = ZombieBodySource.Retopo;

            if (args == null) return false;

            var found = false;

            for (var i = 0; i < args.Length; i++)
            {
                if (!TryParseAt(args, ref i, out var parsed)) continue;

                source = parsed;
                found = true;
            }

            return found;
        }

        /// <summary>
        ///     Parses the token at <paramref name="index" /> as either spelling. Advances the index past a spaced
        ///     value it consumed, so the value is not re-read as a token.
        /// </summary>
        private static bool TryParseAt(string[] args, ref int index, out ZombieBodySource source)
        {
            source = ZombieBodySource.Retopo;
            var token = args[index];
            if (token == null) return false;

            if (token.StartsWith(InlinePrefix, StringComparison.OrdinalIgnoreCase))
            {
                return TryParseValue(token.Substring(InlinePrefix.Length), out source);
            }

            if (!string.Equals(token, Flag, StringComparison.OrdinalIgnoreCase)) return false;
            if (index + 1 >= args.Length) return false;
            if (!TryParseValue(args[index + 1], out source)) return false;

            index++;
            return true;
        }

        /// <summary>
        ///     Precedence: <see cref="SessionOverride" />, then the command line, then the serialized setting.
        ///     The serialized value is never altered, so clearing the override restores the authored behaviour
        ///     exactly.
        /// </summary>
        public static ZombieBodySource Resolve(ZombieBodySource serialized, string[] args)
        {
            if (SessionOverride.HasValue) return SessionOverride.Value;

            return TryParse(args, out var parsed) ? parsed : serialized;
        }

        /// <summary>
        ///     Resolves the source the spawner will actually use, given how many spawnable bodies the
        ///     catalogue yielded. A UMA request with no catalogue (or no body that carries a
        ///     <c>ZombieController</c>) resolves to <see cref="ZombieBodySource.Retopo" />, so a missing bake
        ///     falls back to the old prefab instead of spawning nothing.
        /// </summary>
        /// <param name="serialized">The spawner's authored source setting.</param>
        /// <param name="args">Process command line, as <c>Environment.GetCommandLineArgs()</c> returns it.</param>
        /// <param name="availableBodyCount">Spawnable bodies the catalogue produced; 0 means none.</param>
        public static ZombieBodySource ResolveEffective(
            ZombieBodySource serialized,
            string[] args,
            int availableBodyCount)
        {
            if (Resolve(serialized, args) != ZombieBodySource.UmaBaked) return ZombieBodySource.Retopo;

            return availableBodyCount > 0 ? ZombieBodySource.UmaBaked : ZombieBodySource.Retopo;
        }

        private static bool TryParseValue(string raw, out ZombieBodySource source)
        {
            if (string.Equals(raw, "uma", StringComparison.OrdinalIgnoreCase))
            {
                source = ZombieBodySource.UmaBaked;
                return true;
            }

            if (string.Equals(raw, "retopo", StringComparison.OrdinalIgnoreCase))
            {
                source = ZombieBodySource.Retopo;
                return true;
            }

            source = ZombieBodySource.Retopo;
            return false;
        }
    }
}
