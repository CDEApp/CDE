using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using cdeLib.Catalog;
using cdeLib.Entities;
using NUnit.Framework;
using Serilog.Core;

namespace cdeLibTest.Catalog;

/// <summary>
/// Synthetic legacy catalogs for the migration reference fixtures in <c>src/testdata/legacy</c> (issue #234).
/// Every tree, name and timestamp is fixed, so rerunning <see cref="WriteAsync"/> gives the same bytes.
/// </summary>
internal static class LegacyFixtureBuilder
{
    private static readonly DateTime Epoch = new(2021, 3, 4, 5, 6, 7, DateTimeKind.Utc);

    public static IReadOnlyList<(string Name, Func<RootEntry> Build)> Cases { get; } =
    [
        ("drive-nested", DriveNested),
        ("unc", Unc),
        ("empty-folders", EmptyFolders),
        ("empty-root", EmptyRoot),
        ("unicode", Unicode),
        ("hashed", Hashed),
        ("version2", Version2),
    ];

    private static long Ticks(int n) => Epoch.AddMinutes(n).Ticks;

    private static RootEntry Root(string path, string hint, string volume, string defaultFile, int version = 3) =>
        new()
        {
            Path = path,
            DriveLetterHint = hint,
            VolumeName = volume,
            DefaultFileName = defaultFile,
            AvailSpace = 123_456_789,
            TotalSpace = 987_654_321,
            ScanStartUtcTicks = Epoch.Ticks,
            ScanEndUtcTicks = Epoch.AddSeconds(42).Ticks,
            Version = version,
            IsDirectory = true,
            ModifiedTicks = Ticks(0),
            Children = new List<DirEntry>(),
        };

    private static DirEntry File_(string name, long size, int minute) =>
        new() { Path = name, Size = size, ModifiedTicks = Ticks(minute) };

    private static DirEntry Dir(string name, int minute, params DirEntry[] children)
    {
        var dir = new DirEntry { Path = name, IsDirectory = true, ModifiedTicks = Ticks(minute), Children = new List<DirEntry>() };
        foreach (var child in children) dir.AddChild(child);
        return dir;
    }

    private static RootEntry Finish(RootEntry root, params DirEntry[] children)
    {
        foreach (var child in children) root.Children.Add(child);
        root.SetInMemoryFields();
        return root;
    }

    private static RootEntry DriveNested()
    {
        var root = Root(@"C:\users", "C", "V3Win7", "C-V3Win7-C__users.cde");
        root.Description = "Reference drive-letter catalog";
        return Finish(root,
            Dir("alice", 1,
                Dir("docs", 2,
                    Dir("2020", 3, File_("report.docx", 10_240, 4), File_("notes", 12, 5)),
                    File_("readme.txt", 300, 6)),
                File_("archive.tar.gz", 1_048_576, 7)),
            Dir("bob", 8, File_(".gitignore", 20, 9)),
            File_("top.log", 7, 10));
    }

    private static RootEntry Unc()
    {
        var root = Root(@"\\server\share\data", "UNC", "", "UNC-server_share_data.cde");
        return Finish(root,
            Dir("projects", 1, Dir("src", 2, File_("main.cs", 2_048, 3)), File_("plan.md", 99, 4)),
            File_("backup.bak", 5_000_000, 5));
    }

    private static RootEntry EmptyFolders()
    {
        var root = Root(@"D:\empties", "D", "Data", "D-Data-empties.cde");
        return Finish(root,
            Dir("empty-a", 1),
            Dir("holder", 2, Dir("empty-b", 3), Dir("empty-c", 4, Dir("empty-d", 5))),
            File_("only-file.txt", 1, 6));
    }

    private static RootEntry EmptyRoot() => Finish(Root(@"E:\", "E", "Empty", "E-Empty.cde"));

    private static RootEntry Unicode()
    {
        var root = Root(@"F:\ユニコード", "F", "Média", "F-Média-unicode.cde");
        root.Description = "説明 café 😀";
        return Finish(root,
            Dir("日本語", 1, File_("ファイル.txt", 321, 2), File_("漢字", 4, 3)),
            Dir("café-münchen", 4, File_("naïve résumé.pdf", 65_536, 5), Dir("空", 6)),
            Dir("emoji 😀", 7, File_("🎉party🎉.png", 4_096, 8), File_("e\u0301.txt", 3, 9)));
    }

    private static RootEntry Hashed()
    {
        var root = Root(@"G:\hashes", "G", "Hashed", "G-Hashed.cde");
        var full = File_("full.bin", 2_000_000, 1);
        full.SetHash(new Hash16(0x0123456789ABCDEFul, 0xFEDCBA9876543210ul));
        var partial = File_("partial.bin", 3_000_000, 2);
        partial.SetHash(new Hash16(0x1111111111111111ul, 0x2222222222222222ul));
        partial.IsPartialHash = true;
        var nested = File_("nested.bin", 40, 3);
        nested.SetHash(new Hash16(7, 8));
        return Finish(root, full, partial, Dir("sub", 4, nested), File_("unhashed.bin", 5, 5));
    }

    private static RootEntry Version2()
    {
        var root = Root(@"H:\old", "H", "Old", "H-Old.cde", version: 2);
        return Finish(root, Dir("d", 1, File_("a.txt", 1, 2)), File_("b.txt", 2, 3));
    }

    /// <summary>Writes each case as a <c>.cde</c> with the legacy writer, then migrates it with <see cref="CatalogMigrator"/>.</summary>
    public static async Task WriteAsync(string outputDir)
    {
        Directory.CreateDirectory(outputDir);
        var work = Directory.CreateTempSubdirectory("cde-legacy-fixtures").FullName;
        var saveCwd = Directory.GetCurrentDirectory();
        try
        {
            // Relative paths: the .cdex metadata keeps the source path (ActualFileName), so an absolute temp path would leak into the fixture.
            Directory.SetCurrentDirectory(work);
            using var repository = new CatalogRepository(Logger.None);
            var migrator = new CatalogMigrator(repository);
            foreach (var (name, build) in Cases)
            {
                var cde = name + ".cde";
                var root = build();
                root.ActualFileName = cde;
                await repository.Save(root);
                var result = migrator.Migrate(cde);
                if (result.Outcome != MigrationOutcome.Migrated)
                    throw new InvalidOperationException($"{name}: {result.Outcome} {result.Message}");
                File.Copy(CatalogMigrator.MigratedPathFor(cde), Path.Combine(outputDir, cde), overwrite: true);
                File.Copy(name + ".cdex", Path.Combine(outputDir, name + ".cdex"), overwrite: true);
            }
        }
        finally
        {
            Directory.SetCurrentDirectory(saveCwd);
            Directory.Delete(work, recursive: true);
        }
    }
}

[TestFixture]
public class LegacyFixtureGenerator
{
    /// <summary>Regenerates src/testdata/legacy. Run: dotnet test src/cdeLibTest --filter Name=Generate</summary>
    [Test, Explicit("Rewrites the reference fixtures in src/testdata/legacy")]
    public async Task Generate()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !(dir.Name == "src" && Directory.Exists(Path.Combine(dir.FullName, "testdata")))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "src/testdata not found above the test binaries");
        await LegacyFixtureBuilder.WriteAsync(Path.Combine(dir!.FullName, "testdata", "legacy"));
    }
}
