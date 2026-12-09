<#
.SYNOPSIS
  Stages the built apps into the release folder layout and zips them.

.DESCRIPTION
  Layout (the folder name is cde-<version>-win-x64):

    cde-<version>-win-x64/
      cde/        cde.exe + cde-migrate.exe + appsettings.json
      cdewin/     cdewin.exe + appsettings.json
      cde-tauri/  cde-tauri.exe + cdeApi.exe (the sidecar)

  cde and cdewin come from the Fallout build's artifacts folder (`./build.ps1 PublishRelease
  --self-contained true`). cde-tauri.exe comes from `pnpm tauri build --no-bundle`; that build also
  copies the sidecar next to it as cdeApi.exe (tauri-build strips the target triple from
  binaries/cdeApi-<triple>.exe), which is the name the app spawns, so it is copied from there as is.

  cde-migrate.exe (issue #234) sits beside cde.exe, because `cde migrate` starts it from cde's own folder. It is
  not in cdewin or cde-tauri. It is also zipped on its own, with a checksum, as
  cde-migrate-<version>-win-x64.zip, a second release asset.

  Everything a publish wrote is copied, subfolders included. Debug symbols (*.pdb) are left out.

  -Phase Stage  copies the files and stops, so the versions can be checked before anything is zipped.
  -Phase Zip    zips the staged folder and writes the .sha256 file.
  -Phase All    does both (default).

.EXAMPLE
  ./.github/scripts/stage-release.ps1 -Version 2.1.0
#>
[CmdletBinding()]
param(
  [Parameter(Mandatory)] [string] $Version,
  [ValidateSet('Stage', 'Zip', 'All')] [string] $Phase = 'All',
  [string] $ArtifactsDir = 'artifacts',
  [string] $TauriReleaseDir = 'src/cde-tauri/src-tauri/target/release',
  [string] $OutDir = 'artifacts/release'
)

$ErrorActionPreference = 'Stop'

# The version rules live in release-version.mjs (tested); ask it, so there is one pattern. It exits
# non-zero, and prints why, for anything that is not X.Y.Z or X.Y.Z-(alpha|beta|rc).N.
$versionModule = Join-Path $PSScriptRoot '../../src/cde-tauri/scripts/release-version.mjs'
& node $versionModule tag-kind --tag $Version | Out-Null
if ($LASTEXITCODE -ne 0) {
  throw "Version '$Version' is not MAJOR.MINOR.PATCH or MAJOR.MINOR.PATCH-(alpha|beta|rc).N (no 'v' prefix)."
}

$name = "cde-$Version-win-x64"
$stage = Join-Path $OutDir $name
$zip = Join-Path $OutDir "$name.zip"
$sha = "$zip.sha256"
$migrateName = "cde-migrate-$Version-win-x64"
$migrateStage = Join-Path $OutDir $migrateName
$migrateZip = Join-Path $OutDir "$migrateName.zip"
$migrateExe = Join-Path $ArtifactsDir 'cde-migrate/cde-migrate.exe'

function Copy-Required([string] $From, [string] $ToDir) {
  if (-not (Test-Path -LiteralPath $From -PathType Leaf)) { throw "Missing build output: $From" }
  New-Item -ItemType Directory -Force $ToDir | Out-Null
  Copy-Item -LiteralPath $From -Destination $ToDir
}

if ($Phase -in 'Stage', 'All') {
  if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
  New-Item -ItemType Directory -Force $stage | Out-Null

  foreach ($app in 'cde', 'cdewin') {
    $src = Join-Path $ArtifactsDir $app
    $exe = Join-Path $src "$app.exe"
    if (-not (Test-Path -LiteralPath $exe)) { throw "Missing build output: $exe" }
    $dest = Join-Path $stage $app
    New-Item -ItemType Directory -Force $dest | Out-Null
    # Everything the publish wrote, subfolders included, except debug symbols.
    $srcFull = (Resolve-Path -LiteralPath $src).Path
    Get-ChildItem -LiteralPath $src -File -Recurse | Where-Object { $_.Extension -ne '.pdb' } |
      ForEach-Object {
        $relative = [IO.Path]::GetRelativePath($srcFull, $_.FullName)
        $target = Join-Path $dest $relative
        New-Item -ItemType Directory -Force (Split-Path $target -Parent) | Out-Null
        Copy-Item -LiteralPath $_.FullName -Destination $target
      }
  }

  $tauriDest = Join-Path $stage 'cde-tauri'
  Copy-Required (Join-Path $TauriReleaseDir 'cde-tauri.exe') $tauriDest
  Copy-Required (Join-Path $TauriReleaseDir 'cdeApi.exe') $tauriDest

  # Beside cde.exe, and again in a folder of its own for the standalone asset.
  Copy-Required $migrateExe (Join-Path $stage 'cde')
  if (Test-Path $migrateStage) { Remove-Item -Recurse -Force $migrateStage }
  Copy-Required $migrateExe $migrateStage

  Write-Host "Staged $stage"
  Write-Host "Staged $migrateStage"
}

if ($Phase -in 'Zip', 'All') {
  if (-not (Test-Path $stage)) { throw "Nothing staged at $stage - run with -Phase Stage first." }
  if (Test-Path $zip) { Remove-Item -Force $zip }

  Add-Type -AssemblyName System.IO.Compression.FileSystem
  [System.IO.Compression.ZipFile]::CreateFromDirectory(
    (Resolve-Path $stage).Path, (Join-Path (Resolve-Path $OutDir).Path "$name.zip"),
    [System.IO.Compression.CompressionLevel]::Optimal, $true)

  $hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
  # `sha256sum -c` format: "<hash>  <file name>".
  [IO.File]::WriteAllText((Join-Path (Resolve-Path $OutDir).Path "$name.zip.sha256"), "$hash  $name.zip`n")

  Write-Host "Zipped $zip"
  Write-Host "SHA-256 $hash"

  if (-not (Test-Path $migrateStage)) { throw "Nothing staged at $migrateStage - run with -Phase Stage first." }
  if (Test-Path $migrateZip) { Remove-Item -Force $migrateZip }
  [System.IO.Compression.ZipFile]::CreateFromDirectory(
    (Resolve-Path $migrateStage).Path, (Join-Path (Resolve-Path $OutDir).Path "$migrateName.zip"),
    [System.IO.Compression.CompressionLevel]::Optimal, $true)
  $migrateHash = (Get-FileHash -LiteralPath $migrateZip -Algorithm SHA256).Hash.ToLowerInvariant()
  [IO.File]::WriteAllText((Join-Path (Resolve-Path $OutDir).Path "$migrateName.zip.sha256"), "$migrateHash  $migrateName.zip`n")
  Write-Host "Zipped $migrateZip"
  Write-Host "SHA-256 $migrateHash"

  $archive = [System.IO.Compression.ZipFile]::OpenRead((Resolve-Path $zip).Path)
  try {
    $archive.Entries | Where-Object { $_.Length -gt 0 } |
      ForEach-Object { '{0,14:N0}  {1}' -f $_.Length, $_.FullName } | Write-Host
  }
  finally { $archive.Dispose() }
}
