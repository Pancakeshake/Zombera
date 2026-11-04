// LabRenderer.cs — a 200 x 200 m top-down frame: job squares, worker dots, claim lines, posture strip.
using System;
using Zombera.Jobs;
using Zombera.JobsLab.World;
using Zombera.Sandbox.Render;

namespace Zombera.JobsLab.Render
{
    internal static class LabRenderer
    {
        public const float MapMeters = 200f;
        public const int Size = 600;
        private const int PostureBar = 12;
        private const int LegendRow = 18;

        private static readonly Rgb Background = new(18, 21, 20);
        private static readonly Rgb Grid = new(30, 35, 33);
        private static readonly Rgb WallColor = new(78, 70, 58);
        private static readonly Rgb BaseRing = new(70, 96, 120);
        private static readonly Rgb Idle = new(190, 190, 190);
        private static readonly Rgb Working = new(110, 230, 140);
        private static readonly Rgb Travel = new(230, 210, 110);
        private static readonly Rgb Sleeping = new(110, 160, 235);
        private static readonly Rgb ClaimLine = new(120, 150, 130);

        // JobColumns order: guard, patrol, medic, construct, repair, landscape, craft, cook, haul, scavenge.
        private static readonly Rgb[] ColumnColors =
        {
            new(200, 90, 90), new(200, 130, 90), new(230, 110, 190), new(210, 170, 70),
            new(190, 150, 60), new(120, 190, 90), new(110, 180, 210), new(150, 130, 220),
            new(90, 150, 160), new(160, 190, 130)
        };

        public static void Write(FrameSnapshot frame, ScenarioModel scenario, string path)
        {
            var raster = new Raster(Size, Size, Background);
            DrawGrid(raster);
            DrawBase(raster, scenario);
            DrawWalls(raster, scenario);
            DrawClaims(raster, frame);
            DrawJobs(raster, frame);
            DrawWorkers(raster, frame);
            DrawBars(raster, frame);
            raster.SavePng(path);
        }

        private static void DrawGrid(Raster raster)
        {
            for (var metres = 25; metres < (int)MapMeters; metres += 25)
            {
                var pixel = ToPixel(metres);
                raster.Line(pixel, 0, pixel, Size - 1, Grid);
                raster.Line(0, pixel, Size - 1, pixel, Grid);
            }
        }

        private static void DrawBase(Raster raster, ScenarioModel scenario)
        {
            if (scenario.Base == null)
            {
                return;
            }

            var cx = ToPixel(scenario.Base.X);
            var cy = ToPixel(scenario.Base.Z);
            var radius = (int)((scenario.Base.Radius > 0f ? scenario.Base.Radius : 60f) * Scale());
            raster.Ring(cx, cy, radius, BaseRing, 2);
            raster.Disk(cx, cy, 3, BaseRing);
        }

        private static void DrawWalls(Raster raster, ScenarioModel scenario)
        {
            for (var i = 0; i < scenario.Walls.Count; i++)
            {
                var wall = scenario.Walls[i];
                var x0 = ToPixel(Math.Min(wall.X0, wall.X1));
                var x1 = ToPixel(Math.Max(wall.X0, wall.X1));
                var z0 = ToPixel(Math.Min(wall.Z0, wall.Z1));
                var z1 = ToPixel(Math.Max(wall.Z0, wall.Z1));
                for (var x = x0; x <= x1; x++)
                {
                    for (var y = z0; y <= z1; y++)
                    {
                        raster.SetPixel(x, y, WallColor);
                    }
                }
            }
        }

        private static void DrawClaims(Raster raster, FrameSnapshot frame)
        {
            for (var i = 0; i < frame.Claims.Count; i++)
            {
                var line = frame.Claims[i];
                raster.Line(ToPixel(line.X0), ToPixel(line.Z0), ToPixel(line.X1), ToPixel(line.Z1), ClaimLine);
            }
        }

        private static void DrawJobs(Raster raster, FrameSnapshot frame)
        {
            for (var i = 0; i < frame.Jobs.Count; i++)
            {
                var job = frame.Jobs[i];
                var color = ColumnColor(job.Column);
                var x = ToPixel(job.X);
                var y = ToPixel(job.Z);
                var half = 3;
                if (job.State == JobState.Done)
                {
                    var dim = Rgb.Lerp(Background, color, 0.35f);
                    raster.RectOutline(x - half, y - half, half * 2, half * 2, dim);
                    continue;
                }

                var fill = job.State == JobState.Blocked ? Rgb.Lerp(Background, color, 0.45f) : color;
                for (var py = y - half; py <= y + half; py++)
                {
                    for (var px = x - half; px <= x + half; px++)
                    {
                        raster.SetPixel(px, py, fill);
                    }
                }

                if (job.State == JobState.InProgress || job.State == JobState.Reserved)
                {
                    var ring = half + 1;
                    raster.RectOutline(x - ring, y - ring, ring * 2, ring * 2, new Rgb(240, 240, 240));
                }
            }
        }

        private static void DrawWorkers(Raster raster, FrameSnapshot frame)
        {
            for (var i = 0; i < frame.Workers.Count; i++)
            {
                var worker = frame.Workers[i];
                var color = StateColor(worker.State);
                raster.Disk(ToPixel(worker.X), ToPixel(worker.Z), 5, new Rgb(10, 12, 11));
                raster.Disk(ToPixel(worker.X), ToPixel(worker.Z), 4, color);
            }
        }

        private static void DrawBars(Raster raster, FrameSnapshot frame)
        {
            var posture = frame.Posture == ThreatPosture.Alert
                ? new Rgb(220, 60, 50)
                : frame.Posture == ThreatPosture.Wary
                    ? new Rgb(225, 170, 50)
                    : new Rgb(70, 150, 90);
            for (var y = 0; y < PostureBar; y++)
            {
                for (var x = 0; x < Size; x++)
                {
                    raster.SetPixel(x, y, posture);
                }
            }

            var top = Size - LegendRow;
            for (var i = 0; i < ColumnColors.Length; i++)
            {
                var x0 = 8 + (i * 34);
                for (var y = top + 3; y < top + 13; y++)
                {
                    for (var x = x0; x < x0 + 22; x++)
                    {
                        raster.SetPixel(x, y, ColumnColors[i]);
                    }
                }
            }

            var second = 1 + (int)(frame.T);
            var progressWidth = Math.Min(Size, second);
            for (var y = PostureBar; y < PostureBar + 2; y++)
            {
                for (var x = 0; x < progressWidth; x++)
                {
                    raster.SetPixel(x, y, new Rgb(60, 80, 70));
                }
            }
        }

        private static Rgb ColumnColor(string columnId)
        {
            var index = JobColumns.IndexOf(columnId);
            return index >= 0 ? ColumnColors[index] : new Rgb(160, 160, 160);
        }

        private static Rgb StateColor(string state)
        {
            switch (state)
            {
                case "work": return Working;
                case "travel": return Travel;
                case "sleep": return Sleeping;
                default: return Idle;
            }
        }

        private static float Scale() => Size / MapMeters;

        private static int ToPixel(float metres) => (int)MathF.Round(metres * Scale());
    }
}
