// Injectable randomness so every social check stays deterministic and testable.
namespace Zombera.Social
{
    public interface ISocialRandom
    {
        /// <summary>Uniform value in [0, 1).</summary>
        float NextFloat01();
    }
}
