using System;
using System.Reflection;
using System.Text;
using UnityEngine;

/// <summary>
///     Runs the <c>SeatingRuleTests</c> bodies directly, by reflection, without the Test Runner.
/// </summary>
/// <remarks>
///     <para>
///     WHY THIS EXISTS. The Test Runner refuses to start while any open scene is dirty, and it is not merely a
///     refusal: a dirty Prop Studio WEDGES <c>RetrieveTestList</c> and needs an editor restart, which would
///     also put the user's unsaved workbench at risk. The seating tests are pure geometry with no scene
///     dependency at all, so the only thing standing between them and a verdict was the runner's own
///     precondition — and a test that has never been executed is not evidence.
///     </para>
///     <para>
///     IT IS A STOPGAP, NOT A REPLACEMENT. <c>unity test --mode EditMode --filter SeatingRuleTests</c> remains
///     the real entry point, and should be run once the studio scene is clean; this only closes the window
///     where it cannot be. It invokes the SAME methods, so a failure here is a real failure of the same code.
///     </para>
/// </remarks>
public static class RunSeatingRuleTests
{
    private const string TypeName =
        "Zombera.Tests.Editor.BathroomLayout.SeatingRuleTests, Zombera.Tests.BathroomLayout";

    public static string Run()
    {
        var sb = new StringBuilder(4096);
        var passed = 0;
        var failed = 0;

        var type = Type.GetType(TypeName);
        if (type == null)
            return "could not load " + TypeName + " - is the test assembly compiled?";

        var instance = Activator.CreateInstance(type);
        var methods = type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
        Array.Sort(methods, (a, b) => string.CompareOrdinal(a.Name, b.Name));

        sb.AppendLine($"RUNNING {type.FullName} by reflection (the Test Runner is unavailable on a dirty scene).");

        foreach (var method in methods)
        {
            // Only the [Test] methods: anything else on the class is a helper, and a helper invoked with no
            // arguments would report a false failure rather than a skipped test.
            var attributes = method.GetCustomAttributes(true);
            var isTest = false;
            foreach (var attribute in attributes)
                if (attribute.GetType().Name == "TestAttribute")
                    isTest = true;

            if (!isTest || method.GetParameters().Length != 0)
                continue;

            try
            {
                method.Invoke(instance, null);
                passed++;
                sb.AppendLine($"  PASS  {method.Name}");
            }
            catch (TargetInvocationException tie)
            {
                failed++;
                sb.AppendLine($"  FAIL  {method.Name}");
                sb.AppendLine($"        {tie.InnerException?.Message}");
            }
            catch (Exception ex)
            {
                failed++;
                sb.AppendLine($"  ERROR {method.Name}: {ex.Message}");
            }
        }

        sb.AppendLine();
        sb.AppendLine(failed == 0
            ? $"PASS - {passed} test(s) ran and all held."
            : $"FAIL - {failed} of {passed + failed} test(s) did not hold.");

        Debug.Log(sb.ToString());
        return sb.ToString();
    }
}
