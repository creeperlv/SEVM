namespace Sevm;

/// <summary>Options of the garbage collector. 0 sets the default.</summary>
public enum GCOption : uint
{
    /// <summary>Bytes of new shadow stacks. The default is 256 KiB.</summary>
    StackSize = 1,
    /// <summary>The smallest heap in bytes before a collection. The default is 1 MiB.</summary>
    Minimum = 2,
    /// <summary>How much the heap grows until the next collection, in percent of what is in use. The default is 100.</summary>
    Growth = 3,
    /// <summary>1: collects at every allocation, to find errors.</summary>
    Stress = 4,
    /// <summary>
    /// The work of each step when allocations collect, in units of 10 to 100 ns. The default is no steps: an allocation then
    /// does a whole collection.
    /// </summary>
    Work = 5
}
