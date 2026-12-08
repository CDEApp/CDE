using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using cdeLib;
using cdeLib.Duplicates;
using cdeLib.Entities;
using cdeLib.Entities.Columnar;
using cdeLib.Hashing;
using cdeLib.Infrastructure;
using cdeLib.Infrastructure.Config;
using NSubstitute;
using NUnit.Framework;
using EFlags = cdeLib.Entities.Flags;
using ILogger = cdeLib.Infrastructure.ILogger;

namespace cdeLibTest.Columnar;

[TestFixture]
public class ReplaceWhileMappedTests
{
    private string _dir;

    [SetUp]
    public void SetUp() => _dir = Directory.CreateTempSubdirectory("cde-replace-mapped").FullName;

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static IConfiguration Config()
    {
        var config = Substitute.For<IConfiguration>();
        config.ProgressUpdateInterval.Returns(100);
        config.HashFirstPassSize.Returns(1024);
        config.DegreesOfParallelism.Returns(1);
        config.Config.Returns(new AppConfigurationSection { Display = new DisplaySection { ConsoleLogToSeq = true } });
        return config;
    }

    private string Put(string name, int size = 10)
    {
        var path = Path.Combine(_dir, "data", name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[size]);
        return path;
    }

    private string Scan()
    {
        var root = new RootEntry(Config());
        root.PopulateRoot(Path.Combine(_dir, "data"));
        var cdex = Path.Combine(_dir, "data.cdex");
        ColumnarFormat.Write(root, cdex);
        return cdex;
    }

    private static string[] Names(ColumnarCatalogReader reader) =>
        Enumerable.Range(1, reader.Count - 1).Select(reader.Name).Order(StringComparer.Ordinal).ToArray();

    private static EFlags FlagsOf(ColumnarCatalogReader reader, string name) =>
        reader.Flags(Enumerable.Range(1, reader.Count - 1).Single(i => reader.Name(i) == name));

    [Test]
    public void A_scan_saves_over_a_catalog_another_reader_has_open()
    {
        Put("a.txt");
        var cdex = Scan();
        using var held = new ColumnarCatalogReader(cdex);
        Put("b.txt");

        Scan();

        Assert.That(Names(held), Is.EqualTo(new[] { "a.txt" }), "the open reader keeps the catalog it opened");
        using (var fresh = new ColumnarCatalogReader(cdex))
            Assert.That(Names(fresh), Is.EqualTo(new[] { "a.txt", "b.txt" }), "a new reader reads the saved catalog");
        Assert.That(File.Exists(cdex + ".tmp"), Is.False);
    }

    [Test]
    public async Task Hashing_saves_over_a_catalog_another_reader_has_open()
    {
        Put("one.bin", 4096);
        Put("two.bin", 4096);
        var cdex = Scan();
        using var held = new ColumnarCatalogReader(cdex);
        var duplication = new Duplication(Substitute.For<ILogger>(), Config(), Substitute.For<IApplicationDiagnostics>(),
            new OperationCancellation());

        await ColumnarCatalogHashing.HashAndSave(duplication, new List<string> { cdex }, null);

        Assert.That(FlagsOf(held, "one.bin") & EFlags.HashDone, Is.EqualTo(EFlags.None), "the open reader keeps the catalog it opened");
        using (var fresh = new ColumnarCatalogReader(cdex))
            Assert.That(FlagsOf(fresh, "one.bin") & EFlags.HashDone, Is.EqualTo(EFlags.HashDone), "a new reader reads the hashed catalog");
        Assert.That(File.Exists(cdex + ".tmp"), Is.False);
    }

    [Test]
    public async Task Hashing_does_not_save_over_a_catalog_another_program_replaced_during_the_run()
    {
        Put("one.bin", 4096);
        Put("two.bin", 4096);
        var cdex = Scan();
        var otherData = Path.Combine(_dir, "other");
        Directory.CreateDirectory(otherData);
        File.WriteAllBytes(Path.Combine(otherData, "x.bin"), new byte[4096]);
        File.WriteAllBytes(Path.Combine(otherData, "y.bin"), new byte[4096]);
        var otherRoot = new RootEntry(Config());
        otherRoot.PopulateRoot(otherData);
        var other = Path.Combine(_dir, "other.cdex");
        ColumnarFormat.Write(otherRoot, other);
        var duplication = new Duplication(Substitute.For<ILogger>(), Config(), Substitute.For<IApplicationDiagnostics>(),
            new OperationCancellation());

        var ex = await Assert.ThrowsAsync<HashFailedException>(() => ColumnarCatalogHashing.HashAndSave(duplication,
            new List<string> { cdex, other }, file =>
            {
                if (file != cdex) return;
                Put("three.bin");
                Scan();
            }));

        Assert.That(ex!.Message, Does.Contain("changed on disk while hashing"));
        using (var onDisk = new ColumnarCatalogReader(cdex))
        {
            Assert.That(Names(onDisk), Is.EqualTo(new[] { "one.bin", "three.bin", "two.bin" }), "the other program's save is kept");
            Assert.That(FlagsOf(onDisk, "one.bin") & EFlags.HashDone, Is.EqualTo(EFlags.None));
        }

        using (var saved = new ColumnarCatalogReader(other))
            Assert.That(FlagsOf(saved, "x.bin") & EFlags.HashDone, Is.EqualTo(EFlags.HashDone), "the other catalog still saves");
        Assert.That(Directory.GetFiles(_dir, "*.tmp"), Is.Empty);
    }

    [Test]
    [Platform("Win")]
    public void A_catalog_held_without_delete_sharing_fails_the_save_and_is_left_as_it_was()
    {
        Put("a.txt");
        var cdex = Scan();
        var before = File.ReadAllBytes(cdex);
        Put("b.txt");

        using (new FileStream(cdex, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var ex = Assert.Catch(() => Scan());
            Assert.That(ex, Is.InstanceOf<IOException>().Or.InstanceOf<UnauthorizedAccessException>());
        }

        Assert.That(File.ReadAllBytes(cdex), Is.EqualTo(before));
        Assert.That(File.Exists(cdex + ".tmp"), Is.False);
    }
}
