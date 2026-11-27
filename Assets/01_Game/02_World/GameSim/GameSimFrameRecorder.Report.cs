// GameSimFrameRecorder - CSV and fps summary writers.
using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace Zombera.World.GameSim
{
    public sealed partial class GameSimFrameRecorder
    {
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

        private void WriteReport()
        {
            if (_written || !_initialized) return;
            _written = true;

            var outDir = string.IsNullOrWhiteSpace(GameSimMode.OutDir)
                ? Path.Combine(Application.persistentDataPath, "gamesim")
                : GameSimMode.OutDir;
            GameSimMode.OutDir = outDir;
            GameSimMode.ReportPath = Path.Combine(outDir, "gamesim-fps.txt");

            try
            {
                Directory.CreateDirectory(outDir);
                var sorted = SortedFrameTimes();
                WriteFrameCsv(Path.Combine(outDir, "gamesim-frames.csv"));
                WriteFpsSummary(GameSimMode.ReportPath, sorted);

                Debug.Log("[GameSim] report -> " + GameSimMode.ReportPath +
                          " p95=" + Percentile(sorted, 95f).ToString("0.###", Invariant) +
                          " worst=" + Percentile(sorted, 100f).ToString("0.###", Invariant));
            }
            catch (Exception exception)
            {
                Debug.LogError("[GameSim] could not write the frame report: " + exception);
            }
        }

        private float[] SortedFrameTimes()
        {
            var sorted = new float[_count];
            Array.Copy(_frameMs, sorted, _count);
            Array.Sort(sorted);
            return sorted;
        }

        private void WriteFrameCsv(string path)
        {
            var builder = new StringBuilder(128 + _count * (48 + _markers.Length * 12));
            builder.Append("frame,time_s,frame_ms,main_ms,render_ms,gc_bytes,cam_x,cam_z,chunks");

            for (var i = 0; i < _markers.Length; i++)
                builder.Append(',').Append(_markers[i].Name);

            builder.AppendLine();

            for (var frame = 0; frame < _count; frame++)
            {
                builder.Append(frame).Append(',');
                AppendFloat(builder, _timeMs[frame] / 1000f).Append(',');
                AppendFloat(builder, _frameMs[frame]).Append(',');
                AppendMs(builder, _mainThreadMs[frame]).Append(',');
                AppendMs(builder, _renderThreadMs[frame]).Append(',');
                if (_gcBytes[frame] >= 0L) builder.Append(_gcBytes[frame]);
                builder.Append(',');
                AppendFloat(builder, _cameraX[frame]).Append(',');
                AppendFloat(builder, _cameraZ[frame]).Append(',');
                if (_chunkCounts[frame] >= 0) builder.Append(_chunkCounts[frame]);

                for (var marker = 0; marker < _markers.Length; marker++)
                {
                    builder.Append(',');
                    if (_markers[marker].Available) AppendFloat(builder, _markers[marker].Ms[frame]);
                }

                builder.AppendLine();
            }

            File.WriteAllText(path, builder.ToString());
        }

        private void WriteFpsSummary(string path, float[] sorted)
        {
            var seconds = _elapsedMs / 1000f;
            var builder = new StringBuilder(8192);
            builder.AppendLine("frames=" + _count.ToString(Invariant));
            builder.AppendLine("seconds=" + seconds.ToString("0.###", Invariant));
            builder.AppendLine("avgFps=" + (seconds > 0f ? _count / seconds : 0f).ToString("0.###", Invariant));
            AppendStat(builder, "p50Ms", Percentile(sorted, 50f));
            AppendStat(builder, "p95Ms", Percentile(sorted, 95f));
            AppendStat(builder, "p99Ms", Percentile(sorted, 99f));
            AppendStat(builder, "maxMs", Percentile(sorted, 100f));
            builder.AppendLine("framesOver16.7ms=" + CountOver(16.7f).ToString(Invariant));
            builder.AppendLine("framesOver33.3ms=" + CountOver(33.3f).ToString(Invariant));
            builder.AppendLine("framesOver50ms=" + CountOver(50f).ToString(Invariant));
            builder.AppendLine("framesOver100ms=" + CountOver(100f).ToString(Invariant));
            builder.AppendLine("percentUnder16.7ms=" + PercentUnder(16.7f).ToString("0.###", Invariant));
            builder.AppendLine("mainThreadAvailable=" + (_mainThreadAvailable ? "YES" : "NO"));
            builder.AppendLine("renderThreadAvailable=" + (_renderThreadAvailable ? "YES" : "NO"));
            builder.AppendLine("gcAllocatedInFrameAvailable=" + (_gcAvailable ? "YES" : "NO"));
            builder.AppendLine("markers:");

            for (var i = 0; i < _markers.Length; i++)
                builder.Append("  ").Append(_markers[i].Name)
                    .Append(" available=").Append(_markers[i].Available ? "YES" : "NO").AppendLine();

            builder.AppendLine("worst20:");
            AppendWorstFrames(builder);
            File.WriteAllText(path, builder.ToString());
        }

        private void AppendWorstFrames(StringBuilder builder)
        {
            if (_count == 0) return;

            var indices = new int[_count];
            for (var i = 0; i < indices.Length; i++) indices[i] = i;
            Array.Sort(indices, CompareWorstFrame);

            var count = Mathf.Min(20, indices.Length);
            for (var rank = 0; rank < count; rank++)
            {
                var frame = indices[rank];
                builder.Append("worst ").Append(rank + 1)
                    .Append(": frame=").Append(frame)
                    .Append(" time=").Append((_timeMs[frame] / 1000f).ToString("0.###", Invariant)).Append('s')
                    .Append(" camera=").Append(_cameraX[frame].ToString("0.#", Invariant)).Append(',')
                    .Append(_cameraZ[frame].ToString("0.#", Invariant))
                    .Append(" frameMs=").Append(_frameMs[frame].ToString("0.###", Invariant))
                    .Append(" mainMs=");
                AppendMsOrNa(builder, _mainThreadMs[frame]);
                builder.Append(" renderMs=");
                AppendMsOrNa(builder, _renderThreadMs[frame]);
                builder.Append(" gcBytes=");
                if (_gcBytes[frame] >= 0L) builder.Append(_gcBytes[frame].ToString(Invariant));
                else builder.Append("n/a");
                builder.Append(" markers=");
                AppendTopMarkers(builder, frame);
                builder.AppendLine();
            }
        }

        private int CompareWorstFrame(int a, int b) => _frameMs[b].CompareTo(_frameMs[a]);

        private void AppendTopMarkers(StringBuilder builder, int frame)
        {
            var first = -1;
            var second = -1;
            var third = -1;
            var firstMs = float.MinValue;
            var secondMs = float.MinValue;
            var thirdMs = float.MinValue;

            for (var i = 0; i < _markers.Length; i++)
            {
                if (!_markers[i].Available) continue;

                var ms = _markers[i].Ms[frame];
                if (ms <= 0f) continue;

                if (ms > firstMs)
                {
                    third = second;
                    thirdMs = secondMs;
                    second = first;
                    secondMs = firstMs;
                    first = i;
                    firstMs = ms;
                }
                else if (ms > secondMs)
                {
                    third = second;
                    thirdMs = secondMs;
                    second = i;
                    secondMs = ms;
                }
                else if (ms > thirdMs)
                {
                    third = i;
                    thirdMs = ms;
                }
            }

            if (first < 0)
            {
                builder.Append("none");
                return;
            }

            AppendMarker(builder, first, frame);
            if (second >= 0) AppendMarker(builder, second, frame);
            if (third >= 0) AppendMarker(builder, third, frame);
        }

        private void AppendMarker(StringBuilder builder, int index, int frame)
        {
            if (builder.Length > 0 && builder[builder.Length - 1] != '=') builder.Append(';');
            builder.Append(_markers[index].Name).Append('=')
                .Append(_markers[index].Ms[frame].ToString("0.###", Invariant));
        }

        private int CountOver(float milliseconds)
        {
            var count = 0;
            for (var i = 0; i < _count; i++)
                if (_frameMs[i] > milliseconds) count++;
            return count;
        }

        private float PercentUnder(float milliseconds)
        {
            if (_count == 0) return 0f;

            var count = 0;
            for (var i = 0; i < _count; i++)
                if (_frameMs[i] < milliseconds) count++;
            return 100f * count / _count;
        }

        private static float Percentile(float[] sorted, float percentile)
        {
            if (sorted.Length == 0) return 0f;

            var index = Mathf.CeilToInt(percentile / 100f * sorted.Length) - 1;
            return sorted[Mathf.Clamp(index, 0, sorted.Length - 1)];
        }

        private static void AppendStat(StringBuilder builder, string name, float value)
        {
            builder.Append(name).Append('=').Append(value.ToString("0.###", Invariant)).AppendLine();
        }

        private static StringBuilder AppendFloat(StringBuilder builder, float value)
        {
            return builder.Append(value.ToString("0.###", Invariant));
        }

        private static StringBuilder AppendMs(StringBuilder builder, float value)
        {
            if (value >= 0f) AppendFloat(builder, value);
            return builder;
        }

        private static void AppendMsOrNa(StringBuilder builder, float value)
        {
            if (value >= 0f) AppendFloat(builder, value);
            else builder.Append("n/a");
        }
    }
}
