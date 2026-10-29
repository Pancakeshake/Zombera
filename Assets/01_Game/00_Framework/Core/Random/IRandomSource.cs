// Random-source seam for spread sampling, so shot sequences are reproducible in tests.
namespace Zombera.Core
{
    /// <summary>Uniform float source in [0,1).</summary>
    public interface IRandomSource
    {
        float NextFloat01();
    }
}
