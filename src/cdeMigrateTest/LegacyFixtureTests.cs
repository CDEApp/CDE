using System.Buffers.Binary;
using System.Text;
using cdeLib.Entities.Columnar;
using CdeMigrate;
using MessagePack;
using NUnit.Framework;

namespace CdeMigrateTest;

/// <summary>
/// The tool must write exactly what cde migrate wrote from the synthetic legacy catalogs in <c>testdata/legacy</c> (issue #234).
/// The .cdex metadata holds the path of the source .cde (ActualFileName) as the caller gave it. The reference files hold the
/// relative name, e.g. "unicode.cde", so migrating by that relative name gives the whole file back byte for byte. Migrating by
/// an absolute path, which is what folder discovery does, differs only in that one string and the metadata length that counts it.
/// </summary>
[TestFixture]
public class LegacyFixtureTests : MigrateTestBase
{
    [Test]
    public void Every_fixture_is_checked_in()
    {
        foreach (var name in FixtureNames)
        {
            Assert.That(File.Exists(Path.Combine(FixtureDir, name + ".cde")), Is.True, name + ".cde");
            Assert.That(File.Exists(Path.Combine(FixtureDir, name + ".cdex")), Is.True, name + ".cdex");
        }
    }

    [TestCaseSource(nameof(FixtureNames))]
    public void Migrating_the_fixture_by_its_relative_name_gives_the_reference_cdex_byte_for_byte(string name)
    {
        CopyFixture(name);
        MigrationResult? result = null;

        InCurrentDirectory(Dir, () => result = CatalogMigrator.Migrate(name + ".cde"));

        Assert.That(result!.Outcome, Is.EqualTo(MigrationOutcome.Migrated), result.Message);
        var expected = File.ReadAllBytes(Path.Combine(FixtureDir, name + ".cdex"));
        var actual = File.ReadAllBytes(InDir(name + ".cdex"));
        Assert.That(actual, Is.EqualTo(expected));
    }

    [TestCaseSource(nameof(FixtureNames))]
    public void Migrating_the_fixture_by_its_absolute_path_differs_only_in_the_actual_file_name(string name)
    {
        var cde = CopyFixture(name);

        var result = CatalogMigrator.Migrate(cde);

        Assert.That(result.Outcome, Is.EqualTo(MigrationOutcome.Migrated), result.Message);
        var expected = File.ReadAllBytes(Path.Combine(FixtureDir, name + ".cdex"));
        var actual = File.ReadAllBytes(InDir(name + ".cdex"));
        Assert.That(ReadActualFileName(expected), Is.EqualTo(name + ".cde"));
        Assert.That(ReadActualFileName(actual), Is.EqualTo(cde));
        Assert.That(WithoutActualFileName(actual), Is.EqualTo(WithoutActualFileName(expected)));
    }

    [Test]
    public void The_hashed_fixture_carries_hashes_that_the_reference_drops()
    {
        // The raw tree: root key 15 is Children, a DirEntry key 2 is its Hash16 as [HashA, HashB].
        var root = (object[])MessagePackSerializer.Deserialize<object>(File.ReadAllBytes(Path.Combine(FixtureDir, "hashed.cde")))!;
        var firstChild = (object[])((object[])root[15])[0];
        Assert.That(firstChild[2], Is.InstanceOf<object[]>());

        using var reader = new ColumnarCatalogReader(Path.Combine(FixtureDir, "hashed.cdex"));
        Assert.That(reader.Hashes, Is.EqualTo(CatalogHashes.None));
    }

    [Test]
    public void The_version2_fixture_was_written_as_version_2()
    {
        var legacy = MessagePackSerializer.Deserialize<LegacyRootEntry>(File.ReadAllBytes(Path.Combine(FixtureDir, "version2.cde")));
        Assert.That(legacy.Version, Is.EqualTo(2));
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
