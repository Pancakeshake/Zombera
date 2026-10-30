// LabAssertions.cs — evaluate scenario assertions against the metric bag (no hidden state).
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Zombera.BuildingLab.Sim
{
    public static class LabAssertions
    {
        public static void Evaluate(IReadOnlyList<AssertionDef> assertions, MetricBag metrics, LabRunResult result)
        {
            int passed = 0;
            int failed = 0;
            for (int i = 0; i < assertions.Count; i++)
            {
                AssertionResult evaluated = EvaluateOne(assertions[i], metrics);
                result.Assertions.Add(evaluated);
                if (evaluated.Pass) passed++;
                else failed++;
            }
            result.Passed = passed;
            result.Failed = failed;
            result.Verdict = failed == 0;
        }

        private static AssertionResult EvaluateOne(AssertionDef a, MetricBag metrics)
        {
            if (!metrics.TryGet(a.Metric, out string measured))
            {
                return Fail(a, "missing");
            }

            bool pass;
            if (a.IsText)
            {
                pass = string.Equals(measured, a.Text, StringComparison.Ordinal);
            }
            else if (!TryNumber(measured, out double value))
            {
                return Fail(a, "not-a-number");
            }
            else
            {
                pass = Compare(a, value);
            }

            return new AssertionResult
            {
                Metric = a.Metric,
                Expected = Expected(a),
                Pass = pass,
                Measured = measured,
                Detail = a.Detail ?? ""
            };
        }

        private static bool Compare(AssertionDef a, double value)
        {
            if (a.EqualsValue.HasValue) return Math.Abs(value - a.EqualsValue.Value) <= 1e-9;
            if (a.Approx.HasValue) return Math.Abs(value - a.Approx.Value) <= a.Tol;
            if (a.IsBand)
            {
                if (a.Min.HasValue && value < a.Min.Value) return false;
                if (a.Max.HasValue && value > a.Max.Value) return false;
                return true;
            }
            if (a.AtLeast.HasValue) return value >= a.AtLeast.Value;
            return value <= a.AtMost.Value;
        }

        private static AssertionResult Fail(AssertionDef a, string measured)
        {
            return new AssertionResult
            {
                Metric = a.Metric,
                Expected = Expected(a),
                Pass = false,
                Measured = measured,
                Detail = a.Detail ?? ""
            };
        }

        private static bool TryNumber(string text, out double value)
        {
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        public static string Expected(AssertionDef a)
        {
            if (a.IsText) return "text=" + a.Text;
            if (a.EqualsValue.HasValue) return "=" + MetricBag.Format(a.EqualsValue.Value);
            if (a.Approx.HasValue)
                return "~" + MetricBag.Format(a.Approx.Value) + " tol=" + MetricBag.Format(a.Tol);
            if (a.IsBand)
                return "[" + (a.Min.HasValue ? MetricBag.Format(a.Min.Value) : "-inf") + ", "
                    + (a.Max.HasValue ? MetricBag.Format(a.Max.Value) : "+inf") + "]";
            if (a.AtLeast.HasValue) return ">=" + MetricBag.Format(a.AtLeast.Value);
            return "<=" + MetricBag.Format(a.AtMost.Value);
        }
    }
}
