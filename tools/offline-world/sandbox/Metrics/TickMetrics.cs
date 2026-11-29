// TickMetrics.cs — one metrics line per city per 10 s world tick, formatted by hand in invariant culture
// so the bytes are stable across runs. The PLAN §3 field list is written verbatim.

using System.Globalization;
using System.Text;
using Zombera.Sandbox.Sim;

namespace Zombera.Sandbox.Metrics
{
    internal readonly struct TickSample
    {
        public readonly int Tick;
        public readonly int Day;
        public readonly float Fraction;
        public readonly string City;
        public readonly int Alive;
        public readonly int Sheltering;
        public readonly int Infected;
        public readonly int Collapsed;
        public readonly int Turned;
        public readonly int Dead;
        public readonly int Fled;
        public readonly int FrontCells;
        public readonly float FrontRadiusM;
        public readonly double TickMs;

        public TickSample(int tick, int day, float fraction, string city, DayCounts counts, double tickMs)
        {
            Tick = tick;
            Day = day;
            Fraction = fraction;
            City = city;
            Alive = counts.Alive;
            Sheltering = counts.Sheltering;
            Infected = counts.Infected;
            Collapsed = counts.Collapsed;
            Turned = counts.Turned;
            Dead = counts.Dead;
            Fled = counts.Fled;
            FrontCells = counts.FrontCells;
            FrontRadiusM = counts.FrontRadiusM;
            TickMs = tickMs;
        }
    }

    internal static class TickMetrics
    {
        public static string Line(in TickSample sample)
        {
            var builder = new StringBuilder(256);
            builder.Append("{\"tick\":").Append(sample.Tick.ToString(CultureInfo.InvariantCulture));
            builder.Append(",\"day\":").Append(sample.Day.ToString(CultureInfo.InvariantCulture));
            builder.Append(",\"fraction\":").Append(F(sample.Fraction, 6));
            builder.Append(",\"city\":\"").Append(sample.City).Append('"');
            builder.Append(",\"alive\":").Append(sample.Alive.ToString(CultureInfo.InvariantCulture));
            builder.Append(",\"sheltering\":").Append(sample.Sheltering.ToString(CultureInfo.InvariantCulture));
            builder.Append(",\"infected\":").Append(sample.Infected.ToString(CultureInfo.InvariantCulture));
            builder.Append(",\"collapsed\":").Append(sample.Collapsed.ToString(CultureInfo.InvariantCulture));
            builder.Append(",\"turned\":").Append(sample.Turned.ToString(CultureInfo.InvariantCulture));
            builder.Append(",\"dead\":").Append(sample.Dead.ToString(CultureInfo.InvariantCulture));
            builder.Append(",\"fled\":").Append(sample.Fled.ToString(CultureInfo.InvariantCulture));
            builder.Append(",\"frontCells\":").Append(sample.FrontCells.ToString(CultureInfo.InvariantCulture));
            builder.Append(",\"frontRadiusM\":").Append(F(sample.FrontRadiusM, 1));
            builder.Append(",\"tickMs\":").Append(F(sample.TickMs, 3));
            builder.Append('}');
            return builder.ToString();
        }

        public static string F(double value, int digits)
        {
            return value.ToString("F" + digits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        }
    }
}
