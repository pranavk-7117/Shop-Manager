param(
    [string]$InstallDirectory = "",
    [string]$RollbackDirectory = "",
    [switch]$DatabaseBackupConfirmed,
    [switch]$DatabaseRestoredToMatchVersion
)

$ErrorActionPreference = 'Stop'

function Test-PathWithin {
    param([string]$Path, [string]$Parent)
    if ([string]::IsNullOrWhiteSpace($Path) -or [string]::IsNullOrWhiteSpace($Parent)) { return $false }
    $normalizedPath = $Path.TrimEnd('\')
    $normalizedParent = $Parent.TrimEnd('\')
    if ([string]::Equals($normalizedPath, $normalizedParent, [StringComparison]::OrdinalIgnoreCase)) { return $true }
    $prefix = $normalizedParent + '\'
    return $normalizedPath.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)
}

function Read-ReleaseManifest {
    param([string]$ManifestPath)
    if (-not (Test-Path -LiteralPath $ManifestPath -PathType Leaf)) { throw "Release manifest is missing: $ManifestPath" }
    $values = @{}
    foreach ($line in [IO.File]::ReadAllLines($ManifestPath)) {
        if ($line -match '^([A-Za-z]+)=(.*)$') { $values[$matches[1].ToLowerInvariant()] = $matches[2].Trim() }
    }
    if (-not $values.ContainsKey('version') -or -not $values.ContainsKey('architecture')) { throw "Release manifest is invalid: $ManifestPath" }
    if (($values['architecture'] -ne 'x86') -and ($values['architecture'] -ne 'x64')) { throw "Unsupported package architecture in $ManifestPath" }
    return $values
}

function Get-ExecutableArchitecture {
    param([string]$ExecutablePath)
    $stream = $null
    $reader = $null
    try {
        $stream = [IO.File]::OpenRead($ExecutablePath)
        $reader = New-Object IO.BinaryReader($stream)
        if ($reader.ReadUInt16() -ne 0x5a4d) { throw 'The DOS executable header is invalid.' }
        $stream.Position = 0x3c
        $peOffset = $reader.ReadInt32()
        if ($peOffset -lt 64 -or $peOffset -gt ($stream.Length - 6)) { throw 'The PE header offset is invalid.' }
        $stream.Position = $peOffset
        if ($reader.ReadUInt32() -ne 0x00004550) { throw 'The PE signature is invalid.' }
        $machine = $reader.ReadUInt16()
    }
    catch { throw "Cannot read the application architecture from $ExecutablePath. $($_.Exception.Message)" }
    finally {
        if ($reader -ne $null) { $reader.Close() }
        elseif ($stream -ne $null) { $stream.Close() }
    }
    if ($machine -eq 0x014c) { return 'x86' }
    if ($machine -eq 0x8664) { return 'x64' }
    throw ('Unsupported PE machine type 0x{0:x4} in {1}' -f $machine, $ExecutablePath)
}

function Copy-ReleaseFiles {
    param([string]$Source, [string]$Destination, [string[]]$Names)
    foreach ($name in $Names) {
        $sourceFile = Join-Path $Source $name
        if (-not (Test-Path -LiteralPath $sourceFile -PathType Leaf)) { throw "Required release file is missing: $sourceFile" }
        Copy-Item -LiteralPath $sourceFile -Destination (Join-Path $Destination $name) -Force
    }
}

function Confirm-DatabaseBackup {
    if ($DatabaseBackupConfirmed) { return }
    $answer = Read-Host 'Create and verify a database backup in Garment Manager, then store a copy separately. Type BACKUP to continue'
    if ($answer -cne 'BACKUP') { throw 'Update cancelled because a verified, separate database backup was not confirmed.' }
}

function Confirm-DatabaseRestore {
    if ($DatabaseRestoredToMatchVersion) { return }
    $answer = Read-Host 'Restore the database backup that matches this older release in Garment Manager. Type RESTORED to continue'
    if ($answer -cne 'RESTORED') { throw 'Rollback cancelled because a matching database restore was not confirmed.' }
}

$scriptPath = $MyInvocation.MyCommand.Path
$toolsDirectory = Split-Path -Parent $scriptPath
$packageRoot = [IO.Path]::GetFullPath((Split-Path -Parent $toolsDirectory))
if ([string]::IsNullOrWhiteSpace($InstallDirectory)) { $InstallDirectory = Join-Path $env:ProgramFiles 'GarmentManager' }
$target = [IO.Path]::GetFullPath($InstallDirectory)
$targetRoot = [IO.Path]::GetPathRoot($target).TrimEnd('\')
if ([string]::Equals($target.TrimEnd('\'), $targetRoot, [StringComparison]::OrdinalIgnoreCase)) { throw 'The installation directory cannot be a drive root.' }
if (Test-PathWithin $target $packageRoot) { throw 'The installation directory cannot be inside the extracted release package.' }
$commonData = [Environment]::GetFolderPath([Environment+SpecialFolder]::CommonApplicationData)
$windowsDirectory = [Environment]::GetFolderPath([Environment+SpecialFolder]::Windows)
if ((Test-PathWithin $target $commonData) -or (Test-PathWithin $target $windowsDirectory)) { throw 'Install under Program Files or another application folder. Do not install in ProgramData or Windows.' }

$programFilesRoots = @($env:ProgramFiles, [Environment]::GetEnvironmentVariable('ProgramFiles(x86)'))
$requiresElevation = $false
foreach ($programFilesRoot in $programFilesRoots) {
    if (-not [string]::IsNullOrWhiteSpace($programFilesRoot) -and ($target.StartsWith($programFilesRoot.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase) -or [string]::Equals($target, $programFilesRoot, [StringComparison]::OrdinalIgnoreCase))) { $requiresElevation = $true }
}
if ($requiresElevation) {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal -ArgumentList $identity
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Run this installer/update helper as a Windows administrator.' }
}

if (@(Get-Process -Name 'GarmentManager' -ErrorAction SilentlyContinue).Count -gt 0) { throw 'Close Garment Manager on this PC before installing or updating it.' }

$releaseNames = @('GarmentManager.exe', 'System.Data.SQLite.dll', 'e_sqlite3.dll', 'release-manifest.txt')
$rollbackMode = -not [string]::IsNullOrWhiteSpace($RollbackDirectory)
if ($rollbackMode) {
    $rollbackSource = [IO.Path]::GetFullPath($RollbackDirectory)
    if (-not (Test-PathWithin $rollbackSource $target) -or -not [IO.Path]::GetFileName($rollbackSource).StartsWith('rollback-', [StringComparison]::OrdinalIgnoreCase)) { throw 'Rollback directory must be a rollback-* folder inside the selected installation directory.' }
    $rollbackManifest = Read-ReleaseManifest (Join-Path $rollbackSource 'release-manifest.txt')
    if (-not (Test-Path -LiteralPath (Join-Path $target 'GarmentManager.exe') -PathType Leaf)) { throw "No installed Garment Manager executable was found in $target" }
    $installedArchitecture = Get-ExecutableArchitecture (Join-Path $target 'GarmentManager.exe')
    if ($installedArchitecture -ne $rollbackManifest['architecture']) { throw 'Rollback package architecture does not match the installed executable.' }
    Confirm-DatabaseRestore

    $stamp = [DateTime]::Now.ToString('yyyyMMdd-HHmmss-fff')
    $preserveCurrent = Join-Path $target ('rollback-current-' + $stamp)
    $stage = Join-Path $target ('.update-stage-' + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $preserveCurrent | Out-Null
    New-Item -ItemType Directory -Path $stage | Out-Null
    try {
        Copy-ReleaseFiles $target $preserveCurrent $releaseNames
        Copy-ReleaseFiles $rollbackSource $stage $releaseNames
        if ((Get-ExecutableArchitecture (Join-Path $stage 'GarmentManager.exe')) -ne $installedArchitecture) { throw 'Rollback executable architecture did not validate.' }
        Copy-ReleaseFiles $stage $target $releaseNames
    }
    catch {
        try { Copy-ReleaseFiles $preserveCurrent $target $releaseNames }
        catch { throw "Rollback failed and the current binaries could not be restored. Preserve '$preserveCurrent'. $($_.Exception.Message)" }
        throw
    }
    finally {
        if (([IO.Path]::GetFullPath($stage)).StartsWith($target.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase) -and (Test-Path -LiteralPath $stage)) { Remove-Item -LiteralPath $stage -Recurse -Force }
    }
    Write-Output "Rolled back application binaries to $($rollbackManifest['version']). Current binaries are preserved at $preserveCurrent. The database was not changed by this helper."
    exit 0
}

$runner = Join-Path $packageRoot 'GMUpdate.exe'
if (-not (Test-Path -LiteralPath $runner -PathType Leaf)) { throw 'Update helper missing.' }
$packageManifest = Read-ReleaseManifest (Join-Path $packageRoot 'release-manifest.txt')
$sourceExecutable = Join-Path $packageRoot 'GarmentManager.exe'
foreach ($name in $releaseNames) { if (-not (Test-Path -LiteralPath (Join-Path $packageRoot $name) -PathType Leaf)) { throw "The release package is incomplete: $name is missing." } }
if ((Get-ExecutableArchitecture $sourceExecutable) -ne $packageManifest['architecture']) { throw 'Package manifest architecture does not match the executable.' }

$installedExecutable = Join-Path $target 'GarmentManager.exe'
$isUpdate = Test-Path -LiteralPath $installedExecutable -PathType Leaf
$rollback = $null
if ($isUpdate) {
    foreach ($name in @('System.Data.SQLite.dll', 'e_sqlite3.dll')) { if (-not (Test-Path -LiteralPath (Join-Path $target $name) -PathType Leaf)) { throw "Existing installation is incomplete; refusing update: $name is missing." } }
    $installedArchitecture = Get-ExecutableArchitecture $installedExecutable
    if ($installedArchitecture -ne $packageManifest['architecture']) { throw "Architecture mismatch: installed $installedArchitecture, package $($packageManifest['architecture'])." }
    Confirm-DatabaseBackup
}
elseif (Test-Path -LiteralPath $target) {
    foreach ($name in @('GarmentManager.exe', 'System.Data.SQLite.dll', 'e_sqlite3.dll')) { if (Test-Path -LiteralPath (Join-Path $target $name)) { throw "Found a partial Garment Manager installation in $target; inspect it before proceeding." } }
}

if (-not (Test-Path -LiteralPath $target)) { New-Item -ItemType Directory -Path $target | Out-Null }
$stamp = [DateTime]::Now.ToString('yyyyMMdd-HHmmss-fff')
$stage = Join-Path $target ('.update-stage-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage | Out-Null
try {
    Copy-ReleaseFiles $packageRoot $stage $releaseNames
    if ((Get-ExecutableArchitecture (Join-Path $stage 'GarmentManager.exe')) -ne $packageManifest['architecture']) { throw 'Staged executable architecture did not validate.' }
    if ($isUpdate) {
        $rollback = Join-Path $target ('rollback-' + $stamp)
        New-Item -ItemType Directory -Path $rollback | Out-Null
        Copy-ReleaseFiles $target $rollback @('GarmentManager.exe', 'System.Data.SQLite.dll', 'e_sqlite3.dll')
        $oldManifest = Join-Path $target 'release-manifest.txt'
        if (Test-Path -LiteralPath $oldManifest -PathType Leaf) { Copy-Item -LiteralPath $oldManifest -Destination (Join-Path $rollback 'release-manifest.txt') }
        else { Set-Content -LiteralPath (Join-Path $rollback 'release-manifest.txt') -Value @('Version=legacy', ('Architecture=' + $installedArchitecture)) -Encoding ASCII }
    }
    Copy-ReleaseFiles $stage $target $releaseNames
    # The bootstrapper stays installed across automatic upgrades.
    $runnerTarget = Join-Path $target 'GMUpdate.exe'
    if (-not (Test-Path -LiteralPath $runnerTarget)) { [IO.File]::Copy($runner, $runnerTarget, $false) }
}
catch {
    if ($isUpdate -and $rollback -and (Test-Path -LiteralPath $rollback)) {
        try { Copy-ReleaseFiles $rollback $target $releaseNames }
        catch { throw "Update failed and automatic binary recovery also failed. Preserve '$rollback'. $($_.Exception.Message)" }
    }
    elseif (-not $isUpdate) {
        foreach ($name in $releaseNames) { $partial = Join-Path $target $name; if (Test-Path -LiteralPath $partial -PathType Leaf) { Remove-Item -LiteralPath $partial -Force } }
    }
    throw
}
finally {
    if (([IO.Path]::GetFullPath($stage)).StartsWith($target.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase) -and (Test-Path -LiteralPath $stage)) { Remove-Item -LiteralPath $stage -Recurse -Force }
}

if ($isUpdate) { Write-Output "Updated Garment Manager to $($packageManifest['version']). Previous binaries are preserved at $rollback. ProgramData and the database were not changed." }
else { Write-Output "Installed Garment Manager $($packageManifest['version']) to $target. The database has not been created; run tools\prepare-shop-data-folder.cmd as administrator before first use." }
