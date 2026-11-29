// STAND-IN for Unity's JsonUtility, which does not exist outside the editor. This models the rules that
// matter for save DTOs: only public instance fields and private [SerializeField] fields are persisted;
// static, const, readonly and [NonSerialized] fields are not; properties are never persisted by JsonUtility.
//
// It deliberately FAILS (throws UnsupportedSerializedFieldException) instead of silently dropping data that
// JsonUtility would lose: a Dictionary field, a settable property, an interface/object field, or a nested
// type with no [Serializable]. Supported field types are the JsonUtility primitives, string, enum, arrays,
// List<T>, and [Serializable] classes/structs. The text encoding is not modelled - values are copied through
// a JSON-shaped node tree - but every value that reaches a node is the exact CLR value.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;

namespace Zombera.Logic.WantedFactionSave
{
    internal sealed class UnsupportedSerializedFieldException : Exception
    {
        public UnsupportedSerializedFieldException(string path, string reason)
            : base($"{path}: {reason}")
        {
            Path = path;
        }

        public string Path { get; }
    }

    internal abstract class JsonNode
    {
    }

    internal sealed class JsonObject : JsonNode
    {
        private readonly Dictionary<string, JsonNode> _fields = new(StringComparer.Ordinal);

        public int Count => _fields.Count;

        public IEnumerable<string> Names => _fields.Keys;

        public void Add(string name, JsonNode node) => _fields[name] = node;

        public bool TryGet(string name, out JsonNode node) => _fields.TryGetValue(name, out node);
    }

    internal sealed class JsonArray : JsonNode
    {
        public List<JsonNode> Items { get; } = new();
    }

    internal sealed class JsonValue : JsonNode
    {
        public JsonValue(object value) => Value = value;

        public object Value { get; }
    }

    internal static class JsonUtilityStandIn
    {
        public static T RoundTrip<T>(T value)
            where T : class, new()
        {
            return Deserialize<T>(Serialize(value));
        }

        public static JsonObject Serialize(object value)
        {
            if (value == null) return new JsonObject();

            var type = value.GetType();
            ValidateType(type, type.Name, new HashSet<Type>());
            return WriteObject(value, type, type.Name);
        }

        public static T Deserialize<T>(JsonObject node)
            where T : class, new()
        {
            ValidateType(typeof(T), typeof(T).Name, new HashSet<Type>());
            var instance = new T();
            ReadObject(instance, typeof(T), node ?? new JsonObject(), typeof(T).Name);
            return instance;
        }

        private static JsonObject WriteObject(object value, Type type, string path)
        {
            var result = new JsonObject();
            var fields = GetSerializedFields(type, path);
            for (var i = 0; i < fields.Count; i++)
            {
                var field = fields[i];
                var fieldPath = path + "." + field.Name;
                result.Add(field.Name, WriteValue(field.FieldType, field.GetValue(value), fieldPath));
            }

            return result;
        }

        private static void ReadObject(object target, Type type, JsonObject node, string path)
        {
            var fields = GetSerializedFields(type, path);
            for (var i = 0; i < fields.Count; i++)
            {
                var field = fields[i];
                if (!node.TryGet(field.Name, out var child)) continue;
                field.SetValue(target, ReadValue(child, field.FieldType, path + "." + field.Name));
            }
        }

        private static JsonNode WriteValue(Type declaredType, object value, string path)
        {
            var type = Nullable.GetUnderlyingType(declaredType) ?? declaredType;
            ValidateType(type, path, new HashSet<Type>());

            if (type == typeof(string)) return new JsonValue(value);
            if (type.IsEnum) return WriteEnum(type, value);
            if (IsPrimitive(type)) return new JsonValue(value);
            if (type.IsArray) return WriteArray(type.GetElementType(), value, path);
            if (IsList(type, out var listElementType)) return WriteList(listElementType, value, path);

            // JsonUtility never writes null for a [Serializable] class field; it writes a default instance.
            return WriteObject(value ?? Activator.CreateInstance(type, nonPublic: true), type, path);
        }

        private static JsonValue WriteEnum(Type type, object value)
        {
            var underlying = Enum.GetUnderlyingType(type);
            var raw = value == null ? 0 : Convert.ChangeType(value, underlying, CultureInfo.InvariantCulture);
            return new JsonValue(raw);
        }

        private static JsonArray WriteArray(Type elementType, object value, string path)
        {
            var array = new JsonArray();
            if (value == null) return array;

            var items = (Array)value;
            for (var i = 0; i < items.Length; i++)
            {
                array.Items.Add(WriteValue(elementType, items.GetValue(i), path + "[" + i + "]"));
            }

            return array;
        }

        private static JsonArray WriteList(Type elementType, object value, string path)
        {
            var list = new JsonArray();
            if (value == null) return list;

            var items = (IList)value;
            for (var i = 0; i < items.Count; i++)
            {
                list.Items.Add(WriteValue(elementType, items[i], path + "[" + i + "]"));
            }

            return list;
        }

        private static object ReadValue(JsonNode node, Type declaredType, string path)
        {
            var type = Nullable.GetUnderlyingType(declaredType) ?? declaredType;

            if (type == typeof(string)) return ((JsonValue)node).Value as string;

            if (type.IsEnum)
            {
                var raw = ((JsonValue)node).Value;
                var underlying = Enum.GetUnderlyingType(type);
                var converted = Convert.ChangeType(raw, underlying, CultureInfo.InvariantCulture);
                return Enum.ToObject(type, converted);
            }

            if (IsPrimitive(type))
            {
                var raw = ((JsonValue)node).Value;
                return Convert.ChangeType(raw, type, CultureInfo.InvariantCulture);
            }

            if (type.IsArray)
            {
                var elementType = type.GetElementType();
                var items = ((JsonArray)node).Items;
                var array = Array.CreateInstance(elementType, items.Count);
                for (var i = 0; i < items.Count; i++)
                {
                    array.SetValue(ReadValue(items[i], elementType, path + "[" + i + "]"), i);
                }

                return array;
            }

            if (IsList(type, out var listElementType))
            {
                var items = ((JsonArray)node).Items;
                var list = (IList)Activator.CreateInstance(type, nonPublic: true);
                for (var i = 0; i < items.Count; i++)
                {
                    list.Add(ReadValue(items[i], listElementType, path + "[" + i + "]"));
                }

                return list;
            }

            var instance = Activator.CreateInstance(type, nonPublic: true);
            ReadObject(instance, type, (JsonObject)node, path);
            return instance;
        }

        private static void ValidateType(Type declaredType, string path, HashSet<Type> visiting)
        {
            var type = Nullable.GetUnderlyingType(declaredType) ?? declaredType;

            if (IsDirectlySupported(type)) return;

            if (type.IsArray)
            {
                ValidateType(type.GetElementType(), path + "[]", visiting);
                return;
            }

            if (IsList(type, out var elementType))
            {
                ValidateType(elementType, path + "[]", visiting);
                return;
            }

            EnsureSerializable(type, path);

            if (!visiting.Add(type)) return;
            ValidateFields(type, path, visiting);
            visiting.Remove(type);
        }

        private static bool IsDirectlySupported(Type type)
        {
            return type == typeof(string) || type.IsEnum || IsPrimitive(type);
        }

        private static void EnsureSerializable(Type type, string path)
        {
            if (IsDictionary(type))
            {
                throw new UnsupportedSerializedFieldException(path,
                    "Dictionary fields are silently dropped by JsonUtility; store a List<T> instead");
            }

            if (IsNonConcrete(type))
            {
                throw new UnsupportedSerializedFieldException(path,
                    $"{type.Name} is not a concrete serializable type");
            }

            if (typeof(UnityEngine.Object).IsAssignableFrom(type))
            {
                throw new UnsupportedSerializedFieldException(path,
                    $"{type.Name} is a UnityEngine.Object reference; references are not modelled by this stand-in");
            }

            if (!HasSerializableAttribute(type))
            {
                throw new UnsupportedSerializedFieldException(path,
                    $"{type.Name} is not marked [Serializable], so JsonUtility would silently drop it");
            }
        }

        private static bool IsNonConcrete(Type type)
        {
            return type.IsInterface || type.IsAbstract || type == typeof(object) || type.IsPointer;
        }

        private static void ValidateFields(Type type, string path, HashSet<Type> visiting)
        {
            var fields = GetSerializedFields(type, path);
            for (var i = 0; i < fields.Count; i++)
            {
                ValidateType(fields[i].FieldType, path + "." + fields[i].Name, visiting);
            }
        }

        private static List<FieldInfo> GetSerializedFields(Type type, string path)
        {
            var hierarchy = BuildTypeHierarchy(type);
            var fields = new List<FieldInfo>();
            for (var h = 0; h < hierarchy.Count; h++)
            {
                var declared = hierarchy[h];
                EnsureNoSettableProperty(declared, path);
                CollectSerializedFields(declared, fields);
            }

            return fields;
        }

        private static List<Type> BuildTypeHierarchy(Type type)
        {
            var hierarchy = new List<Type>();
            for (var current = type; current != null && current != typeof(object); current = current.BaseType)
            {
                hierarchy.Insert(0, current);
            }

            return hierarchy;
        }

        private static void EnsureNoSettableProperty(Type declared, string path)
        {
            var properties = declared.GetProperties(BindingFlags.Instance | BindingFlags.Public |
                                                    BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            for (var p = 0; p < properties.Length; p++)
            {
                var property = properties[p];
                if (!IsPublicSettableProperty(property)) continue;
                throw new UnsupportedSerializedFieldException(path + "." + property.Name,
                    "a settable property is not persisted by JsonUtility; use a field");
            }
        }

        private static bool IsPublicSettableProperty(PropertyInfo property)
        {
            var setter = property.SetMethod;
            return setter != null && setter.IsPublic && property.GetIndexParameters().Length == 0;
        }

        private static void CollectSerializedFields(Type declared, List<FieldInfo> fields)
        {
            var declaredFields = declared.GetFields(BindingFlags.Instance | BindingFlags.Public |
                                                    BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            for (var f = 0; f < declaredFields.Length; f++)
            {
                var field = declaredFields[f];
                if (IsSerializedField(field)) fields.Add(field);
            }
        }

        private static bool IsSerializedField(FieldInfo field)
        {
            if (field.IsStatic || field.IsLiteral || field.IsInitOnly) return false;
            if (field.GetCustomAttribute<NonSerializedAttribute>() != null) return false;
            if (field.IsPublic) return true;
            return field.GetCustomAttribute<UnityEngine.SerializeField>() != null;
        }

        private static bool IsList(Type type, out Type elementType)
        {
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
            {
                elementType = type.GetGenericArguments()[0];
                return true;
            }

            elementType = null;
            return false;
        }

        private static bool IsDictionary(Type type)
        {
            if (typeof(IDictionary).IsAssignableFrom(type)) return true;

            var interfaces = type.GetInterfaces();
            for (var i = 0; i < interfaces.Length; i++)
            {
                if (interfaces[i].IsGenericType &&
                    interfaces[i].GetGenericTypeDefinition() == typeof(IDictionary<,>)) return true;
            }

            return false;
        }

        private static bool HasSerializableAttribute(Type type)
        {
            return type.GetCustomAttribute<SerializableAttribute>() != null;
        }

        private static bool IsPrimitive(Type type)
        {
            return type == typeof(bool) || type == typeof(byte) || type == typeof(sbyte) ||
                   type == typeof(short) || type == typeof(ushort) || type == typeof(int) ||
                   type == typeof(uint) || type == typeof(long) || type == typeof(ulong) ||
                   type == typeof(float) || type == typeof(double);
        }
    }
}
