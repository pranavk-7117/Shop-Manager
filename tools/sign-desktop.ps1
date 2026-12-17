param(
    [Parameter(Mandatory=$true)][string]$Version,
    [Parameter(Mandatory=$true)][string]$Notes
)
$ErrorActionPreference='Stop'
if ($Version -cnotmatch '^\d{8}r[1-9]\d{0,5}$' -or $Notes.Length -gt 2000) { throw 'Use YYYYMMDDrN and short release notes.' }
$root=Split-Path -Parent $PSScriptRoot
$folder=Join-Path $root 'artifacts'
$params=New-Object System.Security.Cryptography.CspParameters(24)
$params.KeyContainerName='GarmentManager.Publisher.v1'
$params.Flags=[Security.Cryptography.CspProviderFlags]::UseExistingKey
$key=New-Object System.Security.Cryptography.RSACryptoServiceProvider($params)
try {
    if($key.ToXmlString($false) -cne ([IO.File]::ReadAllText((Join-Path $PSScriptRoot 'update-public.xml'))).Trim()){ throw 'Wrong publisher key.' }
    foreach($arch in @('x64','x86')){
        $zip=Join-Path $folder "GarmentManager-Windows7-$arch-v$Version.zip"
        $sha=(Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash
        $payload=[Text.Encoding]::UTF8.GetBytes("$Version`n$arch`n$sha`n$Notes")
        $sig=$key.SignData($payload,'SHA256')
        $notice=[Convert]::ToBase64String($payload)+'.'+[Convert]::ToBase64String($sig)
        $path=Join-Path $folder "latest-$arch.sig"
        [IO.File]::WriteAllText($path,$notice,[Text.Encoding]::ASCII)
        Write-Output "$path  $sha"
    }
} finally { $key.Dispose() }
