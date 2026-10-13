using System.Runtime.CompilerServices;

// The bathroom packer and its measured module catalog are `internal` because they are implementation
// detail of the generator, not API. Their geometry is pure and worth testing directly, and a test
// assembly is the only thing outside this one that needs to see them.
[assembly: InternalsVisibleTo("Zombera.Tests.BathroomLayout")]
