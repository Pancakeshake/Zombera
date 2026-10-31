// C3 regression guard: JsonUtility silently drops whole fields, so the save DTOs are walked
// recursively and every shape it cannot serialize is reported (used by CraftingSaveShapeTests).
using System;
using System.Collections.Generic;
using System.Reflection;

namespace Zombera.Tests.EditMode.Crafting
{
    internal static class JsonUtilityShape
    {
        private const BindingFlags PublicInstance = BindingFlags.Public | BindingFlags.Instance;

        public static List<string> FindProblems(Type root)
        {
            var problems = new List<string>();
            if (root == null)
            {
                problems.Add("root: null");
                return problems;
            }

            Visit(root, root.Name, problems, new HashSet<Type>());
            return problems;
        }

        private static void Visit(Type type, string path, List<string> problems, HashSet<Type> seen)
        {
            if (type == null || IsLeaf(type))
            {
                return;
            }

            var elementType = ElementType(type);
            if (elementType != null)
            {
                VisitElement(elementType, path, problems, seen);
                return;
            }

            if (type.IsInterface || type.IsAbstract)
            {
                problems.Add(path + ": interface/abstract field type is not serialized");
                return;
            }

            if (!IsSerializable(type))
            {
                problems.Add(path + ": " + type.Name + " is not [Serializable]");
                return;
            }

            if (!seen.Add(type))
            {
                return;
            }

            var fields = type.GetFields(PublicInstance);
            if (fields.Length == 0 && HasSettableProperty(type))
            {
                problems.Add(path + ": property-only state (JsonUtility ignores properties)");
            }
            else
            {
                ReportSettableProperties(type, path, problems);
            }

            for (var i = 0; i < fields.Length; i++)
            {
                VisitField(fields[i], path, problems, seen);
            }
        }

        private static void VisitField(
            FieldInfo field,
            string path,
            List<string> problems,
            HashSet<Type> seen)
        {
            var fieldPath = path + "." + field.Name;
            var fieldType = field.FieldType;

            if (IsDictionary(fieldType))
            {
                problems.Add(fieldPath + ": Dictionary is not serialized");
                return;
            }

            if (Nullable.GetUnderlyingType(fieldType) != null)
            {
                problems.Add(fieldPath + ": nullable value type is not serialized");
                return;
            }

            if (fieldType.IsInterface || fieldType.IsAbstract)
            {
                problems.Add(fieldPath + ": interface/abstract field type is not serialized");
                return;
            }

            Visit(fieldType, fieldPath, problems, seen);
        }

        private static void VisitElement(
            Type elementType,
            string path,
            List<string> problems,
            HashSet<Type> seen)
        {
            if (IsDictionary(elementType) || elementType.IsInterface || elementType.IsAbstract)
            {
                problems.Add(path + ": unsupported list element type " + elementType.Name);
                return;
            }

            if (Nullable.GetUnderlyingType(elementType) != null)
            {
                problems.Add(path + ": nullable list element type is not serialized");
                return;
            }

            if (!IsLeaf(elementType) && !IsSerializable(elementType))
            {
                problems.Add(path + ": list element type " + elementType.Name + " is not [Serializable]");
                return;
            }

            Visit(elementType, path + "[]", problems, seen);
        }

        private static void ReportSettableProperties(Type type, string path, List<string> problems)
        {
            var properties = type.GetProperties(PublicInstance);
            for (var i = 0; i < properties.Length; i++)
            {
                var property = properties[i];
                if (property.CanWrite && property.GetIndexParameters().Length == 0)
                {
                    problems.Add(path + "." + property.Name + ": settable property is not serialized");
                }
            }
        }

        private static bool HasSettableProperty(Type type)
        {
            var properties = type.GetProperties(PublicInstance);
            for (var i = 0; i < properties.Length; i++)
            {
                if (properties[i].CanWrite && properties[i].GetIndexParameters().Length == 0)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsDictionary(Type type)
        {
            return type.IsGenericType &&
                   type.GetGenericTypeDefinition() == typeof(Dictionary<,>);
        }

        private static bool IsLeaf(Type type)
        {
            return type.IsPrimitive ||
                   type.IsEnum ||
                   type == typeof(string) ||
                   type == typeof(decimal);
        }

        private static bool IsSerializable(Type type)
        {
            return type.IsDefined(typeof(SerializableAttribute), false);
        }

        private static Type ElementType(Type type)
        {
            if (type.IsArray)
            {
                return type.GetElementType();
            }

            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
            {
                return type.GetGenericArguments()[0];
            }

            return null;
        }
    }
}
