using System;
using System.IO;
using cde.ScanProgress;
using NUnit.Framework;

namespace cdeLibTest;

[TestFixture]
public class CatalogSaveFailedExceptionTests
{
    private const string Hint = "another program";

    [Test]
    public void A_full_disk_gets_the_plain_message()
    {
        var ex = CatalogSaveFailedException.For("c.cdex", new IOException("There is not enough space on the disk.", unchecked((int)0x80070070)));

        Assert.That(ex.Message, Is.EqualTo("Could not save c.cdex: There is not enough space on the disk."));
    }

    [Test]
    public void Access_denied_gets_the_hint()
    {
        var ex = CatalogSaveFailedException.For("c.cdex", new UnauthorizedAccessException("Access is denied."));

        Assert.That(ex.Message, Does.StartWith("Could not save c.cdex: Access is denied.").And.Contain(Hint));
    }

    [TestCase(unchecked((int)0x80070020))]
    [TestCase(unchecked((int)0x80070021))]
    public void A_sharing_or_lock_violation_gets_the_hint(int hresult)
    {
        var ex = CatalogSaveFailedException.For("c.cdex", new IOException("in use", hresult));

        Assert.That(ex.Message, Does.Contain(Hint));
    }
}
