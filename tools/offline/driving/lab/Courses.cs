// Scripted lab courses: drag, brake, circle, figure-8, handbrake and the XP-distance simulation.
using System;
using System.Collections.Generic;
using Zombera.Characters;
using Zombera.Driving;

namespace Zombera.DrivingLab
{
    internal static class Courses
    {
        private const float Dt = VehicleKinematics.FixedStep;
        private const float FigureEightSpeed = 15f;
        private const int FigureEightLookahead = 8;
        private const float XpCruiseFraction = 0.65f;

        public static CourseRun Drag(Preset preset, int level)
        {
            var fx = DrivingSkillEffects.From(level, LabConfig.Driving);
            var state = new VehicleState();
            var input = new VehicleInput { Throttle = 1f };
            var trace = new List<TracePoint>();
            var timeToFifteen = -1.0;
            var topSpeed = 0.0;
            var steps = (int)(60f / Dt);

            for (var i = 1; i <= steps; i++)
            {
                VehicleKinematics.Step(ref state, in input, preset.Tuning, in fx, Dt);
                var time = i * (double)Dt;
                topSpeed = Math.Max(topSpeed, state.ForwardSpeed);
                if (timeToFifteen < 0.0 && state.ForwardSpeed >= 15f)
                {
                    timeToFifteen = time;
                }

                if (i % 5 == 0)
                {
                    trace.Add(new TracePoint(time, state.ForwardSpeed));
                }
            }

            return new CourseRun
            {
                Course = "drag",
                Preset = preset.Name,
                Level = level,
                Primary = timeToFifteen,
                PrimaryAvailable = timeToFifteen >= 0.0,
                Secondary = topSpeed,
                PrimaryLabel = "t15 (s)",
                SecondaryLabel = "top (m/s)",
                Trace = trace
            };
        }

        public static CourseRun Brake(Preset preset, int level)
        {
            var fx = DrivingSkillEffects.From(level, LabConfig.Driving);
            var state = new VehicleState { ForwardSpeed = 20f };
            var input = new VehicleInput { Throttle = -1f };
            var trace = new List<TracePoint>();
            var stopDistance = 0.0;
            var stopTime = -1.0;

            for (var i = 1; i <= 3000; i++)
            {
                VehicleKinematics.Step(ref state, in input, preset.Tuning, in fx, Dt);
                stopDistance = Math.Sqrt((state.X * state.X) + (state.Z * state.Z));
                if (i % 2 == 0)
                {
                    trace.Add(new TracePoint(stopDistance, Math.Max(0f, state.ForwardSpeed)));
                }

                if (state.ForwardSpeed <= 0f)
                {
                    stopTime = i * (double)Dt;
                    break;
                }
            }

            return new CourseRun
            {
                Course = "brake",
                Preset = preset.Name,
                Level = level,
                Primary = stopDistance,
                Secondary = stopTime,
                PrimaryLabel = "stop distance (m)",
                SecondaryLabel = "stop time (s)",
                Trace = trace
            };
        }

        public static CourseRun Circle(Preset preset, int level)
        {
            var fx = DrivingSkillEffects.From(level, LabConfig.Driving);
            var state = new VehicleState { ForwardSpeed = 10f };
            var trace = new List<TracePoint>();
            var radiusSum = 0.0;
            var radiusSamples = 0;
            var yawTotal = 0.0;
            var steps = (int)(20f / Dt);

            for (var i = 1; i <= steps; i++)
            {
                var previousYaw = state.Yaw;
                var input = new VehicleInput
                {
                    Throttle = Clamp((10f - state.ForwardSpeed) * 0.8f, -1f, 1f),
                    Steer = 1f
                };
                VehicleKinematics.Step(ref state, in input, preset.Tuning, in fx, Dt);

                var yawDelta = state.Yaw - previousYaw;
                yawTotal += yawDelta;
                if (i * Dt >= 2f && Math.Abs(yawDelta) > 1e-5)
                {
                    radiusSum += state.ForwardSpeed / Math.Abs(yawDelta / Dt);
                    radiusSamples++;
                }

                if (i % 5 == 0)
                {
                    trace.Add(new TracePoint(state.X, state.Z));
                }
            }

            var meanRadius = radiusSamples > 0 ? radiusSum / radiusSamples : 0.0;
            return new CourseRun
            {
                Course = "circle",
                Preset = preset.Name,
                Level = level,
                Primary = meanRadius,
                Secondary = yawTotal / (2.0 * Math.PI),
                PrimaryLabel = "mean radius (m)",
                SecondaryLabel = "laps in 20 s",
                Trace = trace
            };
        }

        public static CourseRun Figure8(Preset preset, int level)
        {
            var fx = DrivingSkillEffects.From(level, LabConfig.Driving);
            var path = BuildFigure8Path(240);
            var state = new VehicleState { X = (float)path[0].X, Z = (float)path[0].Y, Yaw = 0f };
            var trace = new List<TracePoint>();
            var progress = 0;
            var lapTime = -1.0;
            var maxLateral = 0f;
            var steps = (int)(60f / Dt);

            for (var i = 1; i <= steps; i++)
            {
                var previousProgress = progress;
                progress = AdvanceProgress(progress, state, path);
                if (lapTime < 0.0 && previousProgress > path.Count * 0.9 && progress < path.Count * 0.1)
                {
                    lapTime = i * (double)Dt;
                }

                var target = path[(progress + FigureEightLookahead) % path.Count];
                var input = FollowTarget(state, target, FigureEightSpeed);
                VehicleKinematics.Step(ref state, in input, preset.Tuning, in fx, Dt);
                maxLateral = Math.Max(maxLateral, Math.Abs(state.LateralSpeed));

                if (i % 5 == 0)
                {
                    trace.Add(new TracePoint(state.X, state.Z));
                }
            }

            return new CourseRun
            {
                Course = "figure8",
                Preset = preset.Name,
                Level = level,
                Primary = lapTime,
                PrimaryAvailable = lapTime >= 0.0,
                Secondary = maxLateral,
                PrimaryLabel = "lap time (s)",
                SecondaryLabel = "max |lateral| (m/s)",
                Trace = trace
            };
        }

        public static CourseRun Handbrake(Preset preset, int level)
        {
            var fx = DrivingSkillEffects.From(level, LabConfig.Driving);
            var state = new VehicleState { ForwardSpeed = 15f };
            var input = new VehicleInput { Throttle = 0.2f, Steer = 1f, Handbrake = true };
            var trace = new List<TracePoint>();
            var maxLateral = 0f;

            for (var i = 1; i <= 75; i++)
            {
                VehicleKinematics.Step(ref state, in input, preset.Tuning, in fx, Dt);
                maxLateral = Math.Max(maxLateral, Math.Abs(state.LateralSpeed));
                trace.Add(new TracePoint(state.X, state.Z));
            }

            return new CourseRun
            {
                Course = "handbrake",
                Preset = preset.Name,
                Level = level,
                Primary = state.Yaw * (180.0 / Math.PI),
                Secondary = maxLateral,
                PrimaryLabel = "yaw change (deg)",
                SecondaryLabel = "max |lateral| (m/s)",
                Trace = trace
            };
        }

        public static XpRun Xp(Preset preset, int level)
        {
            var fx = DrivingSkillEffects.From(level, LabConfig.Driving);
            var effectiveTop = preset.Tuning.MaxForwardSpeed * fx.TopSpeedMultiplier;
            var cruiseSpeed = XpCruiseFraction * effectiveTop;
            var meter = new DrivingXpMeter(LabConfig.Driving);
            var targets = new[]
            {
                SkillXpCost.CumulativeXp(10),
                SkillXpCost.CumulativeXp(25),
                SkillXpCost.CumulativeXp(50),
                SkillXpCost.CumulativeXp(100)
            };
            var reachedKm = new[] { -1.0, -1.0, -1.0, -1.0 };
            var trace = new List<TracePoint>();
            var totalXp = 0.0;
            var nextTarget = 0;
            var maxMeters = 2000000;

            for (var meters = 1; meters <= maxMeters; meters++)
            {
                meter.Advance(1f, cruiseSpeed, effectiveTop);
                if (meter.TryFlush(out var xp))
                {
                    totalXp += xp;
                }

                while (nextTarget < targets.Length && totalXp >= targets[nextTarget])
                {
                    reachedKm[nextTarget] = meters / 1000.0;
                    nextTarget++;
                }

                if (meters % 1000 == 0)
                {
                    trace.Add(new TracePoint(meters / 1000.0, totalXp));
                }

                if (nextTarget == targets.Length)
                {
                    break;
                }
            }

            return new XpRun
            {
                Preset = preset.Name,
                Level = level,
                KmTo10 = reachedKm[0],
                KmTo25 = reachedKm[1],
                KmTo50 = reachedKm[2],
                KmTo100 = reachedKm[3],
                Trace = trace
            };
        }

        private static List<TracePoint> BuildFigure8Path(int count)
        {
            var points = new List<TracePoint>(count);
            for (var i = 0; i < count; i++)
            {
                var t = (Math.PI * 2.0) * i / count;
                points.Add(new TracePoint(60.0 * Math.Cos(t), 30.0 * Math.Sin(2.0 * t)));
            }

            return points;
        }

        private static int AdvanceProgress(int progress, VehicleState state, List<TracePoint> path)
        {
            for (var i = 0; i < 4; i++)
            {
                var next = (progress + 1) % path.Count;
                if (DistanceSquared(state, path[next]) < DistanceSquared(state, path[progress]))
                {
                    progress = next;
                }
                else
                {
                    break;
                }
            }

            return progress;
        }

        private static VehicleInput FollowTarget(VehicleState state, TracePoint target, float targetSpeed)
        {
            var dx = (float)(target.X - state.X);
            var dz = (float)(target.Y - state.Z);
            var desiredYaw = MathF.Atan2(dx, dz);
            var error = WrapAngle(desiredYaw - state.Yaw);
            return new VehicleInput
            {
                Throttle = Clamp((targetSpeed - state.ForwardSpeed) * 0.8f, -1f, 1f),
                Steer = Clamp(error * 2.0f, -1f, 1f)
            };
        }

        private static double DistanceSquared(VehicleState state, TracePoint point)
        {
            var dx = state.X - point.X;
            var dz = state.Z - point.Y;
            return (dx * dx) + (dz * dz);
        }

        private static float WrapAngle(float angle)
        {
            while (angle > MathF.PI)
            {
                angle -= MathF.PI * 2f;
            }

            while (angle < -MathF.PI)
            {
                angle += MathF.PI * 2f;
            }

            return angle;
        }

        private static float Clamp(float value, float min, float max)
        {
            if (value < min)
            {
                return min;
            }

            return value > max ? max : value;
        }
    }
}
