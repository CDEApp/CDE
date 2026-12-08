using cdeLib.Entities;
using cdeMemProbe;

namespace cdeBenchmarks;

/// <summary>
/// Thin helper that turns the shared <see cref="SyntheticCatalog"/> generator into the in-memory tree
/// the benchmarks search. Centralised so every benchmark measures the identical fixture.
/// </summary>
internal static class CatalogFixture
{
    /// <summary>Build the synthetic tree in memory (no disk I/O).</summary>
    public static RootEntry BuildInMemory(int entryCount, bool withHashes)
        => SyntheticCatalog.Generate(entryCount, withHashes);
}
