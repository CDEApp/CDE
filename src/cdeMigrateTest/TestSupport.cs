using NUnit.Framework;

namespace CdeMigrateTest;

/// <summary>A temp folder per test, plus the reference fixtures in <c>testdata/legacy</c> (issue #234).</summary>
public abstract class MigrateTestBase
{
    protected static readonly string FixtureDir = Path.Combine(AppContext.BaseDirectory, "testdata", "legacy");

    protected static readonly string[] FixtureNames =
        ["drive-nested", "unc", "empty-folders", "empty-root", "unicode", "hashed", "version2"];

    protected string Dir = null!;

    [SetUp]
    public void CreateTempDir() => Dir = Directory.CreateTempSubdirectory("cde-migrate-test").FullName;

    [TearDown]
    public void DeleteTempDir() => Directory.Delete(Dir, recursive: true);

    protected string InDir(string name) => Path.Combine(Dir, name);

    /// <summary>Copies <c>testdata/legacy/{fixture}.cde</c> into the temp folder (or a sub folder of it) as <paramref name="asName"/>.cde.</summary>
    protected string CopyFixture(string fixture, string? asName = null, string? subFolder = null)
    {
        var folder = subFolder == null ? Dir : Path.Combine(Dir, subFolder);
        Directory.CreateDirectory(folder);
        var target = Path.Combine(folder, (asName ?? fixture) + ".cde");
        File.Copy(Path.Combine(FixtureDir, fixture + ".cde"), target);
        return target;
    }

    protected static void InCurrentDirectory(string folder, Action action)
    {
        var saved = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(folder);
        try
        {
            action();
        }
        finally
        {
            Directory.SetCurrentDirectory(saved);
        }
    }

    /// <summary>Every file under the temp folder with its bytes, to prove a run changed nothing.</summary>
    protected Dictionary<string, string> Snapshot() =>
        Directory.EnumerateFiles(Dir, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(Dir, f), f => Convert.ToHexString(File.ReadAllBytes(f)));
}
