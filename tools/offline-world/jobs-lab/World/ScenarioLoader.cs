// ScenarioLoader.cs — reads a scenario JSON and validates the names the runner and assertions rely on.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Zombera.Jobs;

namespace Zombera.JobsLab.World
{
    internal static class ScenarioLoader
    {
        private static readonly JsonSerializerOptions Options = new()
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        };

        public static ScenarioModel Load(string path)
        {
            var json = File.ReadAllText(path);
            ScenarioModel model;
            try
            {
                model = JsonSerializer.Deserialize<ScenarioModel>(json, Options);
            }
            catch (JsonException exception)
            {
                throw new InvalidDataException("scenario " + Path.GetFileName(path) + ": " + exception.Message, exception);
            }

            if (model == null)
            {
                throw new InvalidDataException("scenario " + Path.GetFileName(path) + ": empty document");
            }

            model.Name = string.IsNullOrEmpty(model.Name) ? Path.GetFileNameWithoutExtension(path) : model.Name;
            Validate(model, Path.GetFileName(path));
            return model;
        }

        private static void Validate(ScenarioModel model, string file)
        {
            if (model.Workers.Count == 0)
            {
                throw new InvalidDataException(file + ": no workers");
            }

            if (model.Jobs.Count == 0)
            {
                throw new InvalidDataException(file + ": no jobs");
            }

            var workers = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < model.Workers.Count; i++)
            {
                var worker = model.Workers[i];
                if (string.IsNullOrEmpty(worker.Name))
                {
                    throw new InvalidDataException(file + ": worker " + i + " has no name");
                }

                if (!workers.Add(worker.Name))
                {
                    throw new InvalidDataException(file + ": duplicate worker " + worker.Name);
                }

                if (worker.Id <= 0)
                {
                    worker.Id = i + 1;
                }

                if (string.IsNullOrEmpty(worker.SaveKey))
                {
                    worker.SaveKey = worker.Name.ToLowerInvariant();
                }
            }

            var jobs = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < model.Jobs.Count; i++)
            {
                var job = model.Jobs[i];
                if (string.IsNullOrEmpty(job.Name))
                {
                    throw new InvalidDataException(file + ": job " + i + " has no name");
                }

                if (!jobs.Add(job.Name))
                {
                    throw new InvalidDataException(file + ": duplicate job " + job.Name);
                }

                if (string.IsNullOrEmpty(job.TypeId))
                {
                    throw new InvalidDataException(file + ": job " + job.Name + " has no typeId");
                }

                if (string.IsNullOrEmpty(job.ColumnId))
                {
                    job.ColumnId = JobColumns.ColumnOfType(job.TypeId);
                }

                if (string.IsNullOrEmpty(job.ColumnId) || JobColumns.IndexOf(job.ColumnId) < 0)
                {
                    throw new InvalidDataException(file + ": job " + job.Name + " has no known column");
                }
            }
        }

        public static NoiseClass ParseNoise(string value)
        {
            switch (value)
            {
                case "Silent": return NoiseClass.Silent;
                case "Quiet": return NoiseClass.Quiet;
                case "Loud": return NoiseClass.Loud;
                default: return NoiseClass.Normal;
            }
        }

        public static OwnerKind ParseOwnerKind(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return OwnerKind.None;
            }

            return Enum.TryParse<OwnerKind>(value, true, out var kind) ? kind : OwnerKind.None;
        }

        public static ThreatPosture ParsePosture(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return ThreatPosture.Calm;
            }

            return Enum.TryParse<ThreatPosture>(value, true, out var posture) ? posture : ThreatPosture.Calm;
        }

        public static AwarenessKind ParseAwareness(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return AwarenessKind.Suspicious;
            }

            return Enum.TryParse<AwarenessKind>(value, true, out var kind) ? kind : AwarenessKind.Suspicious;
        }

        public static RangeLeash ParseLeash(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return RangeLeash.Anywhere;
            }

            return Enum.TryParse<RangeLeash>(value, true, out var leash) ? leash : RangeLeash.Anywhere;
        }

        public static InterruptReason ParseInterrupt(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return InterruptReason.Ordered;
            }

            return Enum.TryParse<InterruptReason>(value, true, out var reason) ? reason : InterruptReason.Ordered;
        }

        public static ScheduleSlot[] ParseSchedule(string preset, int[] slots)
        {
            if (slots != null && slots.Length >= DaySchedule.HourCount)
            {
                var custom = new ScheduleSlot[DaySchedule.HourCount];
                for (var i = 0; i < DaySchedule.HourCount; i++)
                {
                    custom[i] = (ScheduleSlot)Math.Clamp(slots[i], 0, 3);
                }

                return custom;
            }

            switch (preset == null ? "any" : preset.ToLowerInvariant())
            {
                case "dayshift": return DaySchedule.DayShift();
                case "nightwatch": return DaySchedule.NightWatch();
                default: return DaySchedule.AnyTime();
            }
        }
    }
}
