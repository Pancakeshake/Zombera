// Models Unity JsonUtility with System.Text.Json: public fields included, unknown keys ignored, and a
// key missing from JSON leaves the C# field initialiser's value because the parameterless constructor
// runs first. This shim proves the managed DTO shapes; it does NOT prove the native JsonUtility.
using System.Text.Json;

namespace UnityEngine
{
    public static class JsonUtility
    {
        private static readonly JsonSerializerOptions Options = new() { IncludeFields = true };

        public static string ToJson(object value) => JsonSerializer.Serialize(value, value.GetType(), Options);

        public static string ToJson(object value, bool prettyPrint) => ToJson(value);

        public static T FromJson<T>(string json) => JsonSerializer.Deserialize<T>(json, Options);
    }
}
