using System.Text;
using System.Text.Json.Serialization;

namespace ZomberaOrchHub.Services;

public sealed record CreatePrototypeRequest(
    string? Title,
    string? Description,
    string? Kind,
    string? Area,
    string? Effort,
    string? ImageData,
    string? ImageName,
    string? ImageMime,
    string? MediaId);

public sealed class PrototypeJobRecord
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("kind")] public string Kind { get; set; } = "html-ui";
    [JsonPropertyName("area")] public string Area { get; set; } = "all";
    [JsonPropertyName("effort")] public string Effort { get; set; } = "high";
    [JsonPropertyName("model")] public string Model { get; set; } = "gpt-6.2-astra";
    [JsonPropertyName("author")] public string Author { get; set; } = "";
    [JsonPropertyName("status")] public string Status { get; set; } = "queued";
    [JsonPropertyName("createdUtc")] public string CreatedUtc { get; set; } = "";
    [JsonPropertyName("completedUtc")] public string CompletedUtc { get; set; } = "";
    [JsonPropertyName("elapsedSec")] public int ElapsedSec { get; set; }
    [JsonPropertyName("hasImage")] public bool HasImage { get; set; }
    [JsonPropertyName("inputExt")] public string InputExt { get; set; } = ".png";
    [JsonPropertyName("hasPreviewHtml")] public bool HasPreviewHtml { get; set; }
    [JsonPropertyName("previewRelPath")] public string PreviewRelPath { get; set; } = "";
    [JsonPropertyName("outDir")] public string OutDir { get; set; } = "";
    [JsonPropertyName("codexResult")] public string CodexResult { get; set; } = "";
    [JsonPropertyName("error")] public string Error { get; set; } = "";
    [JsonPropertyName("outputFiles")] public List<string> OutputFiles { get; set; } = [];
}

internal static class PrototypeGeneratorHelpers
{
    private const int MaxImageBytes = 12 * 1024 * 1024;

    public static (bool Ok, byte[]? Bytes, string Ext, string Error) DecodeAndValidateImage(string raw)
    {
        var s = raw.Trim();
        var comma = s.IndexOf(',');
        if (s.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && comma > 0) s = s[(comma + 1)..];
        byte[] bytes;
        try { bytes = Convert.FromBase64String(s); }
        catch { return (false, null, "", "Invalid base64 screenshot payload."); }
        if (bytes.Length < 12 || bytes.Length > MaxImageBytes)
            return (false, null, "", "Screenshot must be between 12 bytes and 12 MB.");
        if (bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47) return (true, bytes, ".png", "");
        if (bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF) return (true, bytes, ".jpg", "");
        if (bytes.Length >= 12 && bytes[0] == 0x52 && bytes[1] == 0x49 && bytes[8] == 0x57 && bytes[9] == 0x45) return (true, bytes, ".webp", "");
        return (false, null, "", "Unsupported image format (use PNG, JPG, or WEBP).");
    }

    public static (string FileName, string Arguments) BuildCodexLaunch(
        string exe, string outDir, string model, string effort, string? imagePath, string resultPath)
    {
        var sb = new StringBuilder();
        sb.Append($"exec --skip-git-repo-check -C \"{outDir}\" --sandbox workspace-write -c approval_policy=never ");
        sb.Append($"-m {model} -c model_reasoning_effort={effort} -o \"{resultPath}\" ");
        if (!string.IsNullOrWhiteSpace(imagePath) && File.Exists(imagePath))
            sb.Append($"-i \"{imagePath}\" ");
        sb.Append('-');

        var ext = Path.GetExtension(exe);
        if (ext.Equals(".cmd", StringComparison.OrdinalIgnoreCase) || ext.Equals(".bat", StringComparison.OrdinalIgnoreCase))
            return ("cmd.exe", $"/d /c \"\"{exe}\" {sb}\"");
        if (ext.Equals(".ps1", StringComparison.OrdinalIgnoreCase))
            return ("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -File \"{exe}\" {sb}");
        return (exe, sb.ToString());
    }

    public static string BuildPrototypeBrief(PrototypeJobRecord rec)
    {
        var targetNote = rec.Kind switch
        {
            "three-3d" => "Build a self-contained interactive 3D prototype in index.html (pure HTML/CSS/Canvas or WebGL/JS, zero external CDN dependencies so it runs offline inside our LAN Hub).",
            "unity-csharp" => "Create clean Unity C# / UXML / USS prototype files in this workspace folder AND also write a visual interactive index.html preview showing the layout/flow.",
            _ => "Build a polished, self-contained interactive HTML/CSS/JS prototype in index.html right inside the current working directory (zero external CDN URLs so it opens instantly offline)."
        };

        return $"""
        # Codex Prototype Request — {rec.Title}

        Requested by: {rec.Author} | Area: {rec.Area} | Kind: {rec.Kind}
        {(rec.HasImage ? "An input screenshot has been attached via `-i`. Inspect it carefully and match its structure, layout, visual hierarchy, and requested changes." : "")}

        ## User Description
        {rec.Description}

        ## Output Rules
        - Write all output files into the current working directory (`{rec.OutDir}`).
        - {targetNote}
        - Keep the prototype crisp, interactive, dark-studio themed (unless the screenshot/description specifies otherwise), and ready to demo immediately.
        - In your final response, summarize: (1) what you built, (2) interactive controls to try, and (3) the exact filenames created.
        """;
    }
}
