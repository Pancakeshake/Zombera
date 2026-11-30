using System.Diagnostics;
using System.Reflection;
using Xunit;

namespace ZomberaOrchHub.Tests;

public static class TestRunnerMain
{
    public static async Task<int> Main()
    {
        var asm = typeof(TestRunnerMain).Assembly;
        var facts = asm.GetTypes()
            .Where(t => t.IsClass && !t.IsAbstract)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .Where(m => m.GetCustomAttribute<FactAttribute>() is not null)
                .Select(m => (Type: t, Method: m)))
            .OrderBy(x => x.Type.Name)
            .ThenBy(x => x.Method.Name)
            .ToList();

        var passed = 0;
        var failed = 0;
        foreach (var (type, method) in facts)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                var inst = Activator.CreateInstance(type)!;
                var ret = method.Invoke(inst, null);
                if (ret is Task task) await task;
                if (inst is IAsyncDisposable ad) await ad.DisposeAsync();
                else if (inst is IDisposable d) d.Dispose();
                sw.Stop();
                passed++;
                Console.WriteLine($"  PASS  {type.Name}.{method.Name} ({sw.ElapsedMilliseconds} ms)");
            }
            catch (Exception ex)
            {
                sw.Stop();
                failed++;
                var inner = ex is TargetInvocationException tie && tie.InnerException is not null ? tie.InnerException : ex;
                Console.WriteLine($"  FAIL  {type.Name}.{method.Name} ({sw.ElapsedMilliseconds} ms): {inner.Message}");
            }
        }

        Console.WriteLine($"\nZomberaOrchHub.Tests: {passed} passed, {failed} failed ({facts.Count} total)");
        return failed == 0 ? 0 : 1;
    }
}
