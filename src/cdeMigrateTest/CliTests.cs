using System.Diagnostics;
using System.Text.Json;
using CdeMigrate;
using NUnit.Framework;

namespace CdeMigrateTest;

[TestFixture]
public class CliTests : MigrateTestBase
{
    private sealed record Run(int Exit, string Out, string Err)
    {
        public string[] Lines => Out.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    private static Run RunCli(params string[] args) => RunCli(CancellationToken.None, args);

    private static Run RunCli(CancellationToken token, params string[] args)
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var exit = Cli.Run(args, stdout, stderr, token);
        return new Run(exit, stdout.ToString(), stderr.ToString());
    }

    private string BadCde(string name = "bad") => WriteBad(InDir(name + ".cde"));

    private static string WriteBad(string path)
    {
        File.WriteAllBytes(path, [1, 2, 3, 4, 5]);
        return path;
    }

    [Test]
    public void A_file_argument_migrates_that_file_and_exits_0()
    {
        var cde = CopyFixture("unicode");

        var run = RunCli(cde);

        Assert.That(run.Exit, Is.EqualTo(Cli.ExitOk), run.Err);
        Assert.That(run.Out, Does.Contain("unicode.cde").And.Contain("unicode.cdex").And.Contain("Migrated 1 of 1 catalog(s) to .cdex."));
        Assert.That(File.Exists(InDir("unicode.cdex")), Is.True);
        Assert.That(File.Exists(cde + ".migrated"), Is.True);
        Assert.That(File.Exists(cde), Is.False);
    }

    [Test]
    public void No_argument_migrates_the_current_folder_and_one_level_down_only()
    {
        CopyFixture("unicode");
        CopyFixture("unc", subFolder: "one");
        CopyFixture("hashed", subFolder: Path.Combine("one", "two"));
        Run? run = null;

        InCurrentDirectory(Dir, () => run = RunCli());

        Assert.That(run!.Exit, Is.EqualTo(Cli.ExitOk), run.Err);
        Assert.That(File.Exists(InDir("unicode.cdex")), Is.True);
        Assert.That(File.Exists(Path.Combine(Dir, "one", "unc.cdex")), Is.True);
        Assert.That(File.Exists(Path.Combine(Dir, "one", "two", "hashed.cde")), Is.True, "two levels down is not searched");
        Assert.That(File.Exists(Path.Combine(Dir, "one", "two", "hashed.cdex")), Is.False);
        Assert.That(run.Out, Does.Contain("Migrated 2 of 2 catalog(s) to .cdex."));
    }

    [Test]
    public void A_folder_argument_is_searched_like_the_current_folder()
    {
        CopyFixture("unicode");
        CopyFixture("unc", subFolder: "one");

        var run = RunCli(Dir);

        Assert.That(run.Exit, Is.EqualTo(Cli.ExitOk), run.Err);
        Assert.That(Directory.GetFiles(Dir, "*.cdex", SearchOption.AllDirectories), Has.Length.EqualTo(2));
    }

    [Test]
    public void A_folder_search_does_not_pick_up_cdex_files()
    {
        File.WriteAllText(InDir("already.cdex"), "not a catalog");

        var run = RunCli(Dir);

        Assert.That(run.Exit, Is.EqualTo(Cli.ExitOk), run.Err);
        Assert.That(run.Out, Does.Contain("No .cde catalogs found to migrate."));
    }

    [Test]
    public void Nothing_to_migrate_exits_0()
    {
        var run = RunCli(Dir);

        Assert.That(run.Exit, Is.EqualTo(Cli.ExitOk));
        Assert.That(run.Out, Does.Contain("No .cde catalogs found to migrate."));
    }

    [Test]
    public void A_failed_catalog_exits_1_and_the_good_catalogs_are_still_migrated()
    {
        CopyFixture("unicode");
        var bad = BadCde();

        var run = RunCli(Dir);

        Assert.That(run.Exit, Is.EqualTo(Cli.ExitFailed));
        Assert.That(run.Out, Does.Contain("error migrating " + bad).And.Contain("Migrated 1 of 2 catalog(s) to .cdex."));
        Assert.That(File.Exists(InDir("unicode.cdex")), Is.True);
        Assert.That(File.Exists(InDir("bad.cdex")), Is.False);
        Assert.That(File.Exists(bad), Is.True);
    }

    [Test]
    public void A_catalog_with_a_cdex_already_is_skipped_and_exits_0()
    {
        var cde = CopyFixture("unicode");
        File.WriteAllText(InDir("unicode.cdex"), "existing");

        var run = RunCli(cde);

        Assert.That(run.Exit, Is.EqualTo(Cli.ExitOk));
        Assert.That(run.Out, Does.Contain("skip (unicode.cdex already exists)"));
        Assert.That(File.ReadAllText(InDir("unicode.cdex")), Is.EqualTo("existing"));
    }

    [Test]
    public void A_path_that_does_not_exist_exits_2_with_a_message_on_stderr()
    {
        var run = RunCli(InDir("missing.cde"));

        Assert.That(run.Exit, Is.EqualTo(Cli.ExitUsage));
        Assert.That(run.Err, Does.Contain("Not found: " + InDir("missing.cde")));
        Assert.That(run.Out, Is.Empty);
    }

    [TestCase("--nope")]
    [TestCase("-x")]
    public void An_unknown_option_exits_2_and_shows_the_usage(string option)
    {
        var run = RunCli(option);

        Assert.That(run.Exit, Is.EqualTo(Cli.ExitUsage));
        Assert.That(run.Err, Does.Contain("Unknown option: " + option).And.Contain("Usage: cde-migrate"));
    }

    [Test]
    public void Two_paths_exit_2()
    {
        var run = RunCli("a.cde", "b.cde");

        Assert.That(run.Exit, Is.EqualTo(Cli.ExitUsage));
        Assert.That(run.Err, Does.Contain("Only one path may be given."));
    }

    [Test]
    public void Help_prints_the_usage_on_stdout_and_exits_0()
    {
        var run = RunCli("--help");

        Assert.That(run.Exit, Is.EqualTo(Cli.ExitOk));
        Assert.That(run.Out, Does.Contain("Usage: cde-migrate").And.Contain("--dry-run").And.Contain("--json"));
    }

    [Test]
    public void Cancelling_exits_130_and_leaves_nothing_partial()
    {
        var cde = CopyFixture("unicode");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var run = RunCli(cts.Token, cde);

        Assert.That(run.Exit, Is.EqualTo(Cli.ExitCancelled));
        Assert.That(Directory.GetFiles(Dir), Is.EqualTo(new[] { cde }));
    }

    [Test]
    public void Dry_run_touches_nothing_and_says_what_would_happen()
    {
        CopyFixture("unicode");
        CopyFixture("unc", subFolder: "one");
        File.WriteAllText(InDir("done.cdex"), "x");
        File.Copy(InDir("unicode.cde"), InDir("done.cde"));
        var before = Snapshot();

        var run = RunCli("--dry-run", Dir);

        Assert.That(run.Exit, Is.EqualTo(Cli.ExitOk), run.Err);
        Assert.That(Snapshot(), Is.EqualTo(before));
        Assert.That(run.Out, Does.Contain("would migrate unicode.cde").And.Contain("would migrate unc.cde")
            .And.Contain("skip (done.cdex already exists)")
            .And.Contain("Dry run: 2 of 3 catalog(s) would be migrated to .cdex. Nothing was written."));
    }

    [Test]
    public void Dry_run_reports_an_unreadable_catalog_and_exits_1()
    {
        BadCde();
        var before = Snapshot();

        var run = RunCli(Dir, "--dry-run");

        Assert.That(run.Exit, Is.EqualTo(Cli.ExitFailed));
        Assert.That(run.Out, Does.Contain("error migrating"));
        Assert.That(Snapshot(), Is.EqualTo(before));
    }

    [Test]
    public void Json_prints_one_line_per_catalog_then_a_summary()
    {
        var unicode = CopyFixture("unicode");
        var hashed = CopyFixture("hashed");
        var bad = BadCde();
        CopyFixture("unc");
        File.WriteAllText(InDir("unc.cdex"), "existing");

        var run = RunCli("--json", Dir);

        Assert.That(run.Exit, Is.EqualTo(Cli.ExitFailed));
        var lines = run.Lines.Select(l => JsonDocument.Parse(l).RootElement).ToList();
        Assert.That(lines, Has.Count.EqualTo(5));
        Assert.That(lines.Take(4).Select(l => l.GetProperty("type").GetString()), Is.All.EqualTo("catalog"));

        var byName = lines.Take(4).ToDictionary(l => Path.GetFileName(l.GetProperty("source").GetString()!));
        var migrated = byName["unicode.cde"];
        Assert.That(migrated.GetProperty("source").GetString(), Is.EqualTo(unicode));
        Assert.That(migrated.GetProperty("target").GetString(), Is.EqualTo(InDir("unicode.cdex")));
        Assert.That(migrated.GetProperty("outcome").GetString(), Is.EqualTo("migrated"));
        Assert.That(migrated.GetProperty("entries").GetInt32(), Is.EqualTo(10));
        Assert.That(migrated.GetProperty("sourceBytes").GetInt64(), Is.EqualTo(new FileInfo(unicode + ".migrated").Length));
        Assert.That(migrated.GetProperty("targetBytes").GetInt64(), Is.EqualTo(new FileInfo(InDir("unicode.cdex")).Length));
        Assert.That(migrated.TryGetProperty("message", out _), Is.False, "a null message is left out");

        Assert.That(byName["hashed.cde"].GetProperty("outcome").GetString(), Is.EqualTo("migrated"));
        Assert.That(hashed + ".migrated", Does.Exist);

        var skipped = byName["unc.cde"];
        Assert.That(skipped.GetProperty("outcome").GetString(), Is.EqualTo("skipped"));
        Assert.That(skipped.GetProperty("message").GetString(), Is.EqualTo("unc.cdex already exists"));
        Assert.That(skipped.TryGetProperty("targetBytes", out _), Is.False);

        var failed = byName["bad.cde"];
        Assert.That(failed.GetProperty("source").GetString(), Is.EqualTo(bad));
        Assert.That(failed.GetProperty("outcome").GetString(), Is.EqualTo("failed"));
        Assert.That(failed.GetProperty("message").GetString(), Is.Not.Empty);
        Assert.That(failed.GetProperty("entries").GetInt32(), Is.EqualTo(0));

        var summary = lines[4];
        Assert.That(summary.GetProperty("type").GetString(), Is.EqualTo("summary"));
        Assert.That(summary.GetProperty("dryRun").GetBoolean(), Is.False);
        Assert.That(summary.GetProperty("total").GetInt32(), Is.EqualTo(4));
        Assert.That(summary.GetProperty("migrated").GetInt32(), Is.EqualTo(2));
        Assert.That(summary.GetProperty("migratedNotRenamed").GetInt32(), Is.EqualTo(0));
        Assert.That(summary.GetProperty("wouldMigrate").GetInt32(), Is.EqualTo(0));
        Assert.That(summary.GetProperty("skipped").GetInt32(), Is.EqualTo(1));
        Assert.That(summary.GetProperty("failed").GetInt32(), Is.EqualTo(1));
    }

    [Test]
    public void Json_with_nothing_to_migrate_prints_only_a_summary()
    {
        var run = RunCli("--json", Dir);

        Assert.That(run.Exit, Is.EqualTo(Cli.ExitOk));
        Assert.That(run.Lines, Has.Length.EqualTo(1));
        var summary = JsonDocument.Parse(run.Lines[0]).RootElement;
        Assert.That(summary.GetProperty("type").GetString(), Is.EqualTo("summary"));
        Assert.That(summary.GetProperty("total").GetInt32(), Is.EqualTo(0));
    }

    [Test]
    public void Json_dry_run_reports_would_migrate_and_writes_nothing()
    {
        CopyFixture("unicode");
        var before = Snapshot();

        var run = RunCli("--json", "--dry-run", Dir);

        Assert.That(run.Exit, Is.EqualTo(Cli.ExitOk));
        Assert.That(Snapshot(), Is.EqualTo(before));
        var lines = run.Lines.Select(l => JsonDocument.Parse(l).RootElement).ToList();
        Assert.That(lines, Has.Count.EqualTo(2));
        Assert.That(lines[0].GetProperty("outcome").GetString(), Is.EqualTo("would-migrate"));
        Assert.That(lines[0].GetProperty("entries").GetInt32(), Is.EqualTo(10));
        Assert.That(lines[0].TryGetProperty("targetBytes", out _), Is.False);
        Assert.That(lines[1].GetProperty("dryRun").GetBoolean(), Is.True);
        Assert.That(lines[1].GetProperty("wouldMigrate").GetInt32(), Is.EqualTo(1));
    }

    [Test]
    public void Json_reports_a_missing_path_as_an_error_line_and_exits_2()
    {
        var run = RunCli("--json", InDir("missing.cde"));

        Assert.That(run.Exit, Is.EqualTo(Cli.ExitUsage));
        Assert.That(run.Err, Is.Empty);
        var error = JsonDocument.Parse(run.Lines.Single()).RootElement;
        Assert.That(error.GetProperty("type").GetString(), Is.EqualTo("error"));
        Assert.That(error.GetProperty("message").GetString(), Does.Contain("Not found"));
    }

    [Test]
    public void The_real_process_returns_the_exit_code()
    {
        var program = Path.Combine(AppContext.BaseDirectory, "cde-migrate.dll");
        Assert.That(program, Does.Exist);
        CopyFixture("unicode");

        Assert.That(StartProcess(program, InDir("unicode.cde")), Is.EqualTo(0));
        Assert.That(File.Exists(InDir("unicode.cdex")), Is.True);

        Assert.That(StartProcess(program, BadCde()), Is.EqualTo(1));
        Assert.That(StartProcess(program, InDir("missing.cde")), Is.EqualTo(2));
    }

    private static int StartProcess(string program, string argument)
    {
        var info = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true };
        info.ArgumentList.Add(program);
        info.ArgumentList.Add(argument);
        using var process = Process.Start(info)!;
        process.StandardOutput.ReadToEnd();
        process.StandardError.ReadToEnd();
        process.WaitForExit();
        return process.ExitCode;
    }
}
