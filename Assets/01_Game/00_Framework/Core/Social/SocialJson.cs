// Minimal dependency-free JSON reader/writer for the social data files (no third-party JSON libraries).
// The value model and parser entry points live here; the scanner is in SocialJson.Reader.cs.
using System;
using System.Collections.Generic;

namespace Zombera.Social
{
    public enum SocialJsonKind
    {
        Null = 0,
        Bool,
        Number,
        String,
        Array,
        Object
    }

    public struct SocialJsonMember
    {
        public string Name;
        public SocialJsonValue Value;
    }

    public sealed class SocialJsonValue
    {
        public SocialJsonKind Kind;
        public bool BoolValue;
        public double NumberValue;
        public string StringValue;
        public List<SocialJsonValue> Items;
        public List<SocialJsonMember> Members;

        public int Count
        {
            get
            {
                if (Kind == SocialJsonKind.Array)
                {
                    return Items == null ? 0 : Items.Count;
                }

                if (Kind == SocialJsonKind.Object)
                {
                    return Members == null ? 0 : Members.Count;
                }

                return 0;
            }
        }

        public SocialJsonValue this[int index]
        {
            get { return Items[index]; }
        }

        public SocialJsonValue Get(string name)
        {
            if (Kind != SocialJsonKind.Object || Members == null || name == null)
            {
                return null;
            }

            for (int i = 0; i < Members.Count; i++)
            {
                if (string.Equals(Members[i].Name, name, StringComparison.Ordinal))
                {
                    return Members[i].Value;
                }
            }

            return null;
        }

        public bool Has(string name)
        {
            return Get(name) != null;
        }

        public string AsString(string fallback)
        {
            return Kind == SocialJsonKind.String ? StringValue : fallback;
        }

        public int AsInt(int fallback)
        {
            if (Kind != SocialJsonKind.Number)
            {
                return fallback;
            }

            return (int)Math.Round(NumberValue, MidpointRounding.AwayFromZero);
        }

        public float AsFloat(float fallback)
        {
            return Kind == SocialJsonKind.Number ? (float)NumberValue : fallback;
        }

        public bool AsBool(bool fallback)
        {
            return Kind == SocialJsonKind.Bool ? BoolValue : fallback;
        }

        public string GetString(string name, string fallback)
        {
            SocialJsonValue value = Get(name);
            return value == null ? fallback : value.AsString(fallback);
        }

        public int GetInt(string name, int fallback)
        {
            SocialJsonValue value = Get(name);
            return value == null ? fallback : value.AsInt(fallback);
        }

        public float GetFloat(string name, float fallback)
        {
            SocialJsonValue value = Get(name);
            return value == null ? fallback : value.AsFloat(fallback);
        }

        public bool GetBool(string name, bool fallback)
        {
            SocialJsonValue value = Get(name);
            return value == null ? fallback : value.AsBool(fallback);
        }

        public string[] GetStringArray(string name)
        {
            SocialJsonValue value = Get(name);
            if (value == null || value.Kind != SocialJsonKind.Array)
            {
                return new string[0];
            }

            var result = new string[value.Items.Count];
            for (int i = 0; i < result.Length; i++)
            {
                result[i] = value.Items[i].AsString(string.Empty);
            }

            return result;
        }
    }

    public static partial class SocialJson
    {
        public static SocialJsonValue Parse(string text)
        {
            string error;
            SocialJsonValue value;
            if (!TryParse(text, out value, out error))
            {
                throw new FormatException(error);
            }

            return value;
        }

        public static bool TryParse(string text, out SocialJsonValue value, out string error)
        {
            value = null;
            error = null;
            if (text == null)
            {
                error = "JSON text is null.";
                return false;
            }

            var reader = new Reader(text);
            try
            {
                reader.SkipWhitespace();
                value = reader.ReadValue();
                reader.SkipWhitespace();
                if (!reader.AtEnd)
                {
                    error = reader.Error("Trailing characters after the JSON value.");
                    value = null;
                    return false;
                }

                return true;
            }
            catch (FormatException exception)
            {
                error = exception.Message;
                value = null;
                return false;
            }
        }
    }
}
