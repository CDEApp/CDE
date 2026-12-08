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
public class SymlinkedCatalogTests
{
    private string _dir;
    private string _data;
    private string _real;
    private string _link;
    private IConfiguration _config;

    [SetUp]
    public void SetUp()
    {
        _dir = Directory.CreateTempSubdirectory("cde-symlink").FullName;
        _data = Path.Combine(_dir, "data");
        Directory.CreateDirectory(_data);
        File.WriteAllBytes(Path.Combine(_data, "one.bin"), new byte[4096]);
        File.WriteAllBytes(Path.Combine(_data, "two.bin"), new byte[4096]);
        _config = Substitute.For<IConfiguration>();
        _config.ProgressUpdateInterval.Returns(100);
        _config.HashFirstPassSize.Returns(1024);
        _config.DegreesOfParallelism.Returns(1);
        _config.Config.Returns(new AppConfigurationSection { Display = new DisplaySection { ConsoleLogToSeq = true } });
        _real = Path.Combine(_dir, "store", "data.cdex");
        Directory.CreateDirectory(Path.GetDirectoryName(_real)!);
        ColumnarFormat.Write(Scan(), _real);
        _link = Path.Combine(_dir, "data.cdex");
        try
        {
            File.CreateSymbolicLink(_link, _real);
        }
        catch (System.Exception ex) when (ex is IOException or System.UnauthorizedAccessException)
        {
            Assert.Ignore($"symbolic links are not allowed here: {ex.Message}");
        }
    }

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private RootEntry Scan()
    {
        var root = new RootEntry(_config);
        root.PopulateRoot(_data);
        return root;
    }

    private static int Entry(ColumnarCatalogReader reader, string name) =>
        Enumerable.Range(1, reader.Count - 1).Single(n => reader.Name(n) == name);

    [Test]
    public async Task Hashing_a_catalog_opened_through_a_symlink_saves_its_hashes_in_the_linked_file()
    {
        var duplication = new Duplication(Substitute.For<ILogger>(), _config, Substitute.For<IApplicationDiagnostics>(),
            new OperationCancellation());

        await ColumnarCatalogHashing.HashAndSave(duplication, new List<string> { _link }, null);

        Assert.That(new FileInfo(_link).LinkTarget, Is.Not.Null, "the link is still a link");
        using var real = new ColumnarCatalogReader(_real);
        Assert.That(real.Flags(Entry(real, "one.bin")) & EFlags.HashDone, Is.EqualTo(EFlags.HashDone));
        Assert.That(Directory.GetFiles(_dir, "*.tmp", SearchOption.AllDirectories), Is.Empty);
    }

    [Test]
    public void Writing_a_catalog_through_a_symlink_replaces_the_linked_file()
    {
        File.WriteAllBytes(Path.Combine(_data, "three.bin"), new byte[10]);

        ColumnarFormat.Write(Scan(), _link);

        Assert.That(new FileInfo(_link).LinkTarget, Is.Not.Null, "the link is still a link");
        using var real = new ColumnarCatalogReader(_real);
        Assert.That(Entry(real, "three.bin"), Is.GreaterThan(0));
        Assert.That(Directory.GetFiles(_dir, "*.tmp", SearchOption.AllDirectories), Is.Empty);
    }
}
