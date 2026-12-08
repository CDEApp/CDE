using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using cdeLib;
using cdeLib.Entities;
using cdeLib.Infrastructure.Config;
using NSubstitute;
using NUnit.Framework;
using Serilog;

namespace cdeLibTest;

public class DirEntryTestBase
{
    private RootEntry _re1;
    protected DirEntry De1;
    protected DirEntry Fe2;
    protected List<RootEntry> RootEntries;

    protected void RebuildTestRoot(IConfiguration config)
    {
        _re1 = new RootEntry(config) { Path = @"C:\" };
        De1 = new DirEntry(true) { Path = "de1" };
        Fe2 = new DirEntry { Path = "fe2" };
        De1.AddChild(Fe2);
        _re1.AddChild(De1);
        _re1.SetInMemoryFields();
        RootEntries = [_re1];
    }
}

// ReSharper disable InconsistentNaming
[TestFixture]
public class DirEntryEnumeratorTest : DirEntryTestBase
{
    private readonly IConfiguration _config = Substitute.For<IConfiguration>();

    [SetUp]
    public void RunBeforeEveryTest()
    {
        _config.ProgressUpdateInterval.Returns(5000);
        RebuildTestRoot(_config);
    }

    [Test]
    public void Constructor_Minimal_NoErrors()
    {
        RootEntries = [];
        Assert.DoesNotThrow(() => _ = new DirEntryEnumerator(RootEntries));
    }

    [Test]
    public void MoveNext_NoRootEntries_FirstMoveNextFalse()
    {
        RootEntries = [];

        var e = new DirEntryEnumerator(RootEntries);

        Assert.That(e.Current, Is.Null);
        Assert.That(e.MoveNext(), Is.False);
    }

    [Test]
    public void MoveNext_WithTree_CurrentIsNullBeforeMoveNext()
    {
        var e = new DirEntryEnumerator(RootEntries);

        Assert.That(e.Current, Is.Null);
    }

    [Test]
    public void MoveNext_WithTree_FirstMoveNextIsTrue()
    {
        var e = new DirEntryEnumerator(RootEntries);

        Assert.That(e.MoveNext(), Is.True);
    }

    [Test]
    public void MoveNext_WithTree_AfterMoveNextCurrentHasFirstEntry()
    {
        var e = new DirEntryEnumerator(RootEntries);
        e.MoveNext();

        Assert.That(e.Current, Is.EqualTo(De1), "Did not get de1 entry.");
    }

    [Test]
    public void MoveNext_WithTree_AfterTwoMoveNextCurrentHasSecondEntry()
    {
        var e = new DirEntryEnumerator(RootEntries);
        e.MoveNext();
        e.MoveNext();

        Assert.That(e.Current, Is.EqualTo(Fe2), "Did not get fe2 entry.");
    }

    [Test]
    public void MoveNext_WithTree_ThirdMoveNextReturnsFalse()
    {
        var e = new DirEntryEnumerator(RootEntries);
        e.MoveNext();
        e.MoveNext();

        Assert.That(e.MoveNext(), Is.False, "There are only supposed to be 2 entries");
    }

    [Test]
    public void ListOfRootEntryTest_TryOutEnumerable()
    {
        var fe3 = new DirEntry { Path = "fe3" };
        De1.AddChild(fe3);
        var myListEnumerator = new DirEntryEnumerator(RootEntries);

        var expectList = new List<DirEntry> { De1, Fe2, fe3 };
        var expectEnumerator = expectList.GetEnumerator();

        while (myListEnumerator.MoveNext() && expectEnumerator.MoveNext())
        {
            Console.WriteLine($"a {myListEnumerator.Current.Path}");
            if (expectEnumerator.Current != null)
            {
                Console.WriteLine($"b {expectEnumerator.Current.Path}");
                Assert.That(myListEnumerator.Current, Is.EqualTo(expectEnumerator.Current), "Sequence of directory entries is not matching.");
            }
        }
    }
}

// ReSharper restore InconsistentNaming