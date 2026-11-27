using System.Reflection;
using System.Text;

namespace ZomberaOrchHub.Web;

public static class EmbeddedAssetProvider
{
    private static readonly Assembly Asm = typeof(EmbeddedAssetProvider).Assembly;

    public static string ReadText(string assetFileName)
    {
        var name = $"ZomberaOrchHub.Web.Assets.{assetFileName}";
        using var stream = Asm.GetManifestResourceStream(name)
            ?? throw new FileNotFoundException($"Embedded web asset not found: {name}");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
