using System.IO;
using System.Linq;
using System.Threading.Tasks;
using cdeAppCore;
using cdeAppCore.Session;
using cdeLib.Entities;
using cdeLib.Entities.Columnar;
using NUnit.Framework;
using Serilog.Core;

namespace cdeAppCoreTest;

/// <summary>
/// Legacy <c>.cde</c> files are found by name only: the session loads no catalog from them and never opens them.
/// Only <c>cde-migrate</c> reads that format. A garbage file proves the point: opening it would fail.
/// </summary>
[TestFixture]
public class CatalogSessionLegacyTests
{
    private string _dir;
    private CatalogSession _session;

    [SetUp]
    public void SetUp()
    {
        _dir = Directory.CreateTempSubdirectory("cde-session-legacy-test").FullName;
        _session = new CatalogSession(new LoadCatalogService(Logger.None, includeCurrentDirectory: false), Logger.None);
    }

    [TearDown]
    public void TearDown()
    {
        _session.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private string WriteGarbage(string name, string folder = null)
    {
        var path = Path.Combine(folder ?? _dir, name);
        File.WriteAllBytes(path, [0xC1, 0xFF, 0x00, 0x13]);
        return path;
    }

    private string WriteCdex(string name)
    {
        var data = Path.Combine(_dir, "data");
        Directory.CreateDirectory(data);
        File.WriteAllText(Path.Combine(data, "a.txt"), "a");
        var tree = new RootEntry();
        tree.PopulateRoot(data);
        tree.SortAllChildrenByPath();
        tree.SetSummaryFields();
        var path = Path.Combine(_dir, name);
        ColumnarFormat.Write(tree, path);
        return path;
    }

    [Test]
    public async Task A_folder_with_only_cde_files_loads_no_catalog_and_reports_their_paths()
    {
        var one = WriteGarbage("one.cde");
        var two = WriteGarbage("two.cde");

        await _session.LoadAsync(_dir);

        Assert.That(_session.CatalogCount, Is.EqualTo(0));
        Assert.That(_session.GetCatalogs(), Is.Empty);
        Assert.That(_session.LegacyCatalogs, Is.EquivalentTo(new[] { one, two }).IgnoreCase);
    }

    [Test]
    public async Task The_cde_files_are_left_untouched()
    {
        var one = WriteGarbage("one.cde");
        var before = File.GetLastWriteTimeUtc(one);

        await _session.LoadAsync(_dir);

        Assert.That(File.ReadAllBytes(one), Is.EqualTo(new byte[] { 0xC1, 0xFF, 0x00, 0x13 }));
        Assert.That(File.GetLastWriteTimeUtc(one), Is.EqualTo(before));
        Assert.That(Directory.GetFiles(_dir).Select(Path.GetFileName), Is.EqualTo(new[] { "one.cde" }));
    }

    [Test]
    public async Task A_cdex_is_loaded_and_a_cde_without_one_beside_it_is_still_reported()
    {
        WriteCdex("one.cdex");
        var old = WriteGarbage("older.cde");

        await _session.LoadAsync(_dir);

        Assert.That(_session.CatalogCount, Is.EqualTo(1));
        Assert.That(_session.LegacyCatalogs, Is.EqualTo(new[] { old }).IgnoreCase);
    }

    [Test]
    public async Task A_cde_with_a_cdex_of_the_same_name_beside_it_is_not_reported()
    {
        WriteCdex("one.cdex");
        WriteGarbage("one.cde");

        await _session.LoadAsync(_dir);

        Assert.That(_session.CatalogCount, Is.EqualTo(1));
        Assert.That(_session.LegacyCatalogs, Is.Empty);
    }

    [Test]
    public async Task A_cde_in_a_folder_one_level_down_is_reported()
    {
        var sub = Directory.CreateDirectory(Path.Combine(_dir, "sub")).FullName;
        var deep = WriteGarbage("deep.cde", sub);

        await _session.LoadAsync(_dir);

        Assert.That(_session.LegacyCatalogs, Is.EqualTo(new[] { deep }).IgnoreCase);
    }

    [Test]
    public async Task A_reload_after_the_files_are_converted_clears_the_report()
    {
        var one = WriteGarbage("one.cde");
        await _session.LoadAsync(_dir);
        Assert.That(_session.LegacyCatalogs, Has.Count.EqualTo(1));

        File.Delete(one);
        await _session.LoadAsync(_dir);

        Assert.That(_session.LegacyCatalogs, Is.Empty);
    }
}
