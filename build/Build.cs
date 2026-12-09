using System;
using JetBrains.Annotations;
using Microsoft.Build.Evaluation;
using Microsoft.Build.Locator;
using Fallout.Common;
using Fallout.Common.CI;
using Fallout.Common.Git;
using Fallout.Common.IO;
using Fallout.Common.ProjectModel;
using Fallout.Common.Tooling;
using Fallout.Common.Tools.DotNet;
using Fallout.Common.Utilities.Collections;
using Serilog;
using static Fallout.Common.Tools.DotNet.DotNetTasks;
// ReSharper disable AllUnderscoreLocalParameterName

[ShutdownDotNetAfterServerBuild]
class Build : FalloutBuild
{
    public Build()
    {
        var msBuildExtensionPath = Environment.GetEnvironmentVariable("MSBuildExtensionsPath");
        var msBuildExePath = Environment.GetEnvironmentVariable("MSBUILD_EXE_PATH");
        var msBuildSdkPath = Environment.GetEnvironmentVariable("MSBuildSDKsPath");

        MSBuildLocator.RegisterDefaults();
        TriggerAssemblyResolution();

        Environment.SetEnvironmentVariable("MSBuildExtensionsPath", msBuildExtensionPath);
        Environment.SetEnvironmentVariable("MSBUILD_EXE_PATH", msBuildExePath);
        Environment.SetEnvironmentVariable("MSBuildSDKsPath", msBuildSdkPath);
    }

    static void TriggerAssemblyResolution() => _ = new ProjectCollection();

    public static int Main() => Execute<Build>(x => x.Compile);

    [Parameter("Configuration to build - Default is 'Debug' (local) or 'Release' (server)")]
    readonly Configuration Configuration = IsLocalBuild ? Configuration.Debug : Configuration.Release;

    [Solution] readonly Solution Solution;
    [GitRepository] readonly GitRepository GitRepository;

    AbsolutePath SourceDirectory => RootDirectory / "src";

    AbsolutePath OutputDirectory => RootDirectory / "output";

    AbsolutePath TestsDirectory => RootDirectory / "tests";

    AbsolutePath ArtifactsDirectory => RootDirectory / "artifacts";

    [Parameter("Runtime identifier to publish for - Default is 'win-x64'. 'linux-x64' skips cdewin, which is a Windows Forms app. Used by the release workflow.")]
    readonly string Runtime = "win-x64";

    bool IsWindowsRuntime => Runtime.StartsWith("win", StringComparison.OrdinalIgnoreCase);


    [UsedImplicitly]
    Target Clean => _ => _
        .Before(Restore)
        .Executes(() =>
        {
            SourceDirectory.GlobDirectories("**/bin", "**/obj").ForEach(x => x.DeleteDirectory());
            OutputDirectory.CreateOrCleanDirectory();
        });

    Target Restore => _ => _
        .Executes(() =>
        {
            DotNetRestore(s => s
                .SetProjectFile(Solution));
        });

    Target Pack => _ => _
        .After(Compile, Test)
        .DependsOn(Test)
        .Produces(ArtifactsDirectory / "*.*")
        .Executes(() =>
        {
            ArtifactsDirectory.CreateOrCleanDirectory();
            DotNetPack(s => s
                .SetProject(Solution)
                .SetOutputDirectory(ArtifactsDirectory)
                .EnableIncludeSymbols()
                .SetConfiguration(Configuration)
                .EnableNoRestore()
                .EnableNoBuild()
            );
        });

    [Parameter("Publish cde and cdewin self-contained (bundle the .NET runtime) - Default is false. Used by the release workflow.")]
    readonly bool SelfContained;

    [UsedImplicitly]
    Target Publish => _ => _
        //.DependsOn(Pack)
        .Executes(() => PublishApps(Configuration, SelfContained));

    [UsedImplicitly]
    Target PublishRelease => _ => _
        .Description("Publish in Release configuration (always); pass --self-contained to bundle the runtime in cde and cdewin")
        .Executes(() => PublishApps(Configuration.Release, SelfContained));

    AbsolutePath TauriDirectory => SourceDirectory / "cde-tauri";

    // Builds the Tauri desktop app for the host platform, the same steps release.yml runs, and stages
    // cde-tauri and its cdeApi sidecar in artifacts/cde-tauri. Not part of PublishRelease: it needs
    // Node, pnpm and Rust, and it is slow. The version stays the one in source (the release workflow
    // stamps it from the tag), and --runtime does not apply: Tauri builds for the machine it runs on.
    [UsedImplicitly]
    Target PublishTauri => _ => _
        .Description("Build the Tauri desktop app (needs Node, pnpm, Rust) into artifacts/cde-tauri")
        .Executes(() =>
        {
            var pnpm = ToolResolver.GetPathTool("pnpm");
            // pnpm, tauri and vite write normal progress to stderr, which Fallout logs as ERR by default.
            // Log it as info (or warning for vite's "(!)" lines). A non-zero exit code still fails the build.
            void Pnpm(string arguments) => pnpm(
                arguments,
                TauriDirectory,
                logger: (_, text) =>
                {
                    if (text.StartsWith("(!)"))
                        Log.Warning(text);
                    else
                        Log.Information(text);
                });

            Pnpm("install --frozen-lockfile");
            Pnpm("bundle-sidecar");
            Pnpm("tauri build --no-bundle");

            var exe = OperatingSystem.IsWindows() ? ".exe" : "";
            var releaseDirectory = TauriDirectory / "src-tauri" / "target" / "release";
            var destination = ArtifactsDirectory / "cde-tauri";
            destination.CreateOrCleanDirectory();
            foreach (var name in new[] { "cde-tauri", "cdeApi" })
                (releaseDirectory / (name + exe)).Copy(destination / (name + exe));
        });

    // The one place the publish settings live, so the CI build, a local publish and the release
    // workflow cannot drift apart.
    void PublishApps(Configuration configuration, bool selfContained)
    {
        PublishApp("src/cde/cde.csproj", "cde", configuration, selfContained);

        // cdewin is Windows Forms, so only a Windows runtime publishes it.
        if (IsWindowsRuntime)
            PublishApp("src/cdewin/cdewin.csproj", "cdewin", configuration, selfContained);

        // cdeApi ships as a self-contained single-file binary so the Tauri frontend can bundle it
        // as a sidecar on machines without the .NET runtime installed.
        PublishApp("src/cdeApi/cdeApi.csproj", "cdeApi", configuration, selfContained: true);

        // cde-migrate (issue #234) converts legacy .cde catalogs. It ships beside cde, which launches it for
        // `cde migrate`, and as its own release asset. Self-contained, so the asset runs without the .NET runtime.
        PublishApp("src/cdeMigrate/cdeMigrate.csproj", "cde-migrate", configuration, selfContained: true);
    }

    void PublishApp(string project, string name, Configuration configuration, bool selfContained)
    {
        DotNetPublish(s => s
            .SetProject(project)
            .SetConfiguration(configuration)
            .SetOutput($"{ArtifactsDirectory}/{name}")
            .SetRuntime(Runtime)
            .EnablePublishSingleFile()
            .SetSelfContained(selfContained)
        );
    }

    Target Compile => _ => _
        .DependsOn(Restore)
        .Executes(() =>
        {
            DotNetBuild(s => s
                .SetProjectFile(Solution)
                .SetConfiguration(Configuration)
                .EnableNoRestore());
        });

    [UsedImplicitly]
    Target CompileRelease => _ => _
        .Description("Build in Release configuration (always)")
        .DependsOn(Restore)
        .Executes(() =>
        {
            DotNetBuild(s => s
                .SetProjectFile(Solution)
                .SetConfiguration(Configuration.Release)
                .EnableNoRestore());
        });

    Target Test => _ => _
        .DependsOn(Compile)
        .Executes(() =>
        {
            DotNetTest(s => s
                .SetProjectFile(Solution)
                .SetConfiguration(Configuration)
                .EnableNoRestore()
                .EnableNoBuild());
        });
}