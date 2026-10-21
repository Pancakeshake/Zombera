// QueueRuntimeResourcesRebake.cs — queues RuntimeResourcesBake.Bake() through EditorJobQueue.
//
// Bake() regenerates Assets/Resources/World/StreamedCityCatalog.asset, which takes longer than the 30 s
// main-thread budget a direct tool call is allowed (AGENTS.md section 9), so it MUST run as a queued job.
// The job writes its result to artifacts/jobs/last-job.txt - read that file, not the console.

using System;
using System.Reflection;
using Zombera.Editor;

public static class QueueRuntimeResourcesRebake
{
    public static object Run()
    {
        var queued = EditorJobQueue.TryBegin("rebuild-runtime-resources", ExecuteBake, out var error);

        return queued
            ? "queued -> " + EditorJobQueue.StatusPath
            : "refused: " + error;
    }

    private static EditorJobResult ExecuteBake()
    {
        try
        {
            var type = FindType("RuntimeResourcesBake");
            if (type == null)
                return EditorJobResult.Failure("RuntimeResourcesBake type not found");

            var method = type.GetMethod("Bake", BindingFlags.Public | BindingFlags.Static);
            if (method == null)
                return EditorJobResult.Failure("Bake() not found on " + type.FullName);

            var result = method.Invoke(null, null);
            return EditorJobResult.Success(result != null ? result.ToString() : "Bake() returned null");
        }
        catch (Exception exception)
        {
            var inner = exception is TargetInvocationException && exception.InnerException != null
                ? exception.InnerException
                : exception;

            return EditorJobResult.Failure(inner.GetType().Name + ": " + inner.Message);
        }
    }

    private static Type FindType(string simpleName)
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            Type[] types;
            try
            {
                types = assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException partial)
            {
                types = partial.Types;
            }
            catch (Exception)
            {
                continue;
            }

            if (types == null) continue;

            for (var i = 0; i < types.Length; i++)
                if (types[i] != null && types[i].Name == simpleName)
                    return types[i];
        }

        return null;
    }
}
