using System.IO;
using cdeAppCore;
using NUnit.Framework;

namespace cdeAppCoreTest;

[TestFixture]
public class LegacyCatalogNoticeTests
{
    [Test]
    public void No_legacy_files_means_no_notice()
    {
        Assert.That(LegacyCatalogNotice.Message([]), Is.Null);
    }

    [Test]
    public void The_command_names_the_folder_in_quotes()
    {
        Assert.That(LegacyCatalogNotice.Command(@"C:\My Cats"), Is.EqualTo("cde-migrate \"C:\\My Cats\""));
    }

    [Test]
    public void There_is_one_command_for_each_folder_holding_a_legacy_file()
    {
        var a = Path.Combine("cats", "a");
        var b = Path.Combine("cats", "b");

        var commands = LegacyCatalogNotice.Commands([Path.Combine(a, "1.cde"), Path.Combine(a, "2.cde"), Path.Combine(b, "3.cde")]);

        Assert.That(commands, Is.EqualTo(new[] { $"cde-migrate \"{a}\"", $"cde-migrate \"{b}\"" }));
    }

    [Test]
    public void The_message_gives_the_count_the_command_and_the_docs_link()
    {
        var folder = Path.Combine("cats", "a");

        var message = LegacyCatalogNotice.Message([Path.Combine(folder, "1.cde"), Path.Combine(folder, "2.cde")]);

        Assert.That(message, Does.StartWith("2 legacy .cde catalogs not loaded."));
        Assert.That(message, Does.Contain($"cde-migrate \"{folder}\""));
        Assert.That(message, Does.Contain(LegacyCatalogNotice.DocsUrl));
    }

    [Test]
    public void One_file_reads_in_the_singular()
    {
        var message = LegacyCatalogNotice.Message([Path.Combine("cats", "1.cde")]);

        Assert.That(message, Does.StartWith("1 legacy .cde catalog not loaded."));
        Assert.That(message, Does.Contain("Convert it"));
    }
}
