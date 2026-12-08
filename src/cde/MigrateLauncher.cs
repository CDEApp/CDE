using System;
using System.Collections.Generic;
using System.IO;
using cde.CommandLine;

namespace cde;

public static class MigrateLauncher
{
    public static string ToolFileName => throw new NotImplementedException();

    public static string ToolPath(string baseDirectory) => throw new NotImplementedException();

    public static IReadOnlyList<string> ArgumentsFor(MigrateOptions options) => throw new NotImplementedException();

    public static int Run(string toolPath, IEnumerable<string> args, TextWriter stderr) => throw new NotImplementedException();
}
