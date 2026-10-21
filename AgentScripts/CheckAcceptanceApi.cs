// CheckAcceptanceApi.cs
// Compiles and calls the acceptance gate's entry point, so a missing type, a changed signature or a null-guard
// regression surfaces here as a diagnostic or a message rather than three stages into a pipeline run.
using Zombera.Editor;

public static class CheckAcceptanceApi
{
    public static string Run()
    {
        var strict = UmaFitAcceptance.Limits.For(UmaFitQuality.Strict);
        var relaxed = UmaFitAcceptance.Limits.For(UmaFitQuality.Relaxed);

        // Deliberately empty input: this walks the guard clauses and the verdict formatting, and must not throw.
        var empty = UmaFitAcceptance.Analyze(null, null, null, null, 0f, UmaFitQuality.Strict, 0.15f);

        return "strict chord=" + strict.ChordFraction + " gap=" + strict.CoverageGapMetres +
               " stretchGrowth=" + strict.StretchGrowth +
               " | relaxed gap=" + relaxed.CoverageGapMetres +
               " | empty run: acceptable=" + empty.Acceptable + " failures=" + empty.Failures.Count +
               ", growth=" + empty.EdgeGrowth.ToString("F2") +
               ", rejectedBehind=" + empty.RejectedBehind + " rejectedFacing=" + empty.RejectedFacing +
               " | " + empty.Describe().Split('\n')[0];
    }
}
