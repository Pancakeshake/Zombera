// Just enough of UnityEngine for the real SaveSystem sources to run under dotnet test.
// Application.persistentDataPath throws, so a test that forgets its throwaway folder fails
// instead of reaching the real Saves folder.

using System;
using System.Text.Json;

namespace UnityEngine
{
    public class Object { }

    public class MonoBehaviour : Object { }

    [AttributeUsage(AttributeTargets.Field)]
    public sealed class SerializeField : Attribute { }

    public static class Application
    {
        public static string version => "offline";

        public static string persistentDataPath =>
            throw new InvalidOperationException("Offline tests must set a throwaway save folder.");
    }

    public static class Debug
    {
        public static void Log(object message) { }
        public static void LogWarning(object message) { }
        public static void LogError(object message) { }
        public static void Log(object message, Object context) { }
        public static void LogWarning(object message, Object context) { }
        public static void LogError(object message, Object context) { }
    }

    public static class JsonUtility
    {
        private static readonly JsonSerializerOptions Options = new() { IncludeFields = true };

        public static string ToJson(object value) => JsonSerializer.Serialize(value, value.GetType(), Options);

        public static string ToJson(object value, bool prettyPrint) => ToJson(value);

        public static T FromJson<T>(string json) => JsonSerializer.Deserialize<T>(json, Options);
    }
}
