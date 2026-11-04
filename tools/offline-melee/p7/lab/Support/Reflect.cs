// Reflection helpers. The linked manager's per-frame entry point and its private fields are the only way
// in without editing product code, which this task forbids.

using System;
using System.Reflection;

namespace Zombera.OfflineCombat
{
    public static class Reflect
    {
        private const BindingFlags Instance =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        public static object Get(object target, string fieldName)
        {
            var field = target.GetType().GetField(fieldName, Instance);
            if (field == null) throw new InvalidOperationException($"field {fieldName} not found on {target.GetType()}");
            return field.GetValue(target);
        }

        public static object GetStatic(Type type, string fieldName)
        {
            var field = type.GetField(fieldName, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (field == null) throw new InvalidOperationException($"static field {fieldName} not found on {type}");
            return field.GetValue(null);
        }

        public static void Set(object target, string fieldName, object value)
        {
            var field = target.GetType().GetField(fieldName, Instance);
            if (field == null) throw new InvalidOperationException($"field {fieldName} not found on {target.GetType()}");
            field.SetValue(target, value);
        }

        public static void SetStatic(Type type, string fieldName, object value)
        {
            var field = type.GetField(fieldName, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (field == null) throw new InvalidOperationException($"static field {fieldName} not found on {type}");
            field.SetValue(null, value);
        }

        public static object Call(object target, string methodName, params object[] args)
        {
            var method = Find(target.GetType(), methodName, args.Length);
            return method.Invoke(target, args);
        }

        public static object CallStatic(Type type, string methodName, params object[] args)
        {
            var method = type.GetMethod(methodName,
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null,
                System.Array.ConvertAll(args, argument => argument?.GetType() ?? typeof(object)), null);
            if (method == null) throw new InvalidOperationException($"static method {methodName} not found on {type}");
            return method.Invoke(null, args);
        }

        private static MethodInfo Find(Type type, string methodName, int argumentCount)
        {
            for (var t = type; t != null; t = t.BaseType)
            {
                var methods = t.GetMethods(Instance | BindingFlags.DeclaredOnly);
                foreach (var method in methods)
                {
                    if (method.Name == methodName && method.GetParameters().Length == argumentCount)
                        return method;
                }
            }

            throw new InvalidOperationException($"method {methodName}/{argumentCount} not found on {type}");
        }
    }
}
