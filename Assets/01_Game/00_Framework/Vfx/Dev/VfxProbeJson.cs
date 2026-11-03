#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Globalization;
using System.Text;
using Zombera.Vfx;

namespace Zombera.Vfx.Runtime.Dev
{
    /// <summary>One per-key probe row. A flat class so JsonUtility-free writers can emit every field.</summary>
    public sealed class VfxProbeKeyReport
    {
        public string Key;
        public bool Played;
        public bool Rejected;
        public int Attempts;
        public int RejectedAttempts;
        public bool HandleValid;
        public bool Visible;
        public bool RateSet;
        public bool Moved;
        public bool Released;
        public VfxLodBand Band;
        public float ScreenFill;
        public bool Granted;
    }

    /// <summary>
    ///     Writes probe reports with a StringBuilder. Nested arrays of run_script report types are invisible to
    ///     JsonUtility (it drops them), so PlayAll and LongLived use this writer instead.
    /// </summary>
    public static class VfxProbeJson
    {
        public static string WritePlayAll(VfxProbeKeyReport[] keys, int played, int rejected)
        {
            var count = keys == null ? 0 : keys.Length;
            var sb = new StringBuilder(192 + count * 180);
            sb.Append("{\"ok\":").Append(Bool(played == count && rejected == 0));
            sb.Append(",\"played\":").Append(played);
            sb.Append(",\"rejected\":").Append(rejected);
            sb.Append(",\"keys\":");
            WriteKeys(sb, keys);
            sb.Append('}');
            return sb.ToString();
        }

        public static string WriteLongLived(
            VfxProbeKeyReport[] keys,
            int total,
            int valid,
            int visible,
            int starting,
            int ending,
            int qualityTier)
        {
            var count = keys == null ? 0 : keys.Length;
            var ok = valid == total && visible == total && ending == starting && count == total;
            var sb = new StringBuilder(256 + count * 200);
            sb.Append("{\"ok\":").Append(Bool(ok));
            sb.Append(",\"total\":").Append(total);
            sb.Append(",\"valid\":").Append(valid);
            sb.Append(",\"visible\":").Append(visible);
            sb.Append(",\"startingLongLived\":").Append(starting);
            sb.Append(",\"endingLongLived\":").Append(ending);
            sb.Append(",\"qualityTier\":").Append(qualityTier);
            sb.Append(",\"keys\":");
            WriteKeys(sb, keys);
            sb.Append('}');
            return sb.ToString();
        }

        private static void WriteKeys(StringBuilder sb, VfxProbeKeyReport[] keys)
        {
            sb.Append('[');
            if (keys != null)
            {
                for (var i = 0; i < keys.Length; i++)
                {
                    if (i > 0) sb.Append(',');
                    WriteKey(sb, keys[i]);
                }
            }

            sb.Append(']');
        }

        private static void WriteKey(StringBuilder sb, VfxProbeKeyReport key)
        {
            if (key == null)
            {
                sb.Append("null");
                return;
            }

            sb.Append("{\"key\":");
            WriteString(sb, key.Key);
            sb.Append(",\"played\":").Append(Bool(key.Played));
            sb.Append(",\"rejected\":").Append(Bool(key.Rejected));
            sb.Append(",\"attempts\":").Append(key.Attempts);
            sb.Append(",\"rejectedAttempts\":").Append(key.RejectedAttempts);
            sb.Append(",\"handleValid\":").Append(Bool(key.HandleValid));
            sb.Append(",\"visible\":").Append(Bool(key.Visible));
            sb.Append(",\"rateSet\":").Append(Bool(key.RateSet));
            sb.Append(",\"moved\":").Append(Bool(key.Moved));
            sb.Append(",\"released\":").Append(Bool(key.Released));
            sb.Append(",\"band\":");
            WriteString(sb, BandName(key.Band));
            sb.Append(",\"screenFill\":").Append(Number(key.ScreenFill));
            sb.Append(",\"granted\":").Append(Bool(key.Granted));
            sb.Append('}');
        }

        private static string BandName(VfxLodBand band)
        {
            switch (band)
            {
                case VfxLodBand.Near: return "Near";
                case VfxLodBand.Mid: return "Mid";
                case VfxLodBand.Far: return "Far";
                default: return "Cull";
            }
        }

        private static string Bool(bool value) => value ? "true" : "false";

        private static string Number(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return "0";
            return value.ToString("R", CultureInfo.InvariantCulture);
        }

        private static void WriteString(StringBuilder sb, string value)
        {
            sb.Append('"');
            if (value != null)
            {
                for (var i = 0; i < value.Length; i++)
                {
                    var c = value[i];
                    switch (c)
                    {
                        case '"':
                            sb.Append("\\\"");
                            break;
                        case '\\':
                            sb.Append("\\\\");
                            break;
                        case '\n':
                            sb.Append("\\n");
                            break;
                        case '\r':
                            sb.Append("\\r");
                            break;
                        case '\t':
                            sb.Append("\\t");
                            break;
                        default:
                            if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                            else sb.Append(c);
                            break;
                    }
                }
            }

            sb.Append('"');
        }
    }
}
#endif
