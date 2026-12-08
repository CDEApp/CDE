using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using cde;
using cde.CommandLine;
using cdeLib;
using cdeLib.Catalog;
using cdeLib.Duplicates;
using cdeLib.Entities.Columnar;
using cdeLib.Hashing;
using cdeLib.Upgrade;
using NSubstitute;
using NUnit.Framework;
using SlimMessageBus;

namespace cdeLibTest;

/// <summary>
/// The <c>cde</c> CLI never opens a legacy <c>.cde</c> catalog (issue #234): it finds them by file name, prints one
/// line pointing at <c>cde-migrate</c>, and works on the <c>.cdex</c> catalogs that are there. Each legacy file in these
/// tests is garbage bytes, so any attempt to parse one would throw.
/// </summary>
[TestFixture]
[NonParallelizable]
public class CdeCliLegacyTests
{
    private string _dir;
    private string _oldDir;
    private TextWriter _oldError;
    private StringWriter _error;
    private IFindService _find;
    private IMessageBus _bus;

    private static string FixtureCdex => Path.Combine(AppContext.BaseDirectory, "testdata", "legacy", "hashed.cdex");

    [SetUp]
    public void SetUp()
    {
        _dir = Directory.CreateTempSubdirectory("cde-cli-legacy").FullName;
        _oldDir = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(_dir);
        _oldError = Console.Error;
        _error = new StringWriter();
        Console.SetError(_error);
        _find = Substitute.For<IFindService>();
        _bus = Substitute.For<IMessageBus>();
    }

    [TearDown]
    public void TearDown()
    {
        Console.SetError(_oldError);
        Directory.SetCurrentDirectory(_oldDir);
        try { Directory.Delete(_dir, true); } catch (IOException) { /* ignore */ }
    }

    private CdeApp MakeApp() => new(_find, _bus, new OperationCancellation());

    private void Garbage(string relative)
    {
        var path = Path.Combine(_dir, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, [0xde, 0xad, 0xbe, 0xef, 0x00, 0x01]);
    }

    private void Cdex(string relative)
    {
        var path = Path.Combine(_dir, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.Copy(FixtureCdex, path);
    }

    private void AssertNotice(int count)
    {
        var noun = count == 1 ? "catalog" : "catalogs";
        Assert.That(_error.ToString(), Does.Contain($"{count} legacy .cde {noun} found; run cde-migrate to convert them"));
    }

    // ---- find ----

    [Test]
    public void Find_with_only_cde_prints_the_notice_and_fails_without_opening_them()
    {
        Garbage("a.cde");
        Garbage("b.cde");

        var exit = MakeApp().RunFind("x", "--find");

        Assert.That(exit, Is.Not.Zero);
        AssertNotice(2);
        _find.DidNotReceiveWithAnyArgs().Find(default, default, default);
        _find.DidNotReceiveWithAnyArgs().FindColumnar(default, default, default);
    }

    [Test]
    public void Find_with_cde_and_cdex_searches_the_cdex_and_prints_the_notice()
    {
        Garbage("old.cde");
        Cdex("new.cdex");

        var exit = MakeApp().RunFind("x", "--find");

        Assert.That(exit, Is.Zero);
        AssertNotice(1);
        _find.Received(1).FindColumnar("x", "--find", Arg.Is<IList<ColumnarCatalogReader>>(r => r.Count == 1));
        _find.DidNotReceiveWithAnyArgs().Find(default, default, default);
    }

    [Test]
    public void Find_counts_a_cde_one_folder_down()
    {
        Garbage(Path.Combine("sub", "old.cde"));
        Cdex("new.cdex");

        MakeApp().RunFind("x", "--find");

        AssertNotice(1);
    }

    [Test]
    public void Find_with_only_cdex_prints_no_notice()
    {
        Cdex("new.cdex");

        var exit = MakeApp().RunFind("x", "--find");

        Assert.That(exit, Is.Zero);
        Assert.That(_error.ToString(), Does.Not.Contain("legacy"));
    }

    [Test]
    public void Find_does_not_count_a_cdex_as_a_legacy_cde()
    {
        Cdex("new.cdex");
        Cdex("other.cdex");

        MakeApp().RunFind("x", "--find");

        Assert.That(_error.ToString(), Does.Not.Contain("legacy"));
    }

    // ---- hash, dupes, update ----

    [Test]
    public async Task Hash_with_only_cde_fails_with_the_notice_and_does_not_run()
    {
        Garbage("a.cde");

        var exit = await MakeApp().HashCatalogAsync();

        Assert.That(exit, Is.Not.Zero);
        AssertNotice(1);
        await _bus.DidNotReceiveWithAnyArgs().Send(Arg.Any<HashCatalogCommand>());
    }

    [Test]
    public async Task Hash_of_one_named_cde_fails_with_the_notice()
    {
        Garbage("a.cde");

        var exit = await MakeApp().HashCatalogAsync("a.cde");

        Assert.That(exit, Is.Not.Zero);
        Assert.That(_error.ToString(), Does.Contain("a.cde is a legacy .cde catalog; run cde-migrate"));
        await _bus.DidNotReceiveWithAnyArgs().Send(Arg.Any<HashCatalogCommand>());
    }

    [Test]
    public async Task Hash_with_cde_and_cdex_runs_and_prints_the_notice()
    {
        Garbage("a.cde");
        Cdex("b.cdex");

        var exit = await MakeApp().HashCatalogAsync();

        Assert.That(exit, Is.Zero);
        AssertNotice(1);
        await _bus.Received(1).Send(Arg.Any<HashCatalogCommand>(), cancellationToken: Arg.Any<System.Threading.CancellationToken>());
    }

    [Test]
    public async Task Dupes_with_only_cde_fails_with_the_notice_and_does_not_run()
    {
        Garbage("a.cde");

        var exit = await MakeApp().FindDupesAsync();

        Assert.That(exit, Is.Not.Zero);
        AssertNotice(1);
        await _bus.DidNotReceiveWithAnyArgs().Send(Arg.Any<FindDuplicatesCommand>());
    }

    [Test]
    public async Task Update_of_a_cde_refuses_with_the_notice_and_does_not_run()
    {
        Garbage("a.cde");

        var exit = await MakeApp().UpdateAsync(new UpdateOptions { FileName = "a.cde", Description = "d" });

        Assert.That(exit, Is.Not.Zero);
        Assert.That(_error.ToString(), Does.Contain("cde-migrate"));
        await _bus.DidNotReceiveWithAnyArgs().Send(Arg.Any<UpdateCommand>());
    }

    [Test]
    public async Task Update_of_a_cdex_still_runs()
    {
        Cdex("b.cdex");

        var exit = await MakeApp().UpdateAsync(new UpdateOptions { FileName = "b.cdex", Description = "d" });

        Assert.That(exit, Is.Zero);
        await _bus.Received(1).Send(Arg.Any<UpdateCommand>(), cancellationToken: Arg.Any<System.Threading.CancellationToken>());
    }

    // ---- cde migrate launcher ----

    [Test]
    public void The_tool_is_looked_for_next_to_the_running_cde()
    {
        var expected = OperatingSystem.IsWindows() ? "cde-migrate.exe" : "cde-migrate";

        Assert.That(MigrateLauncher.ToolFileName, Is.EqualTo(expected));
        Assert.That(MigrateLauncher.ToolPath(_dir), Is.EqualTo(Path.Combine(_dir, expected)));
    }

    [Test]
    public void A_missing_tool_prints_where_to_get_it_and_fails()
    {
        var stderr = new StringWriter();

        var exit = MigrateLauncher.Run(Path.Combine(_dir, MigrateLauncher.ToolFileName), ["x.cde"], stderr);

        Assert.That(exit, Is.Not.Zero);
        Assert.That(stderr.ToString(), Does.Contain("cde-migrate").And.Contain("github.com/CDEApp/CDE/releases"));
    }

    [Test]
    public void The_migrate_options_become_the_tool_arguments()
    {
        var none = MigrateLauncher.ArgumentsFor(new MigrateOptions());
        var all = MigrateLauncher.ArgumentsFor(new MigrateOptions { Path = "my catalogs/a.cde", DryRun = true, Json = true });

        Assert.That(none, Is.Empty);
        Assert.That(all, Is.EqualTo(new[] { "my catalogs/a.cde", "--dry-run", "--json" }));
    }

    [Test]
    public void The_tool_gets_the_arguments_and_its_exit_code_is_returned()
    {
        var argsFile = Path.Combine(_dir, "args.txt");
        var stub = WriteStubTool(argsFile, exitCode: 7);

        var exit = MigrateLauncher.Run(stub, ["a b.cde", "--dry-run"], new StringWriter());

        Assert.That(exit, Is.EqualTo(7));
        var lines = File.ReadAllLines(argsFile);
        Assert.That(lines, Is.EqualTo(new[] { "a b.cde", "--dry-run" }));
    }

    private string WriteStubTool(string argsFile, int exitCode)
    {
        if (OperatingSystem.IsWindows())
        {
            var cmd = Path.Combine(_dir, "stub.cmd");
            File.WriteAllText(cmd,
                $"@echo off\r\nif exist \"{argsFile}\" del \"{argsFile}\"\r\n:next\r\nif \"%~1\"==\"\" goto done\r\n>>\"{argsFile}\" echo %~1\r\nshift\r\ngoto next\r\n:done\r\nexit /b {exitCode}\r\n");
            return cmd;
        }

        var sh = Path.Combine(_dir, "stub.sh");
        File.WriteAllText(sh, $"#!/bin/sh\nfor a in \"$@\"; do echo \"$a\" >> '{argsFile}'; done\nexit {exitCode}\n");
        File.SetUnixFileMode(sh, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return sh;
    }
}
