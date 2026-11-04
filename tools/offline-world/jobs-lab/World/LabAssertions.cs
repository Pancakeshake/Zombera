// LabAssertions.cs — turns each scenario's declarative assertion into a pass/fail with the measured value.
using System;
using System.Collections.Generic;
using System.Globalization;
using Zombera.Jobs;

namespace Zombera.JobsLab.World
{
    internal static class LabAssertions
    {
        public static void EvaluateAll(ScenarioModel scenario, LabRun run)
        {
            run.Assertions.Clear();
            for (var i = 0; i < scenario.Assertions.Count; i++)
            {
                var result = Evaluate(scenario, run, scenario.Assertions[i]);
                run.Assertions.Add(result);
                if (result.Pass)
                {
                    run.Passed++;
                }
                else
                {
                    run.Failed++;
                }
            }
        }

        private static AssertResult Evaluate(ScenarioModel scenario, LabRun run, AssertSpec spec)
        {
            var result = new AssertResult { Kind = spec.Kind, Args = Args(spec) };
            switch (spec.Kind)
            {
                case "firstClaim":
                    result.Pass = run.FirstClaim.TryGetValue(spec.Worker, out var first) && first == spec.Job;
                    result.Measured = First(run, spec.Worker);
                    break;

                case "neverClaimed":
                    result.Pass = !run.FirstClaim.ContainsKey(spec.Worker);
                    result.Measured = First(run, spec.Worker);
                    break;

                case "neverClaimedJob":
                    result.Pass = !Claimed(run, spec.Worker, spec.Job);
                    result.Measured = "claimsOnJob=" + Count(run.ClaimsOnJob, spec.Job);
                    break;

                case "firstClaimAfter":
                    {
                        var firstJob = First(run, spec.Worker);
                        var time = 0.0;
                        var hasTime = run.FirstClaimTime.TryGetValue(spec.Worker, out time);
                        var timeOk = hasTime && time >= Num(spec.AtSeconds, 0) - 1e-6;
                        result.Pass = firstJob == spec.Job && timeOk;
                        result.Measured = firstJob + "@" + (hasTime ? F((float)time) : "?") + "s";
                        break;
                    }

                case "profilePriority":
                    {
                        var column = JobColumns.IndexOf(spec.Key);
                        var values = run.ProfilePriorities.TryGetValue(spec.Worker, out var stored) ? stored : null;
                        var actual = values != null && column >= 0 ? values[column] : -1;
                        result.Pass = actual == (int)Num(spec.Value, 0);
                        result.Measured = actual.ToString(CultureInfo.InvariantCulture);
                        break;
                    }

                case "profilePlayerSet":
                    {
                        var column = JobColumns.IndexOf(spec.Key);
                        var mask = run.ProfilePlayerSet.TryGetValue(spec.Worker, out var stored) ? stored : 0;
                        var actual = column >= 0 && (mask & (1 << column)) != 0 ? 1 : 0;
                        result.Pass = actual == (int)Num(spec.Value, 1);
                        result.Measured = actual.ToString(CultureInfo.InvariantCulture);
                        break;
                    }

                case "claimOrder":
                    result.Pass = OrderMatches(run, spec.Worker, spec.Jobs);
                    result.Measured = string.Join(">", Order(run, spec.Worker));
                    break;

                case "claimCount":
                    {
                        var count = Count(run.ClaimsOnJob, spec.Job);
                        result.Pass = spec.Count.HasValue && count == spec.Count.Value;
                        result.Measured = count.ToString(CultureInfo.InvariantCulture);
                        break;
                    }

                case "claimCountAtLeast":
                    {
                        var count = Count(run.ClaimsOnJob, spec.Job);
                        result.Pass = count >= (int)Num(spec.Value, 1);
                        result.Measured = count.ToString(CultureInfo.InvariantCulture);
                        break;
                    }

                case "allNonStandingDone":
                    {
                        var missing = new List<string>();
                        for (var i = 0; i < scenario.Jobs.Count; i++)
                        {
                            var job = scenario.Jobs[i];
                            if (!job.IsStanding && !run.Done.Contains(job.Name))
                            {
                                missing.Add(job.Name);
                            }
                        }

                        result.Pass = missing.Count == 0;
                        result.Measured = "done=" + run.Done.Count + "/" + NonStandingTotal(scenario) +
                                          (missing.Count == 0 ? "" : " missing=" + string.Join(",", missing));
                        break;
                    }

                case "jobDone":
                    {
                        var done = run.Done.Contains(spec.Job);
                        result.Pass = done == (Num(spec.Value, 1) != 0);
                        result.Measured = done ? "Done" : State(run, spec.Job);
                        break;
                    }

                case "jobState":
                    result.Pass = string.Equals(State(run, spec.Job), spec.State, StringComparison.OrdinalIgnoreCase);
                    result.Measured = State(run, spec.Job);
                    break;

                case "progressAtLeastAt":
                    {
                        var progress = run.ProgressAt(spec.Job, Num(spec.AtSeconds, 0));
                        result.Pass = progress >= Num(spec.Value, 0) - 1e-4;
                        result.Measured = F(progress);
                        break;
                    }

                case "releaseProgressAtLeast":
                    {
                        run.ReleaseProgress.TryGetValue(spec.Job, out var progress);
                        result.Pass = run.ReleaseProgress.ContainsKey(spec.Job) && progress >= Num(spec.Value, 0) - 1e-4;
                        result.Measured = F(progress);
                        break;
                    }

                case "progressUnchanged":
                    {
                        var from = Num(spec.FromSeconds, 0);
                        var to = Num(spec.ToSeconds, 0);
                        var min = run.MinProgressBetween(spec.Job, from, to);
                        var max = run.MaxProgressBetween(spec.Job, from, to);
                        result.Pass = MathF.Abs(max - min) <= 1e-4;
                        result.Measured = F(min) + ".." + F(max);
                        break;
                    }

                case "finalProgressAtLeast":
                    {
                        run.FinalProgress.TryGetValue(spec.Job, out var progress);
                        result.Pass = progress >= Num(spec.Value, 0) - 1e-4;
                        result.Measured = F(progress);
                        break;
                    }

                case "postureIs":
                    result.Pass = string.Equals(run.FinalPosture.ToString(), spec.Posture, StringComparison.OrdinalIgnoreCase);
                    result.Measured = run.FinalPosture.ToString();
                    break;

                case "postureAtLeastAfter":
                    {
                        var at = Num(spec.AtSeconds, 0);
                        var posture = run.PostureAt(at);
                        result.Pass = at <= run.DurationSeconds &&
                                      string.Equals(posture.ToString(), spec.Posture, StringComparison.OrdinalIgnoreCase);
                        result.Measured = posture + "@" + F((float)at) + "s";
                        break;
                    }

                case "fatigueBetween":
                    {
                        run.MinFatigue.TryGetValue(spec.Worker, out var min);
                        run.MaxFatigue.TryGetValue(spec.Worker, out var max);
                        result.Pass = min >= Num(spec.Min, 0) - 1e-5 && max <= Num(spec.Max, 1) + 1e-5;
                        result.Measured = F(min) + ".." + F(max);
                        break;
                    }

                case "fatigueDropAtLeast":
                    {
                        var from = Num(spec.FromSeconds, 0);
                        var to = Num(spec.ToSeconds, 0);
                        var before = run.FatigueAt(spec.Worker, from);
                        var after = run.FatigueAt(spec.Worker, to);
                        result.Pass = before >= 0f && after >= 0f && before - after >= Num(spec.Value, 0) - 1e-4;
                        result.Measured = F(before) + "->" + F(after);
                        break;
                    }

                case "fatigueAtMost":
                    {
                        var value = run.FatigueAt(spec.Worker, run.DurationSeconds);
                        result.Pass = value <= Num(spec.Value, 1) + 1e-4;
                        result.Measured = F(value);
                        break;
                    }

                case "noClaimWhileSleeping":
                    {
                        if (!run.SleepMask.TryGetValue(spec.Worker, out var mask))
                        {
                            result.Pass = false;
                            result.Measured = "no schedule";
                            break;
                        }

                        var bad = 0;
                        for (var i = 0; i < run.ClaimLog.Count; i++)
                        {
                            var claim = run.ClaimLog[i];
                            if (!claim.IsClaim || claim.Worker != spec.Worker)
                            {
                                continue;
                            }

                            var hour = JobPolicy.HourIndex(claim.Hour);
                            if (mask[hour])
                            {
                                bad++;
                            }
                        }

                        result.Pass = bad == 0;
                        result.Measured = "sleepClaims=" + bad;
                        break;
                    }

                case "needsMultiplierBelow":
                    {
                        var fromHour = Num(spec.FromHour, 0);
                        var toHour = Num(spec.ToHour, 24);
                        var min = float.MaxValue;
                        for (var i = 0; i < run.Needs.Count; i++)
                        {
                            var sample = run.Needs[i];
                            if (sample.Worker != spec.Worker || sample.Hour < fromHour || sample.Hour > toHour)
                            {
                                continue;
                            }

                            if (sample.Ratio < min)
                            {
                                min = sample.Ratio;
                            }
                        }

                        result.Pass = min < Num(spec.Value, 1) && min != float.MaxValue;
                        result.Measured = min == float.MaxValue ? "no samples" : F(min);
                        break;
                    }

                case "xpZeroBetween":
                    {
                        var from = Num(spec.FromSeconds, 0);
                        var to = Num(spec.ToSeconds, 0);
                        var count = 0;
                        for (var i = 0; i < run.Xp.Count; i++)
                        {
                            var sample = run.Xp[i];
                            if (sample.T >= from && sample.T <= to &&
                                (spec.Worker == null || sample.Worker == spec.Worker))
                            {
                                count++;
                            }
                        }

                        result.Pass = count == 0;
                        result.Measured = "xpEvents=" + count;
                        break;
                    }

                case "counterAtLeast":
                    {
                        run.Counters.TryGetValue(spec.Key, out var value);
                        result.Pass = value >= Num(spec.Value, 1);
                        result.Measured = value.ToString(CultureInfo.InvariantCulture);
                        break;
                    }

                case "counterEquals":
                    {
                        run.Counters.TryGetValue(spec.Key, out var value);
                        result.Pass = value == (int)Num(spec.Value, 0);
                        result.Measured = value.ToString(CultureInfo.InvariantCulture);
                        break;
                    }

                case "jobOpen":
                    {
                        run.JobOpen.TryGetValue(spec.Job, out var open);
                        result.Pass = open == (Num(spec.Value, 0) != 0);
                        result.Measured = open ? "open" : "closed";
                        break;
                    }

                case "storeQuantity":
                    {
                        var actual = run.StoreCountOf(spec.Key);
                        result.Pass = actual == (int)Num(spec.Value, 0);
                        result.Measured = actual.ToString(CultureInfo.InvariantCulture);
                        break;
                    }

                case "bagTotalAtLeast":
                    {
                        var actual = run.BagTotalOf(spec.Key);
                        result.Pass = actual >= (int)Num(spec.Value, 1);
                        result.Measured = actual.ToString(CultureInfo.InvariantCulture);
                        break;
                    }

                case "distinctWorkPointsAtLeast":
                    {
                        var count = run.WorkPoints.TryGetValue(spec.Job, out var points) ? points.Count : 0;
                        result.Pass = count >= Num(spec.Value, 1);
                        result.Measured = count.ToString(CultureInfo.InvariantCulture);
                        break;
                    }

                case "concurrentClaimsAtLeast":
                    {
                        run.ConcurrentMax.TryGetValue(spec.Job, out var value);
                        result.Pass = value >= Num(spec.Value, 1);
                        result.Measured = value.ToString(CultureInfo.InvariantCulture);
                        break;
                    }

                case "matchesUninterruptedRun":
                    result = Compare(run, result);
                    break;

                case "alwaysFalse":
                    result.Pass = false;
                    result.Measured = "control";
                    break;

                default:
                    result.Pass = false;
                    result.Measured = "unknown assertion kind";
                    break;
            }

            return result;
        }

        private static AssertResult Compare(LabRun run, AssertResult result)
        {
            if (run.Plain == null)
            {
                result.Pass = false;
                result.Measured = "no uninterrupted run";
                return result;
            }

            var sameDone = run.Done.SetEquals(run.Plain.Done);
            var total = run.TotalProgress();
            var plainTotal = run.Plain.TotalProgress();
            result.Pass = sameDone && MathF.Abs(total - plainTotal) <= 0.01f;
            result.Measured = "done=" + run.Done.Count + "/" + run.Plain.Done.Count +
                              " total=" + F(total) + "/" + F(plainTotal);
            return result;
        }

        private static bool Claimed(LabRun run, string worker, string job)
        {
            for (var i = 0; i < run.ClaimLog.Count; i++)
            {
                var claim = run.ClaimLog[i];
                if (claim.IsClaim && claim.Worker == worker && claim.Job == job)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool OrderMatches(LabRun run, string worker, string[] expected)
        {
            if (expected == null)
            {
                return false;
            }

            var order = Order(run, worker);
            if (order.Count != expected.Length)
            {
                return false;
            }

            for (var i = 0; i < expected.Length; i++)
            {
                if (order[i] != expected[i])
                {
                    return false;
                }
            }

            return true;
        }

        private static List<string> Order(LabRun run, string worker) =>
            run.ClaimOrder.TryGetValue(worker, out var order) ? order : new List<string>();

        private static string First(LabRun run, string worker) =>
            run.FirstClaim.TryGetValue(worker, out var first) ? first : "none";

        private static string State(LabRun run, string job) =>
            run.FinalState.TryGetValue(job, out var state) ? state.ToString() : "Posted";

        private static string Args(AssertSpec spec)
        {
            var parts = new List<string>();
            Add(parts, "worker", spec.Worker);
            Add(parts, "job", spec.Job);
            if (spec.Jobs != null)
            {
                parts.Add("jobs=" + string.Join(">", spec.Jobs));
            }

            Add(parts, "key", spec.Key);
            Add(parts, "state", spec.State);
            Add(parts, "posture", spec.Posture);
            if (spec.Value.HasValue)
            {
                parts.Add("value=" + F((float)spec.Value.Value));
            }

            if (spec.AtSeconds.HasValue)
            {
                parts.Add("at=" + F((float)spec.AtSeconds.Value));
            }

            if (spec.FromSeconds.HasValue || spec.ToSeconds.HasValue)
            {
                parts.Add("window=" + F((float)Num(spec.FromSeconds, 0)) + ".." + F((float)Num(spec.ToSeconds, 0)));
            }

            if (spec.FromHour.HasValue || spec.ToHour.HasValue)
            {
                parts.Add("hours=" + F((float)Num(spec.FromHour, 0)) + ".." + F((float)Num(spec.ToHour, 24)));
            }

            return string.Join(",", parts);
        }

        private static void Add(List<string> parts, string key, string value)
        {
            if (!string.IsNullOrEmpty(value))
            {
                parts.Add(key + "=" + value);
            }
        }

        private static int Count(Dictionary<string, int> counts, string key) =>
            key != null && counts.TryGetValue(key, out var value) ? value : 0;

        private static int NonStandingTotal(ScenarioModel scenario)
        {
            var total = 0;
            for (var i = 0; i < scenario.Jobs.Count; i++)
            {
                if (!scenario.Jobs[i].IsStanding)
                {
                    total++;
                }
            }

            return total;
        }

        private static double Num(double? value, double fallback) => value ?? fallback;

        private static string F(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);
    }
}
