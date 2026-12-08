using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using cdeLib;
using cdeLib.Catalog;
using cdeLib.Entities;
using cdeLib.Entities.Columnar;
using cdeLib.Infrastructure.Config;
using NSubstitute;
using NUnit.Framework;
using SlimMessageBus;

namespace cdeLibTest.Catalog;

[TestFixture]
[NonParallelizable]
public class CreateCacheCommandHandlerTests
{
    private string _dir;
    private string _data;
    private string _previousDirectory;

    [SetUp]
    public void SetUp()
    {
        _dir = Directory.CreateTempSubdirectory("cde-scan-handler").FullName;
        _data = Path.Combine(_dir, "data");
        Directory.CreateDirectory(Path.Combine(_data, "kept"));
        Directory.CreateDirectory(Path.Combine(_data, "node_modules"));
        File.WriteAllText(Path.Combine(_data, "kept", "a.txt"), "a");
        File.WriteAllText(Path.Combine(_data, "node_modules", "b.txt"), "b");
        _previousDirectory = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(_dir);
    }

    [TearDown]
    public void TearDown()
    {
        Directory.SetCurrentDirectory(_previousDirectory);
        Directory.Delete(_dir, true);
    }

    [Test]
    public async Task OnHandle_WritesACatalogThatRecordsButSkipsExcludedFolders()
    {
        var config = Substitute.For<IConfiguration>();
        config.ProgressUpdateInterval.Returns(5000);
        var handler = new CreateCacheCommandHandler(config, Substitute.For<IMessageBus>(), new OperationCancellation());

        await handler.OnHandle(new CreateCacheCommand(_data) { ExcludePaths = ["node_modules"] }, CancellationToken.None);

        var catalog = Directory.GetFiles(_dir, "*.cdex").Single();
        var children = CatalogTreeBuilder.FromColumnarFiles([catalog])[0].Children.ToDictionary(c => c.Path);
        Assert.That(children.Keys, Is.EquivalentTo(new[] { "kept", "node_modules" }));
        Assert.That(children["kept"].Children.Select(c => c.Path), Is.EquivalentTo(new[] { "a.txt" }));
        Assert.That(children["node_modules"].Children ?? [], Is.Empty);
    }

    private static IRequestHandler<CreateCacheCommand> Handler(bool cli)
    {
        var config = Substitute.For<IConfiguration>();
        config.ProgressUpdateInterval.Returns(5000);
        var bus = Substitute.For<IMessageBus>();
        return cli
            ? new cde.ScanProgress.CreateCacheCommandHandler(config, bus, new OperationCancellation())
            : new CreateCacheCommandHandler(config, bus, new OperationCancellation());
    }

    private string ScannedDescription()
    {
        using var reader = new ColumnarCatalogReader(Directory.GetFiles(_dir, "*.cdex").Single());
        return reader.Description;
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task A_scan_without_a_description_keeps_the_description_of_the_catalog_it_replaces(bool cli)
    {
        await Handler(cli).OnHandle(new CreateCacheCommand(_data) { Description = "holiday photos" }, CancellationToken.None);

        await Handler(cli).OnHandle(new CreateCacheCommand(_data), CancellationToken.None);

        Assert.That(ScannedDescription(), Is.EqualTo("holiday photos"));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task A_scan_with_a_description_replaces_the_old_one(bool cli)
    {
        await Handler(cli).OnHandle(new CreateCacheCommand(_data) { Description = "holiday photos" }, CancellationToken.None);

        await Handler(cli).OnHandle(new CreateCacheCommand(_data) { Description = "work" }, CancellationToken.None);

        Assert.That(ScannedDescription(), Is.EqualTo("work"));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task A_scan_replaces_an_old_catalog_that_can_no_longer_be_read(bool cli)
    {
        await Handler(cli).OnHandle(new CreateCacheCommand(_data), CancellationToken.None);
        var catalog = Directory.GetFiles(_dir, "*.cdex").Single();
        File.WriteAllText(catalog, "not a catalog, but longer than a catalog header so it gets past the length check........................................................................................................");

        await Handler(cli).OnHandle(new CreateCacheCommand(_data), CancellationToken.None);

        using var reader = new ColumnarCatalogReader(catalog);
        Assert.That(reader.Count, Is.GreaterThan(1));
    }
}
