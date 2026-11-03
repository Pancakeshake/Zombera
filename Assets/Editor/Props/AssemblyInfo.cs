using System.Runtime.CompilerServices;

// The bathroom packer and its measured module catalog are `internal` because they are implementation
// detail of the generator, not API. Their geometry is pure and worth testing directly, and a test
// assembly is the only thing outside this one that needs to see them.
[assembly: InternalsVisibleTo("Zombera.Tests.BathroomLayout")]
// The seam-cell derivation is internal for the same reason: it is pure geometry with exact
// rounding rules (banker's rounding at cell centres) that the EditMode tests pin directly.
[assembly: InternalsVisibleTo("Zombera.Tests.HouseGenerator")]
