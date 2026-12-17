# Synthetic WMI responses test decisions only.
$ErrorActionPreference = 'Stop'
$collector = (Resolve-Path (Join-Path $PSScriptRoot '..\..\tools\collect-system-info.ps1')).Path
function Get-WmiObject {
    param($Class, $Property, $ErrorAction)
    if ($Class -eq 'Win32_OperatingSystem') {
        return New-Object PSObject -Property @{
            Caption = 'Simulated Windows 7'
            Version = '6.1.7601'
            ServicePackMajorVersion = $sp
        }
    }
    if ($Class -eq 'Win32_Printer' -and $missingPrinter) { throw 'WMI unavailable' }
    return New-Object PSObject -Property @{ Name = 'Sample device' }
}
function Get-ItemProperty {
    param($LiteralPath, $ErrorAction)
    return New-Object PSObject -Property @{ Version = '4.8'; Release = 528049 }
}
foreach ($expected in 2,0,3) {
    $sp = [int]($expected -ne 2)
    $missingPrinter = $expected -eq 3
    $file = [IO.Path]::GetTempFileName()
    try {
        [IO.File]::WriteAllText($file, 'Existing report header' + [Environment]::NewLine)
        & $collector -Report $file -Append
        if ($LASTEXITCODE -ne $expected) { throw "Expected $expected but got $LASTEXITCODE" }
        $report = [IO.File]::ReadAllText($file)
        if (-not $report.StartsWith('Existing report header') -or !$report.Contains('Simulated Windows 7')) { throw 'Report append failed' }
        if (($expected -eq 2) -ne $report.Contains('STOP - Windows 7')) { throw 'Wrong service pack result' }
        if (($expected -eq 3) -ne $report.Contains('REVIEW -')) { throw 'Wrong review result' }
        Write-Output "PASS simulated SP=$sp missingPrinter=$missingPrinter"
    } finally { [IO.File]::Delete($file) }
}
exit 0

