using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using cdeLib.Entities;
using cdeLib.Entities.Columnar;
using cdeLib.Entities.Soa;
using cdeLib.Upgrade;
using NSubstitute;
using NUnit.Framework;
using Serilog;

namespace cdeLibTest.Columnar;

[TestFixture]
public class UpdateDescriptionTests
{
    private string _dir;

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), $"cdeupdate-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_dir);
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_dir, recursive: true);

    private string WriteCatalog(string description)
    {
        var root = new RootEntry { Path = @"C:\data", VolumeName = "vol", Description = description };
        var sub = new DirEntry(true) { Path = "sub" };
        root.AddChild(sub);
        var a = new DirEntry(false) { Path = "a.bin", Size = 100, Modified = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc) };
        a.SetHash(new Hash16(11UL, 22UL));
        root.AddChild(a);
        sub.AddChild(new DirEntry(false) { Path = "c.txt", Size = 300, Modified = new DateTime(2021, 1, 2, 3, 4, 5, DateTimeKind.Utc) });
        root.SetInMemoryFields();
        var path = Path.Combine(_dir, "cat.cdex");
        ColumnarFormat.Write(EntryStore.Build(root), path);
        return path;
    }

    private static Task Update(string file, string description) =>
        new UpdateCommandHandler(Substitute.For<ILogger>())
            .OnHandle(new UpdateCommand { FileName = file, Description = description }, default);

    private static (string Description, List<string> Columns) Snapshot(string file)
    {
        using var r = new ColumnarCatalogReader(file);
        var rest = new List<string> { $"{r.Count}|{r.Hashes}|{r.RootPath}|{r.VolumeName}" };
        foreach (var c in Enum.GetValues<ColumnarFormat.Col>().Where(c => c != ColumnarFormat.Col.Meta))
            rest.Add($"{c}|{Convert.ToHexString(r.ColumnBytes(c))}");
        return (r.Description, rest);
    }

    [Test]
    public async Task Sets_the_description_and_leaves_every_other_column_as_it_was()
    {
        var file = WriteCatalog("old");
        var before = Snapshot(file);

        await Update(file, "new text");

        var after = Snapshot(file);
        Assert.That(after.Description, Is.EqualTo("new text"));
        Assert.That(after.Columns, Is.EqualTo(before.Columns));
    }

    [Test]
    public void Refuses_a_file_that_is_not_a_cdex()
    {
        var legacy = Path.Combine(_dir, "old.cde");
        File.WriteAllBytes(legacy, [0]);

        Assert.ThrowsAsync<ArgumentException>(() => Update(legacy, "new text"));
        Assert.That(File.ReadAllBytes(legacy), Is.EqualTo(new byte[] { 0 }));
    }

    [Test]
    public async Task Leaves_no_staging_file()
    {
        var file = WriteCatalog("old");

        await Update(file, "new text");

        Assert.That(Directory.GetFiles(_dir), Is.EqualTo(new[] { file }));
    }

    [Test]
    public async Task An_unchanged_description_does_not_rewrite_the_file()
    {
        var file = WriteCatalog("same");
        var stamp = new DateTime(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(file, stamp);

        await Update(file, "same");

        Assert.That(File.GetLastWriteTimeUtc(file), Is.EqualTo(stamp));
    }

    [Test]
    public void A_catalog_that_cannot_be_replaced_fails_and_leaves_no_staging_file()
    {
        var file = WriteCatalog("old");
        var before = File.ReadAllBytes(file);
        File.SetAttributes(file, FileAttributes.ReadOnly);
        try
        {
            Assert.ThrowsAsync<UnauthorizedAccessException>(() => Update(file, "new text"));
        }
        finally
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Assert.That(File.ReadAllBytes(file), Is.EqualTo(before));
        Assert.That(Directory.GetFiles(_dir), Is.EqualTo(new[] { file }));
    }
}
