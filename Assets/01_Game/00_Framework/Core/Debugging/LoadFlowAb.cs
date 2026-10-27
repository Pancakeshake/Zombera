#region

using System;
using System.Collections.Generic;
using UnityEngine;

#endregion

namespace Zombera.Core
{
    /// <summary>
    ///     Runtime A/B switch for the load-flow fixes: <c>-loadflowOff &lt;ids&gt;</c>.
    /// </summary>
    /// <remarks>
    ///     Default is every fix ON, which is the combined fixed path. <c>-loadflowOff all</c> reproduces today's
    ///     code path for every fix; a comma list (<c>-loadflowOff F1,F4</c>) turns off only those. Ids are
    ///     compared case-insensitively, so <c>f1,f4</c> means the same thing. The command line is parsed once,
    ///     lazily on first use, and cached, so a gate costs one set lookup and never allocates per frame. The
    ///     single log line is written by that first parse, so every player log records which variant ran.
    ///     <para>
    ///         This class lives in <c>Zombera.Core</c> because every assembly the fixes touch (all five files are
    ///         in <c>Zombera.World</c>) already references Core through its asmdef; putting it anywhere else
    ///         would need a new assembly reference.
    ///     </para>
    /// </remarks>
    public static class LoadFlowAb
    {
        private const string Flag = "-loadflowOff";

        private static readonly HashSet<string> OffIds =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static bool _parsed;
        private static string _offLabel = "none";

        /// <summary>True unless <paramref name="fixId" /> was named by <c>-loadflowOff</c>.</summary>
        public static bool IsOn(string fixId)
        {
            EnsureParsed();

            if (string.IsNullOrEmpty(fixId)) return true;
            if (OffIds.Contains("all")) return false;

            return !OffIds.Contains(fixId.Trim());
        }

        private static void EnsureParsed()
        {
            if (_parsed) return;

            _parsed = true;
            Parse(System.Environment.GetCommandLineArgs());
            Debug.Log("[LoadFlowAb] off=" + _offLabel);
        }

        private static void Parse(string[] args)
        {
            if (args == null) return;

            var index = Array.IndexOf(args, Flag);

            // '-loadflowOff' as the last argument, or with no usable value, is malformed: leave every fix on.
            if (index < 0 || index + 1 >= args.Length) return;

            var value = args[index + 1];
            if (string.IsNullOrWhiteSpace(value) || value.StartsWith("-", StringComparison.Ordinal)) return;

            value = value.Trim();

            if (string.Equals(value, "all", StringComparison.OrdinalIgnoreCase))
            {
                OffIds.Add("all");
                _offLabel = "all";
                return;
            }

            var ids = new List<string>();
            foreach (var part in value.Split(','))
            {
                var id = part.Trim().ToUpperInvariant();
                if (id.Length == 0 || !OffIds.Add(id)) continue;

                ids.Add(id);
            }

            if (ids.Count > 0) _offLabel = string.Join(",", ids);
        }
    }
}
