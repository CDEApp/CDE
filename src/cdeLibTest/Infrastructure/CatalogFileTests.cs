using System.IO;
using cdeLib.Infrastructure;
using NUnit.Framework;

namespace cdeLibTest.Infrastructure;

[TestFixture]
public class CatalogFileTests
{
    private string _dir;

    [SetUp]
    public void SetUp() => _dir = Directory.CreateTempSubdirectory("cde-catalog-file").FullName;

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void Replace_puts_the_staged_file_in_place_of_the_target(bool posixRenameAvailable)
    {
        var target = Path.Combine(_dir, "c.cdex");
        var staged = target + ".tmp";
        File.WriteAllText(target, "old");
        File.WriteAllText(staged, "new");

        CatalogFile.Replace(staged, target, posixRenameAvailable ? CatalogFile.TryPosixRename : (_, _) => false);

        Assert.That(File.ReadAllText(target), Is.EqualTo("new"));
        Assert.That(File.Exists(staged), Is.False);
    }

    [Test]
    [Platform("Win")]
    public void The_posix_rename_replaces_a_file_that_is_open_on_a_local_volume()
    {
        var target = Path.Combine(_dir, "c.cdex");
        var staged = target + ".tmp";
        File.WriteAllText(target, "old");
        File.WriteAllText(staged, "new");

        using (new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            Assert.That(CatalogFile.TryPosixRename(staged, target), Is.True);

        Assert.That(File.ReadAllText(target), Is.EqualTo("new"));
    }
}
