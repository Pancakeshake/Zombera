#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace Zombera.Vfx.Runtime.Dev
{
    /// <summary>
    ///     Writes the VFX A/B capture: one JSON header line plus one JSON frame line per rendered frame. The analyzer
    ///     reads gpuMs, the timeline marker and the per-category active counts from this file. A StringBuilder holds
    ///     the frames and the file is written once at the end, so the capture never perturbs the frame it measures.
    /// </summary>
    public sealed class VfxAbCapture
    {
        public const string FormatName = "zombera-vfx-gpuab";
        public const int FormatVersion = 1;
        public const string GpuSource = "FrameTimingManager.GetLatestTimings";

        private readonly StringBuilder _frames = new StringBuilder(64 * 1024);
        private readonly string[] _categories;
        private readonly string _mode;
        private readonly int _seed;
        private readonly int _width;
        private readonly int _height;
        private readonly VfxAbTimeline _timeline;

        public VfxAbCapture(string mode, int seed, int width, int height, VfxAbTimeline timeline)
        {
            _mode = mode;
            _seed = seed;
            _width = width;
            _height = height;
            _timeline = timeline;
            _categories = Enum.GetNames(typeof(VfxCategory));
        }

        public int FrameCount { get; private set; }

        public string LastError { get; private set; } = string.Empty;

        /// <summary>Appends one rendered frame. A null gpuMs means FrameTimingManager had no completed timing.</summary>
        public void AddFrame(
            int frame,
            float time,
            float? gpuMs,
            string marker,
            int gameplayEvents,
            int vfxAttempts,
            int vfxAdmitted,
            int explosionAdmitted,
            int[] categoryCounts)
        {
            _frames.Append("{\"kind\":\"frame\",\"f\":").Append(frame);
            _frames.Append(",\"t\":").Append(Number(time));
            _frames.Append(",\"gpuMs\":");
            if (gpuMs.HasValue) _frames.Append(Number(gpuMs.Value));
            else _frames.Append("null");
            _frames.Append(",\"marker\":");
            AppendString(_frames, marker);
            _frames.Append(",\"gameplay\":").Append(gameplayEvents);
            _frames.Append(",\"vfx\":").Append(vfxAttempts);
            _frames.Append(",\"admitted\":").Append(vfxAdmitted);
            _frames.Append(",\"explosions\":").Append(explosionAdmitted);
            AppendCategories(_frames, categoryCounts);
            _frames.Append("}\n");
            FrameCount++;
        }

        public string BuildText()
        {
            var builder = new StringBuilder(_frames.Length + 1024);
            AppendHeader(builder);
            builder.Append(_frames);
            return builder.ToString();
        }

        public bool WriteTo(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                LastError = "empty capture path";
                return false;
            }

            try
            {
                var directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                File.WriteAllText(path, BuildText(), new UTF8Encoding(false));
                return true;
            }
            catch (Exception exception)
            {
                LastError = exception.Message;
                return false;
            }
        }

        private void AppendHeader(StringBuilder builder)
        {
            builder.Append("{\"kind\":\"header\",\"format\":\"").Append(FormatName).Append('"');
            builder.Append(",\"version\":").Append(FormatVersion);
            builder.Append(",\"mode\":");
            AppendString(builder, _mode);
            builder.Append(",\"seed\":").Append(_seed);
            builder.Append(",\"timeline\":").Append(_timeline.Signature);
            builder.Append(",\"width\":").Append(_width);
            builder.Append(",\"height\":").Append(_height);
            builder.Append(",\"gpuSource\":");
            AppendString(builder, GpuSource);
            AppendSteady(builder);
            AppendExplosions(builder);
            AppendCategoryNames(builder);
            builder.Append("}\n");
        }

        private void AppendSteady(StringBuilder builder)
        {
            builder.Append(",\"steady\":{\"marker\":");
            AppendString(builder, VfxAbTimeline.SteadyMarker);
            builder.Append(",\"start\":").Append(Number(_timeline.SteadyStart));
            builder.Append(",\"end\":").Append(Number(_timeline.SteadyEnd));
            builder.Append('}');
        }

        private void AppendExplosions(StringBuilder builder)
        {
            var explosions = _timeline.Explosions;
            builder.Append(",\"explosions\":[");
            for (var i = 0; i < explosions.Length; i++)
            {
                if (i > 0) builder.Append(',');
                builder.Append("{\"id\":");
                AppendString(builder, explosions[i].Id);
                builder.Append(",\"marker\":");
                AppendString(builder, explosions[i].Marker);
                builder.Append(",\"at\":").Append(Number(explosions[i].At));
                builder.Append(",\"start\":").Append(Number(explosions[i].Start));
                builder.Append(",\"end\":").Append(Number(explosions[i].End));
                builder.Append(",\"key\":");
                AppendString(builder, explosions[i].EffectKey);
                builder.Append('}');
            }

            builder.Append(']');
        }

        private void AppendCategoryNames(StringBuilder builder)
        {
            builder.Append(",\"categories\":[");
            for (var i = 0; i < _categories.Length; i++)
            {
                if (i > 0) builder.Append(',');
                AppendString(builder, _categories[i]);
            }

            builder.Append(']');
        }

        private void AppendCategories(StringBuilder builder, int[] counts)
        {
            builder.Append(",\"cats\":[");
            for (var i = 0; i < _categories.Length; i++)
            {
                if (i > 0) builder.Append(',');
                var value = counts != null && i < counts.Length ? counts[i] : 0;
                builder.Append(value < 0 ? 0 : value);
            }

            builder.Append(']');
        }

        private static string Number(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return "null";
            return value.ToString("F3", CultureInfo.InvariantCulture);
        }

        private static void AppendString(StringBuilder builder, string value)
        {
            builder.Append('"');
            if (value != null)
            {
                for (var i = 0; i < value.Length; i++)
                {
                    var c = value[i];
                    switch (c)
                    {
                        case '"':
                            builder.Append("\\\"");
                            break;
                        case '\\':
                            builder.Append("\\\\");
                            break;
                        case '\n':
                            builder.Append("\\n");
                            break;
                        case '\r':
                            builder.Append("\\r");
                            break;
                        case '\t':
                            builder.Append("\\t");
                            break;
                        default:
                            if (c < 0x20) builder.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                            else builder.Append(c);
                            break;
                    }
                }
            }

            builder.Append('"');
        }
    }
}

#endif
