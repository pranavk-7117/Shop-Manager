param(
    [ValidateSet('x86', 'x64')]
    [string[]]$Architecture = @('x86', 'x64'),
    [string]$Version = (Get-Date -Format 'yyyyMMdd-HHmmss')
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$artifactRoot = Join-Path $root 'artifacts'
$sourceRoot = Join-Path $root 'desktop\GarmentManager\bin'
New-Item -ItemType Directory -Path $artifactRoot -Force | Out-Null

foreach ($arch in $Architecture) {
    $source = Join-Path $sourceRoot ($arch + '\Release')
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
    $helper = Join-Path $source 'GMUpdate.exe'
    & $compiler /nologo /target:winexe "/platform:$arch" "/out:$helper" "/resource:$PSScriptRoot\update-public.xml,Publisher.xml" /r:System.IO.Compression.dll "$PSScriptRoot\UpdateRunner.cs" "$root\desktop\GarmentManager\UpdateRelease.cs"
    if ($LASTEXITCODE) { throw 'Update helper failed to compile' }
    $required = @('GMUpdate.exe', 'GarmentManager.exe', 'System.Data.SQLite.dll', 'e_sqlite3.dll')
    foreach ($name in $required) {
        if (-not (Test-Path -LiteralPath (Join-Path $source $name) -PathType Leaf)) {
            throw "Missing $name in $source. Build the Release solution for $arch first."
        }
    }

    $packageName = 'GarmentManager-Windows7-' + $arch + '-v' + $Version
    $stage = Join-Path $artifactRoot $packageName
    $archive = Join-Path $artifactRoot ($packageName + '.zip')
    if (Test-Path -LiteralPath $stage) { throw "Package staging folder already exists: $stage" }
    if (Test-Path -LiteralPath $archive) { throw "Package archive already exists: $archive" }

    New-Item -ItemType Directory -Path $stage | Out-Null
    foreach ($name in $required) {
        Copy-Item -LiteralPath (Join-Path $source $name) -Destination $stage
    }
    @("Version=$Version", "Architecture=$arch") | Set-Content -LiteralPath (Join-Path $stage 'release-manifest.txt') -Encoding ASCII
    $packageTools = Join-Path $stage 'tools'
    New-Item -ItemType Directory -Path $packageTools | Out-Null
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'prepare-shop-data-folder.cmd') -Destination $packageTools
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'collect-system-info.cmd') -Destination $packageTools
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'collect-system-info.ps1') -Destination $packageTools
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'install-update-garment-manager.cmd') -Destination $packageTools
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'install-update-garment-manager.ps1') -Destination $packageTools
    $readme = @"
Garment Manager $Version - Windows desktop ($arch)

This is a Windows desktop release package, not a claim of Windows 7 certification.
Target: Windows 7 SP1 with .NET Framework 4.8 and the matching $arch architecture.

First installation:
1. Run tools\collect-system-info.cmd on the shop PC and retain its report.
2. Extract this zip, then right-click tools\install-update-garment-manager.cmd and run as administrator. It installs the matching architecture under Program Files. Alternatively, pass -InstallDirectory for a chosen application folder.
3. Run tools\prepare-shop-data-folder.cmd as administrator, then add only shop accounts to the GarmentManagerUsers Windows group. Do not grant access to Everyone.
4. Start GarmentManager.exe; first use is local and asks an administrator to create the first app account.
5. An application administrator can create verified database backups and restore them from the home screen.

Updating:
1. Close Garment Manager and create a verified application database backup. Copy that backup to a separate device.
2. Extract the new release zip, then run its tools\install-update-garment-manager.cmd as administrator. Confirm the backup when prompted.
3. The helper checks architecture, keeps previous program files in a rollback-* folder, and updates binaries only. It does not modify C:\ProgramData\GarmentManager.

Rollback:
1. Restore the database backup that matches the older release using Garment Manager's restore screen.
2. Run the helper from that older extracted package with -RollbackDirectory pointing to the selected rollback-* folder inside the install directory, and confirm the matching database restore.

The SQLite database and logs are stored under C:\ProgramData\GarmentManager. Keep backups on a separate device too.
Cloud synchronization requires a configured hosted HTTPS API. Billing remains local when the API is unavailable.

Not included: Android APK, backend hosting, cloud database, secrets, printer drivers, scanner drivers, or business data.
Physical Windows 7, scanner and TSC TE244 tests are still required before shop use.
"@
    Set-Content -LiteralPath (Join-Path $stage 'README.txt') -Value $readme -Encoding UTF8
    Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $archive -CompressionLevel Optimal
    Write-Output $archive
}
