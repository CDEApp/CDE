using cdeLib.Entities.Columnar;
using CdeMigrate;
using NUnit.Framework;

namespace CdeMigrateTest;

/// <summary>
/// Ported from cdeLibTest's CatalogMigratorTests. <see cref="CatalogMigrator"/> converts a legacy .cde to a .cdex beside it,
/// writing through a .tmp, and renames the source to .cde.migrated. It never overwrites a .cdex or a .cde.migrated.
/// The legacy catalog is the drive-nested fixture, written by the last build that saved .cde files.
/// </summary>
[TestFixture]
public class CatalogMigratorTests : MigrateTestBase
{
    private string Cde => InDir("one.cde");
    private string Cdex => InDir("one.cdex");
    private string Migrated => InDir("one.cde.migrated");

    [SetUp]
    public void WriteLegacyCatalog() => CopyFixture("drive-nested", "one");

    private string[] LeftoverTmpFiles() => Directory.GetFiles(Dir, "*.tmp");

    [Test]
    public void Migrate_writes_no_hash_column_for_a_hashed_cde()
    {
        File.Delete(Cde);
        CopyFixture("hashed", "one");

        var result = CatalogMigrator.Migrate(Cde);

        Assert.That(result.Outcome, Is.EqualTo(MigrationOutcome.Migrated));
        using var reader = new ColumnarCatalogReader(Cdex);
        Assert.That(reader.Hashes, Is.EqualTo(CatalogHashes.None));
        for (var i = 1; i < reader.Count; i++) Assert.That(reader.IsHashDone(i), Is.False, reader.NameOf(i));
    }

    [Test]
    public void Migrate_writes_the_cdex_and_renames_the_source()
    {
        var result = CatalogMigrator.Migrate(Cde);

        Assert.That(result.Outcome, Is.EqualTo(MigrationOutcome.Migrated), result.Message);
        Assert.That(result.TargetPath, Is.EqualTo(Cdex));
        Assert.That(result.Entries, Is.GreaterThan(0));
        using (var reader = new ColumnarCatalogReader(Cdex))
        {
            Assert.That(reader.RootPath, Is.EqualTo(@"C:\users"));
            Assert.That(reader.Count, Is.EqualTo(result.Entries));
        }

        Assert.That(File.Exists(Cde), Is.False);
        Assert.That(File.Exists(Migrated), Is.True);
        Assert.That(LeftoverTmpFiles(), Is.Empty);
    }

    [Test]
    public void Migrate_skips_a_cde_that_already_has_a_cdex()
    {
        File.WriteAllText(Cdex, "existing");

        var result = CatalogMigrator.Migrate(Cde);

        Assert.That(result.Outcome, Is.EqualTo(MigrationOutcome.Skipped));
        Assert.That(File.ReadAllText(Cdex), Is.EqualTo("existing"));
        Assert.That(File.Exists(Cde), Is.True);
        Assert.That(File.Exists(Migrated), Is.False);
    }

    [Test]
    public void Migrate_an_unreadable_cde_fails_and_leaves_no_output()
    {
        File.WriteAllBytes(Cde, [1, 2, 3, 4, 5]);

        var result = CatalogMigrator.Migrate(Cde);

        Assert.That(result.Outcome, Is.EqualTo(MigrationOutcome.Failed));
        Assert.That(result.Message, Is.Not.Empty);
        Assert.That(File.Exists(Cdex), Is.False);
        Assert.That(LeftoverTmpFiles(), Is.Empty);
        Assert.That(File.Exists(Cde), Is.True);
    }

    [Test]
    public void Migrate_keeps_the_source_when_the_migrated_name_is_taken()
    {
        File.WriteAllText(Migrated, "older copy");

        var result = CatalogMigrator.Migrate(Cde);

        Assert.That(result.Outcome, Is.EqualTo(MigrationOutcome.MigratedNotRenamed));
        Assert.That(result.Message, Is.Not.Empty);
        Assert.That(File.Exists(Cdex), Is.True);
        Assert.That(File.Exists(Cde), Is.True);
        Assert.That(File.ReadAllText(Migrated), Is.EqualTo("older copy"));
    }

    [Test]
    public void Migrate_cancelled_writes_nothing()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.Throws<OperationCanceledException>(() => CatalogMigrator.Migrate(Cde, cancellationToken: cts.Token));

        Assert.That(File.Exists(Cdex), Is.False);
        Assert.That(LeftoverTmpFiles(), Is.Empty);
        Assert.That(File.Exists(Cde), Is.True);
    }

    [Test]
    public void Unmigrated_keeps_only_cde_files_without_a_cdex_beside_them()
    {
        var withTwin = InDir("done.cde");
        var without = InDir("todo.cde");
        File.WriteAllText(withTwin, "");
        File.WriteAllText(InDir("done.cdex"), "");
        File.WriteAllText(without, "");

        Assert.That(CatalogMigrator.Unmigrated([withTwin, without]), Is.EqualTo(new[] { without }));
    }

    [Test]
    public void Migrate_a_missing_file_fails_without_throwing()
    {
        var result = CatalogMigrator.Migrate(InDir("nothing.cde"));

        Assert.That(result.Outcome, Is.EqualTo(MigrationOutcome.Failed));
        Assert.That(File.Exists(InDir("nothing.cdex")), Is.False);
    }

    [Test]
    public void Dry_run_loads_the_catalog_but_writes_and_renames_nothing()
    {
        var before = Snapshot();

        var result = CatalogMigrator.Migrate(Cde, dryRun: true);

        Assert.That(result.Outcome, Is.EqualTo(MigrationOutcome.WouldMigrate), result.Message);
        Assert.That(result.Entries, Is.GreaterThan(0));
        Assert.That(Snapshot(), Is.EqualTo(before));
    }
}
