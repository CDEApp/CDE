using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Text;
using cdeLib.Catalog;
using cdeLib.Entities;
using cdeLib.Entities.Columnar;
using cdeLib.Infrastructure.Serialization;
using MessagePack;
using NUnit.Framework;
using Serilog.Core;

namespace cdeLibTest.Catalog;

/// <summary>
/// Pins what <see cref="CatalogMigrator"/> writes for the synthetic legacy catalogs in <c>testdata/legacy</c> (issue #234).
/// A frozen standalone migrator must reproduce these <c>.cdex</c> files exactly.
/// The metadata holds the path of the source .cde (ActualFileName), which the test chooses, so that string and the
/// metadata length that counts it are the only bytes not compared. The reference files hold the relative name, e.g. "unicode.cde".
/// </summary>
[TestFixture]
public class LegacyMigrationFixtureTests
{
    private static string FixtureDir => Path.Combine(AppContext.BaseDirectory, "testdata", "legacy");

    private static readonly string[] Names = LegacyFixtureBuilder.Cases.Select(c => c.Name).ToArray();

    [Test]
    public void Every_fixture_is_checked_in()
    {
        foreach (var name in Names)
        {
            Assert.That(File.Exists(Path.Combine(FixtureDir, name + ".cde")), Is.True, name + ".cde");
            Assert.That(File.Exists(Path.Combine(FixtureDir, name + ".cdex")), Is.True, name + ".cdex");
        }
    }

    [TestCaseSource(nameof(Names))]
    public void Migrating_the_fixture_gives_the_reference_cdex(string name)
    {
        var temp = Directory.CreateTempSubdirectory("cde-legacy-migrate").FullName;
        try
        {
            var cde = Path.Combine(temp, name + ".cde");
            File.Copy(Path.Combine(FixtureDir, name + ".cde"), cde);
            using var repository = new CatalogRepository(Logger.None);

            var result = new CatalogMigrator(repository).Migrate(cde);

            Assert.That(result.Outcome, Is.EqualTo(MigrationOutcome.Migrated), result.Message);
            var expected = File.ReadAllBytes(Path.Combine(FixtureDir, name + ".cdex"));
            var actual = File.ReadAllBytes(Path.Combine(temp, name + ".cdex"));
            Assert.That(ReadActualFileName(expected), Is.EqualTo(name + ".cde"));
            Assert.That(ReadActualFileName(actual), Is.EqualTo(cde));
            Assert.That(WithoutActualFileName(actual), Is.EqualTo(WithoutActualFileName(expected)));
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }

    [Test]
    public void The_hashed_fixture_carries_hashes_that_the_reference_drops()
    {
        var raw = MessagePackSerializer.Deserialize<RootEntry>(
            File.ReadAllBytes(Path.Combine(FixtureDir, "hashed.cde")), MessagePackConfig.Options);
        Assert.That(raw.Children[0].IsHashDone, Is.True);

        using var reader = new ColumnarCatalogReader(Path.Combine(FixtureDir, "hashed.cdex"));
        Assert.That(reader.Hashes, Is.EqualTo(CatalogHashes.None));
    }

    [Test]
    public void The_version2_fixture_was_written_as_version_2()
    {
        var raw = MessagePackSerializer.Deserialize<RootEntry>(
            File.ReadAllBytes(Path.Combine(FixtureDir, "version2.cde")), MessagePackConfig.Options);
        Assert.That(raw.Version, Is.EqualTo(2));
    }

    // Header: magic(4) version(4) count(4) flags(4), then ColumnCount x (offset i64, length i64). Meta is the last column.
    private const int MetaColumnEntry = 16 + 16 * (ColumnarFormat.ColumnCount - 1);

    private static long MetaOffset(byte[] file) => BinaryPrimitives.ReadInt64LittleEndian(file.AsSpan(MetaColumnEntry));

    // Meta is the last column. Its strings are length-prefixed: rootPath, volumeName, defaultFileName, actualFileName (see ColumnarFormat.BuildMeta).
    private static (int Start, int End) ActualFileNameSpan(byte[] file)
    {
        var pos = (int)MetaOffset(file);
        for (var i = 0; i < 3; i++) pos += 4 + BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(pos));
        return (pos, pos + 4 + BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(pos)));
    }

    private static string ReadActualFileName(byte[] file)
    {
        var (start, end) = ActualFileNameSpan(file);
        return Encoding.UTF8.GetString(file, start + 4, end - start - 4);
    }

    private static byte[] WithoutActualFileName(byte[] file)
    {
        var (start, end) = ActualFileNameSpan(file);
        var removed = end - start - 4;
        var copy = new byte[file.Length - removed];
        Buffer.BlockCopy(file, 0, copy, 0, start + 4);
        BinaryPrimitives.WriteInt32LittleEndian(copy.AsSpan(start), 0);
        Buffer.BlockCopy(file, end, copy, start + 4, file.Length - end);
        var metaLength = BinaryPrimitives.ReadInt64LittleEndian(file.AsSpan(MetaColumnEntry + 8));
        BinaryPrimitives.WriteInt64LittleEndian(copy.AsSpan(MetaColumnEntry + 8), metaLength - removed);
        return copy;
    }
}
