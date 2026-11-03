// Scope: which body a saved squad row describes. Unity-free so the offline jobs-lab links it directly.
namespace Zombera.Characters
{
    /// <summary>
    ///     The two body kinds a squad member can be restored from: a UMA squad-prefab body or a baked
    ///     <c>Survivor.prefab</c> body.
    /// </summary>
    public static class SquadBodyKind
    {
        /// <summary>UMA squad prefab body, and the value an old save reads because it has no bodyKind key.</summary>
        public const int Uma = 0;

        /// <summary>Baked survivor body: a <see cref="SurvivorController" /> and no <c>DynamicCharacterAvatar</c>.</summary>
        public const int Survivor = 1;

        /// <summary>Survivor only when the body has a survivor controller and no UMA avatar; else UMA.</summary>
        public static int Resolve(bool hasSurvivorController, bool hasCharacterAvatar)
        {
            return hasSurvivorController && !hasCharacterAvatar ? Survivor : Uma;
        }
    }
}
