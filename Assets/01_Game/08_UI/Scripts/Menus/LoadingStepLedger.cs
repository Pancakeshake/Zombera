// LoadingStepLedger.cs
// Owns the loading screen's STEP view: which step is running, how long it has been running, and the
// steps already finished with their durations.
//
// WHY THIS EXISTS. The loading bar could say "Activating world scene..." and nothing else for minutes,
// because that one status string was all the screen ever held. A frozen bar is indistinguishable from a
// hung program, and the step that consumes the time is exactly the one you cannot see. Recording each
// step with its duration turns the screen into a ledger: the LAST COMPLETED line says where the time
// went, and a visibly counting elapsed time proves the program is still alive.
//
// KEPT OUT OF LoadingScreenOverlay ON PURPOSE. The overlay is an already-oversized file (770 lines), so
// this responsibility lives in its own type instead of growing it. It is also pure C# with no UnityEngine
// dependency beyond nothing at all, which makes it testable without entering play mode.
//
// IT NEVER DERIVES A STEP FROM SetProgress's STATUS STRING. Status strings are updated every poll with
// text like "Building nav mesh... 4s", and treating each as a new step would fill the list with
// near-duplicate noise. A step is started EXPLICITLY, and status text is the step's live detail.

using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Zombera.UI.Menus
{
    /// <summary>Tracks the current loading step, its elapsed time, and recently completed steps.</summary>
    public sealed class LoadingStepLedger
    {
        /// <summary>How many completed steps the screen shows. Oldest are dropped first.</summary>
        public const int MaxCompletedLines = 5;

        /// <summary>
        ///     Steps shorter than this are not recorded. A step measured over a single frame is noise, and a
        ///     list full of 0.0s entries hides the one long step the reader is looking for.
        /// </summary>
        private const float MinimumRecordedSeconds = 0.25f;

        private readonly List<string> _completed = new(MaxCompletedLines + 1);
        private readonly StringBuilder _builder = new(256);

        private string _current = "Loading...";
        private string _detail;
        private float _startedAt;
        private float _sessionStartedAt;
        private bool _running;

        /// <summary>The label of the step that is running now.</summary>
        public string Current => _current;

        /// <summary>Starts a fresh session; clears the ledger so one load cannot inherit another's steps.</summary>
        public void Reset(string initialLabel, float now)
        {
            _completed.Clear();
            _current = string.IsNullOrEmpty(initialLabel) ? "Loading..." : initialLabel;
            _detail = null;
            _startedAt = now;
            _sessionStartedAt = now;
            _running = true;
        }

        /// <summary>
        ///     Ends the current step and starts <paramref name="label" />.
        /// </summary>
        /// <remarks>
        ///     Repeating the same label is a no-op rather than a second step: callers legitimately re-assert
        ///     the current step (for example when polling), and that must not split one step into many.
        /// </remarks>
        public void Begin(string label, float now)
        {
            if (string.IsNullOrEmpty(label) || string.Equals(label, _current))
            {
                _running = true;
                return;
            }

            if (_running)
                RecordCompleted(_current, now - _startedAt);

            _current = label;
            _detail = null;
            _startedAt = now;
            _running = true;
        }

        /// <summary>
        ///     Sets the live detail shown beside the current step - "8 tiles queued", "player provisional".
        ///     Detail is not a step: it changes freely and is never recorded.
        /// </summary>
        public void SetDetail(string detail)
        {
            _detail = string.IsNullOrWhiteSpace(detail) ? null : detail.Trim();
        }

        /// <summary>Elapsed seconds on the current step.</summary>
        public float ElapsedSeconds(float now)
        {
            if (!_running) return 0f;

            var elapsed = now - _startedAt;
            return elapsed > 0f ? elapsed : 0f;
        }

        /// <summary>
        ///     Total seconds since this loading session began, across every step.
        /// </summary>
        /// <remarks>
        ///     This is the number a player actually cares about, and the only one that cannot be misread: a step
        ///     counter restarts at each step, so a long run of short steps looks fast while the whole load is
        ///     slow. It freezes during a blocked main thread exactly like the step counter, because nothing can
        ///     repaint then - but its value after the block is the true cost.
        /// </remarks>
        public float TotalSeconds(float now)
        {
            var total = now - _sessionStartedAt;
            return total > 0f ? total : 0f;
        }

        /// <summary>Total load time, as m:ss.s past a minute and n.ns below it.</summary>
        public string DescribeTotal(float now)
        {
            var total = TotalSeconds(now);
            var minutes = (int)(total / 60f);
            var seconds = total - minutes * 60f;

            if (minutes <= 0)
                return seconds.ToString("F1", CultureInfo.InvariantCulture) + "s";

            return minutes.ToString(CultureInfo.InvariantCulture) + ":" +
                   seconds.ToString("00.0", CultureInfo.InvariantCulture);
        }

        /// <summary>
        ///     The line under the bar: current step, elapsed seconds, and the live detail when there is one.
        /// </summary>
        public string DescribeCurrent(float now)
        {
            var elapsed = ElapsedSeconds(now);

            _builder.Clear();
            _builder.Append(_current)
                .Append("  ")
                .Append(elapsed.ToString("F1", CultureInfo.InvariantCulture))
                .Append('s');

            if (_detail != null)
                _builder.Append("  -  ").Append(_detail);

            return _builder.ToString();
        }

        /// <summary>Completed steps, newest first, one per line. Empty until a step has finished.</summary>
        public string DescribeCompleted()
        {
            if (_completed.Count == 0) return string.Empty;

            _builder.Clear();
            for (var i = _completed.Count - 1; i >= 0; i--)
            {
                if (i < _completed.Count - 1) _builder.Append('\n');
                _builder.Append(_completed[i]);
            }

            return _builder.ToString();
        }

        private void RecordCompleted(string label, float seconds)
        {
            if (seconds < MinimumRecordedSeconds) return;

            _completed.Add(label + "  " + seconds.ToString("F1", CultureInfo.InvariantCulture) + "s");

            while (_completed.Count > MaxCompletedLines)
                _completed.RemoveAt(0);
        }
    }
}
