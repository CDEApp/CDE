using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using cde.CommandLine;

namespace cde;

/// <summary>
/// <c>cde migrate</c> runs the frozen <c>cde-migrate</c> tool (issue #234) from the folder of the running <c>cde</c>.
/// The tool inherits the console, so its output streams as it is written, and its exit code is ours.
/// </summary>
public static class MigrateLauncher
{
    public static string ToolFileName => OperatingSystem.IsWindows() ? "cde-migrate.exe" : "cde-migrate";

    public static string ToolPath(string baseDirectory) => Path.Combine(baseDirectory, ToolFileName);

    public static IReadOnlyList<string> ArgumentsFor(MigrateOptions options)
    {
        var args = new List<string>();
        if (!string.IsNullOrWhiteSpace(options.Path)) args.Add(options.Path);
        if (options.DryRun) args.Add("--dry-run");
        if (options.Json) args.Add("--json");
        return args;
    }

    /// <returns>The tool's exit code, or 1 when it is missing or cannot start.</returns>
    public static int Run(string toolPath, IEnumerable<string> args, TextWriter stderr)
    {
        if (!File.Exists(toolPath))
        {
            stderr.WriteLine($"cde-migrate was not found at {toolPath}. It converts legacy .cde catalogs. " +
                             "Download it from https://github.com/CDEApp/CDE/releases and put it in the same folder as cde.");
            return 1;
        }

        var start = new ProcessStartInfo(toolPath) { UseShellExecute = false };
        foreach (var arg in args) start.ArgumentList.Add(arg);

        try
        {
            using var process = Process.Start(start);
            process!.WaitForExit();
            return process.ExitCode;
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException)
        {
            stderr.WriteLine($"Could not run {toolPath}: {ex.Message}");
            return 1;
        }
    }
}
