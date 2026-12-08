using System;
using System.Buffers.Binary;
using System.IO;
using cdeLib.Entities;
using cdeLib.Entities.Columnar;
using NUnit.Framework;

namespace cdeLibTest.Columnar;

[TestFixture]
public class DamagedCatalogTests
{
    private string _dir;
    private string _cdex;

    [SetUp]
    public void SetUp()
    {
        _dir = Directory.CreateTempSubdirectory("cde-damaged").FullName;
        var data = Path.Combine(_dir, "data");
        Directory.CreateDirectory(data);
        File.WriteAllText(Path.Combine(data, "a.txt"), "a");
        File.WriteAllText(Path.Combine(data, "b.txt"), "b");
        var root = new RootEntry();
        root.PopulateRoot(data);
        root.SortAllChildrenByPath();
        root.SetSummaryFields();
        _cdex = Path.Combine(_dir, "data.cdex");
        ColumnarFormat.Write(root, _cdex);
    }

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private void Truncate(long length)
    {
        using var fs = new FileStream(_cdex, FileMode.Open, FileAccess.Write);
        fs.SetLength(length);
    }

    private void PatchColumn(ColumnarFormat.Col col, long? offset = null, long? length = null)
    {
        var bytes = File.ReadAllBytes(_cdex);
        var at = ColumnarFormat.PreambleFixed + (int)col * 16;
        if (offset is { } o) BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(at, 8), o);
        if (length is { } l) BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(at + 8, 8), l);
        File.WriteAllBytes(_cdex, bytes);
    }

    [Test]
    public void The_undamaged_catalog_opens()
    {
        using var reader = new ColumnarCatalogReader(_cdex);
        Assert.That(reader.Count, Is.EqualTo(3));
    }

    [TestCase(0)]
    [TestCase(20)]
    [TestCase(ColumnarFormat.HeaderSize + 8)]
    public void A_truncated_catalog_is_refused_as_invalid_data(int length)
    {
        Truncate(length);

        Assert.Throws<InvalidDataException>(() => new ColumnarCatalogReader(_cdex).Dispose());
    }

    [Test]
    public void A_column_that_ends_past_the_file_is_refused_as_invalid_data()
    {
        PatchColumn(ColumnarFormat.Col.Size, length: 1L << 40);

        Assert.Throws<InvalidDataException>(() => new ColumnarCatalogReader(_cdex).Dispose());
    }

    [Test]
    public void A_column_that_starts_inside_the_header_is_refused_as_invalid_data()
    {
        PatchColumn(ColumnarFormat.Col.Meta, offset: 0);

        Assert.Throws<InvalidDataException>(() => new ColumnarCatalogReader(_cdex).Dispose());
    }

    [Test]
    public void A_column_too_short_for_the_entry_count_is_refused_as_invalid_data()
    {
        PatchColumn(ColumnarFormat.Col.NameOffsets, length: 8);

        Assert.Throws<InvalidDataException>(() => new ColumnarCatalogReader(_cdex).Dispose());
    }

    [Test]
    public void A_metadata_column_too_short_for_its_contents_is_refused_as_invalid_data()
    {
        PatchColumn(ColumnarFormat.Col.Meta, length: 3);

        Assert.Throws<InvalidDataException>(() => new ColumnarCatalogReader(_cdex).Dispose());
    }

    [Test]
    public void A_damaged_catalog_releases_the_file()
    {
        Truncate(ColumnarFormat.HeaderSize + 8);

        Assert.Throws<InvalidDataException>(() => new ColumnarCatalogReader(_cdex).Dispose());

        Assert.DoesNotThrow(() => File.Delete(_cdex));
    }
}
