using System.Text;
using System.Text.RegularExpressions;

namespace ZomberaOrchHub.Services;

/// <summary>
/// Markdown rendering and guardrail formatting for <see cref="PromptContextService"/>.
/// </summary>
public sealed partial class PromptContextService
{
    private static string RenderLowConfidenceMarkdown(string task, DevCyclesPayloadDto snap, string reason)
    {
        var sb = new StringBuilder(512);
        sb.AppendLine("# Task");
        sb.AppendLine(string.IsNullOrWhiteSpace(task) ? "(Describe what you want the AI to do...)" : task);
        sb.AppendLine();
        sb.AppendLine("# Low Confidence — Pick a Game System");
        sb.AppendLine($"- {reason}");
        sb.AppendLine("- Choose a Game System in the top-right dropdown (or mention the subsystem/file) to unlock Copy / Send with verified files & guardrails:");
        foreach (var s in snap.Systems)
            sb.AppendLine($"  - **{s.Label}** (`{s.Id}`) — {s.Description}");
        return sb.ToString().TrimEnd();
    }

    private static string RenderMarkdown(
        string task, GameSystemDefDto sys, DevCycleDto? cyc,
        PromptFileLinkDto[] files, string[] deps, string[] revDeps,
        PromptConflictDto[] conflicts, string[] guardrails, string loopSummary,
        PromptSecondarySystemDto[] secondary,
        PromptStagedImageDto[]? stagedImages = null)
    {
        var sb = new StringBuilder(1100);
        sb.AppendLine("# Task");
        sb.AppendLine(string.IsNullOrWhiteSpace(task) ? "(Describe what you want the AI to do...)" : task);
        sb.AppendLine();

        sb.AppendLine("# System Context");
        sb.AppendLine($"- **System / Cycle:** {sys.Label} → {loopSummary}");
        if (cyc is not null && cyc.SubSystems is { Length: > 0 })
            sb.AppendLine($"- **Interacting Subsystems:** {string.Join(" → ", cyc.SubSystems)}");
        if (cyc is not null && !string.IsNullOrWhiteSpace(cyc.Gate))
            sb.AppendLine($"- **Gate:** {cyc.Gate}");
        if (cyc is not null && !string.IsNullOrWhiteSpace(cyc.EntryCommand))
            sb.AppendLine($"- **Entry:** `{cyc.EntryCommand}`");
        if (deps.Length > 0) sb.AppendLine($"- **Depends on:** {string.Join(", ", deps)}");
        if (revDeps.Length > 0) sb.AppendLine($"- **Downstream impact:** {string.Join(", ", revDeps)}");
        sb.AppendLine();

        if (stagedImages is not null && stagedImages.Length > 0)
        {
            sb.AppendLine("# Attached Visual Evidence");
            foreach (var img in stagedImages)
            {
                if (img is null || string.IsNullOrWhiteSpace(img.Path)) continue;
                var lbl = string.IsNullOrWhiteSpace(img.Label) ? Path.GetFileName(img.Path) : img.Label.Trim();
                sb.AppendLine($"- `{img.Path.Trim()}` ({lbl})");
                if (img.Notes is not null)
                    foreach (var n in img.Notes)
                        if (!string.IsNullOrWhiteSpace(n)) sb.AppendLine($"  - {n.Trim()}");
            }
            sb.AppendLine();
        }

        if (files.Length > 0)
        {
            sb.AppendLine("# Relevant Files");
            foreach (var f in files) sb.AppendLine($"- `{f.Path}`");
            sb.AppendLine();
        }

        if (secondary.Length > 0)
        {
            sb.AppendLine("# Interacting Secondary System");
            foreach (var sec in secondary)
            {
                sb.AppendLine($"- **Cross-system touchpoint:** {sec.SystemLabel} → {sec.CycleName}");
                foreach (var sf in sec.Files) sb.AppendLine($"  - File: `{sf}`");
                foreach (var sg in sec.Guardrails) sb.AppendLine($"  - {FormatGuardrail(sg)}");
            }
            sb.AppendLine();
        }

        if (conflicts.Length > 0 || guardrails.Length > 0)
        {
            sb.AppendLine("# Conflicts & Guardrails");
            foreach (var c in conflicts)
                sb.AppendLine($"- **[{c.Severity.ToUpperInvariant()} · {c.Kind}] {c.System}:** {c.Detail}");
            foreach (var g in guardrails.Take(4))
                sb.AppendLine($"- {FormatGuardrail(g)}");
        }

        return sb.ToString().TrimEnd();
    }

    private static string FormatGuardrail(string raw)
    {
        var g = (raw ?? "").Trim();
        if (string.IsNullOrEmpty(g)) return "";
        if (Regex.IsMatch(g, @"^(never|do\s+not|don't|no\s+|only\s+|always\s+|keep\s+|zero\s+|report\s+|minimal\s+|verify\s+|check\s+|guids?\s+|prefer\s+|treat\s+|preserve\s+|prove\s+)", RegexOptions.IgnoreCase))
            return g;
        return $"Never {g}";
    }

    private static HashSet<string> SplitFileTokens(string nameNoExt)
    {
        var split = Regex.Replace(nameNoExt, @"([a-z0-9])([A-Z])", "$1 $2");
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in Regex.Matches(split.ToLowerInvariant(), @"[a-z0-9]{3,}"))
            set.Add(m.Value);
        return set;
    }

    private static string StripNegatedClauses(string task)
    {
        if (string.IsNullOrWhiteSpace(task)) return "";
        var cleaned = Regex.Replace(
            task,
            @"\b(?:do\s+not|don't|never|avoid|without)\s+(?:use\s+|using\s+|run\s+|running\s+)?(?:a\s+|an\s+|the\s+)?[a-z0-9_-]+(?:\s+[a-z0-9_-]+){0,2}",
            " ",
            RegexOptions.IgnoreCase);
        cleaned = Regex.Replace(
            cleaned,
            @"\b(?:not|isn't|is\s+not|rather\s+than|instead\s+of)\s+(?:a\s+|an\s+|the\s+)?[a-z0-9_-]+(?:\s+(?:bug|issue|problem|task))?",
            " ",
            RegexOptions.IgnoreCase);
        return cleaned;
    }
}
