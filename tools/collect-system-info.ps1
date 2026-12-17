param([Parameter(Mandatory=$true)][string]$Report, [switch]$Append)

# Use the Windows PowerShell 2 WMI cmdlet available on Windows 7.
$ErrorActionPreference = 'Stop'
$lines = New-Object 'System.Collections.Generic.List[string]'
$lines.Add('Garment Manager - local system diagnostics')
$lines.Add('Collected ' + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'))
$lines.Add('Process architecture = ' + $env:PROCESSOR_ARCHITECTURE)
$lines.Add('Native architecture override = ' + $env:PROCESSOR_ARCHITEW6432)
$result = 0
function Add-DeviceReport {
    param([string]$Class, [string[]]$Fields)
    $lines.Add('[' + $Class + ']')
    try {
        $devices = @(Get-WmiObject -Class $Class -Property $Fields -ErrorAction Stop)
        if ($devices.Count -eq 0) {
            $lines.Add('No records returned')
            if ($Class -ne 'Win32_Printer') { $script:result = 3 }
        }
        foreach ($device in $devices) {
            foreach ($field in $Fields) {
                $lines.Add($field + ' = ' + ([string]$device.$field -replace '[\r\n]', ' '))
            }
            if ($Class -eq 'Win32_OperatingSystem') {
                $script:osVersion = [string]$device.Version
                $script:servicePack = $device.ServicePackMajorVersion
            }
            $lines.Add('')
        }
    } catch {
        $lines.Add('Unavailable - ' + $_.Exception.GetType().Name)
        $script:result = 3
    }
}
Add-DeviceReport Win32_OperatingSystem Caption,Version,BuildNumber,ServicePackMajorVersion,OSArchitecture
Add-DeviceReport Win32_Processor Name,NumberOfCores,NumberOfLogicalProcessors,MaxClockSpeed
Add-DeviceReport Win32_ComputerSystem TotalPhysicalMemory
Add-DeviceReport Win32_LogicalDisk DeviceID,FileSystem,FreeSpace,Size
Add-DeviceReport Win32_Printer Name,DriverName,PortName,Default,WorkOffline
$lines.Add('[.NET Framework v4 Full]')
$found = $false
foreach ($prefix in @('HKLM:\SOFTWARE', 'HKLM:\SOFTWARE\Wow6432Node')) {
    $key = $prefix + '\Microsoft\NET Framework Setup\NDP\v4\Full'
    try {
        $runtime = Get-ItemProperty -LiteralPath $key -ErrorAction Stop
        $lines.Add($prefix + ' Version = ' + $runtime.Version + ' Release = ' + $runtime.Release)
        $found = $true
    } catch { $lines.Add($prefix + ' unavailable') }
}
if (-not $found -or -not $osVersion -or $null -eq $servicePack) { $result = 3 }
if ($osVersion -match '^6\.1\.' -and $null -ne $servicePack -and [int]$servicePack -lt 1) {
    $lines.Add('STOP - Windows 7 requires Service Pack 1.')
    $result = 2
}
if ($result -eq 3) { $lines.Add('REVIEW - Some system details could not be collected.') }
$writer = New-Object System.IO.StreamWriter($Report, [bool]$Append, [Text.Encoding]::UTF8)
try { foreach ($line in $lines) { $writer.WriteLine($line) } } finally { $writer.Close() }
exit $result
