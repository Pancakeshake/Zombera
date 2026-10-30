// Packs an owner kind and owner id into one long key so jobs can be re-bound after a save/load.
namespace Zombera.Jobs
{
    public static class OwnerKey
    {
        public const long IdMask = 0x00FF_FFFF_FFFF_FFFFL;

        public static long Pack(OwnerKind kind, long id) => ((long)kind << 56) | (id & IdMask);

        public static OwnerKind KindOf(long ownerKey) => (OwnerKind)(ownerKey >> 56);

        public static long IdOf(long ownerKey) => ownerKey & IdMask;
    }
}
