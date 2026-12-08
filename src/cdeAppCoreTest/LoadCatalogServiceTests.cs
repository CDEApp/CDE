using System;
using System.IO;
using System.Linq;
using cdeAppCore;
using cdeLib.Entities;
using cdeLib.Entities.Columnar;
using NUnit.Framework;
using Serilog.Core;

namespace cdeAppCoreTest;

/// <summary>
/// Catalog discovery in <see cref="LoadCatalogService"/>: it searches the current directory and the requested
/// folder (one level down each), so the two can overlap. Changes the process current directory for the
/// duration of each test (this project does not run tests in parallel).
/// </summary>
[TestFixture]
public class LoadCatalogServiceTests
{
    private string _dir;
    private string _otherDir;
    private string _cwdBefore;

    [SetUp]
    public void SetUp()
    {
        _dir = Directory.CreateTempSubdirectory("cde-load-catalog-test").FullName;
        _otherDir = Directory.CreateTempSubdirectory("cde-load-catalog-other").FullName;
        _cwdBefore = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(_dir);
    }

    [TearDown]
    public void TearDown()
    {
        Directory.SetCurrentDirectory(_cwdBefore);
        Directory.Delete(_dir, recursive: true);
        Directory.Delete(_otherDir, recursive: true);
    }

    private void WriteColumnarCatalog(string name = "one.cdex")
    {
        var data = Path.Combine(_dir, "data");
        Directory.CreateDirectory(data);
        File.WriteAllText(Path.Combine(data, "a.txt"), "a");
        var re = new RootEntry();
        re.PopulateRoot(data);
        re.SortAllChildrenByPath();
        re.SetSummaryFields();
        ColumnarFormat.Write(re, Path.Combine(_dir, name));
    }

    // Not a catalog at all: discovery that opened it would fail, so listing it proves it is only named.
    private string WriteLegacyFile(string name = "one.cde", string folder = null)
    {
        var path = Path.Combine(folder ?? _dir, name);
        File.WriteAllBytes(path, [0xC1, 0xFF, 0x00]);
        return path;
    }

    // "." and the requested folder are the same directory, the default when the app runs in its catalog folder.
    [TestCase(".")]
    [TestCase("./")]
    [TestCase(null, TestName = "requested folder given as the absolute current directory")]
    public void Legacy_file_is_listed_once_when_the_folders_overlap(string configPath)
    {
        var legacy = WriteLegacyFile();

        var files = new LoadCatalogService(Logger.None).GetLegacyFiles(configPath ?? _dir);

        Assert.That(files.Select(Path.GetFullPath), Is.EqualTo(new[] { legacy }).IgnoreCase);
    }

    [TestCase(".")]
    [TestCase(null, TestName = "requested folder given as the absolute current directory")]
    public void Columnar_catalog_is_listed_once_when_the_folders_overlap(string configPath)
    {
        WriteColumnarCatalog();

        var files = new LoadCatalogService(Logger.None).GetColumnarFiles(configPath ?? _dir);

        Assert.That(files, Has.Count.EqualTo(1));
    }

    [Test]
    public void A_cdex_is_never_listed_as_legacy_and_a_cde_never_as_columnar()
    {
        WriteColumnarCatalog();
        var legacy = WriteLegacyFile();
        var service = new LoadCatalogService(Logger.None);

        Assert.That(service.GetLegacyFiles(_dir).Select(Path.GetFullPath), Is.EqualTo(new[] { legacy }).IgnoreCase);
        Assert.That(service.GetColumnarFiles(_dir).Select(Path.GetExtension), Is.All.EqualTo(".cdex"));
    }

    [Test]
    public void Files_one_folder_down_are_found()
    {
        var sub = Directory.CreateDirectory(Path.Combine(_otherDir, "sub")).FullName;
        var legacy = WriteLegacyFile("deep.cde", sub);

        var files = new LoadCatalogService(Logger.None, includeCurrentDirectory: false).GetLegacyFiles(_otherDir);

        Assert.That(files, Is.EqualTo(new[] { legacy }));
    }

    [Test]
    public void Without_the_current_directory_only_the_requested_folder_is_searched()
    {
        WriteLegacyFile();
        WriteColumnarCatalog();
        var service = new LoadCatalogService(Logger.None, includeCurrentDirectory: false);

        Assert.That(service.GetLegacyFiles(_otherDir), Is.Empty);
        Assert.That(service.GetColumnarFiles(_otherDir), Is.Empty);
    }

    [Test]
    public void By_default_the_current_directory_is_searched_too()
    {
        WriteLegacyFile();
        WriteColumnarCatalog();
        var service = new LoadCatalogService(Logger.None);

        Assert.That(service.GetLegacyFiles(_otherDir), Has.Count.EqualTo(1));
        Assert.That(service.GetColumnarFiles(_otherDir), Has.Count.EqualTo(1));
    }
}
