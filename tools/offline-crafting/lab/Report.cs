// Small shared helpers: summary lines, output files and safe dictionary-style JSON access.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Zombera.Crafting;

namespace Zombera.OfflineCrafting.Lab
{
    public sealed class CommandResult
    {
        public string Name;
        public bool Pass;
        public string Summary;

        public static CommandResult Create(string name, bool pass, string summary)
        {
            return new CommandResult { Name = name, Pass = pass, Summary = summary };
        }
    }

    public static class Report
    {
        public static void WriteText(string fileName, List<string> lines)
        {
            File.WriteAllText(LabPaths.Output(fileName), string.Join(Environment.NewLine, lines) + Environment.NewLine, Encoding.UTF8);
        }

        public static void WriteText(string fileName, string text)
        {
            File.WriteAllText(LabPaths.Output(fileName), text, Encoding.UTF8);
        }

        public static string Number(float value, string format)
        {
            return value.ToString(format, CultureInfo.InvariantCulture);
        }

        public static string Percent(int count, int total, string format)
        {
            var value = total <= 0 ? 0f : 100f * count / total;
            return value.ToString(format, CultureInfo.InvariantCulture);
        }
    }

    public static class JsonAccess
    {
        public static Dictionary<string, object> Object(object raw)
        {
            return raw as Dictionary<string, object>;
        }

        public static List<object> Array(object raw)
        {
            return raw as List<object>;
        }

        public static string String(Dictionary<string, object> obj, string key, string fallback)
        {
            object raw;
            if (obj == null || !obj.TryGetValue(key, out raw) || raw == null)
            {
                return fallback;
            }

            var text = raw as string;
            return text ?? fallback;
        }

        public static double Number(Dictionary<string, object> obj, string key, double fallback)
        {
            object raw;
            if (obj == null || !obj.TryGetValue(key, out raw) || raw == null)
            {
                return fallback;
            }

            return raw is double ? (double)raw : fallback;
        }

        public static int Int(Dictionary<string, object> obj, string key, int fallback)
        {
            return (int)Math.Round(Number(obj, key, fallback), MidpointRounding.AwayFromZero);
        }

        public static List<string> Strings(Dictionary<string, object> obj, string key)
        {
            var result = new List<string>();
            object raw;
            if (obj == null || !obj.TryGetValue(key, out raw))
            {
                return result;
            }

            var array = raw as List<object>;
            if (array == null)
            {
                return result;
            }

            for (var i = 0; i < array.Count; i++)
            {
                var text = array[i] as string;
                if (!string.IsNullOrEmpty(text))
                {
                    result.Add(text);
                }
            }

            return result;
        }

        public static object ParseFile(string path, out List<string> errors, out string text)
        {
            errors = new List<string>();
            text = null;
            if (!File.Exists(path))
            {
                errors.Add("file not found: " + path);
                return null;
            }

            text = File.ReadAllText(path);
            try
            {
                return MiniJson.Parse(text);
            }
            catch (MiniJsonException exception)
            {
                errors.Add(Path.GetFileName(path) + ": " + exception.Message);
                return null;
            }
        }
    }
}
