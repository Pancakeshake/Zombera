#if UNITY_EDITOR
// LandscapingL3Probe.Finish.cs
// Every exit path lands here: restore the baseline, write the artifacts, clear the SessionState opt-in. It is
// deliberately one method pair, so "restore, then report" cannot drift between the completed, aborted and
// play-mode-exited cases.

using System;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor.Landscaping
{
    public static partial class LandscapingL3Probe
    {
        private static void FailBeforeRun(string reason)
        {
            _error = reason;
            _finished = true;
            _phase = Phase.Done;
            DestroyProbeRuntime();
            SessionState.SetBool(OptInKey, false);
            WriteReport(false, "precondition", "not-attempted");
            Debug.LogError("[LandscapingL3] " + reason);
        }

        private static void Finish(string outcome, bool aborted)
        {
            if (_finished)
                return;

            _finished = true;
            _nav?.Detach();

            if (_mainThreadRecorder.Valid)
                _mainThreadRecorder.Dispose();
            _recorderValid = false;

            var restore = "not-attempted";
            if (_baseline != null && _surface != null)
            {
                _step = StepRestore;
                try
                {
                    if (RestoreBaseline(_baseline, out var restoreError))
                    {
                        var post = HashTile();
                        _postHeightHash = post.height;
                        _postAlphaHash = post.alpha;
                        _postHeightSamples = post.heightSamples;
                        _postAlphaSamples = post.alphaSamples;
                        _heightHashEqual = post.height == _baseline.preHeightHash;
                        _alphaHashEqual = post.alpha == _baseline.preAlphaHash;
                        _hashesEqual = _heightHashEqual && _alphaHashEqual;
                        restore = _hashesEqual
                            ? "ok (height+alpha hashes equal)"
                            : "ok (hash mismatch height=" + _heightHashEqual + " alpha=" +
                              _alphaHashEqual + ")";
                    }
                    else
                    {
                        restore = "FAILED: " + restoreError;
                    }
                }
                catch (Exception exception)
                {
                    Debug.LogException(exception);
                    RecordFailure(exception, StepRestore);
                    restore = "FAILED: " + exception.GetType().Name + ": " + exception.Message;
                }
            }

            DestroyProbeRuntime();
            _running = false;
            _phase = Phase.Done;
            SessionState.SetBool(OptInKey, false);
            SessionState.SetBool(AbortKey, false);
            WriteReport(!aborted && restore.StartsWith("ok", StringComparison.Ordinal), outcome, restore);
            Debug.Log("[LandscapingL3] finished outcome='" + outcome + "' restore=" + restore +
                      " -> " + ArtifactDirectory());
        }
    }
}
#endif
