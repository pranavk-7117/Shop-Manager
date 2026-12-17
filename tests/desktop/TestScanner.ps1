param([ValidateSet('x86','x64')][string]$Platform='x86')
$ErrorActionPreference='Stop'
Set-Location (Resolve-Path (Join-Path $PSScriptRoot '../..'))
if (!(Test-Path .task-temp)) { New-Item -ItemType Directory .task-temp | Out-Null }
$env:TEMP=$env:TMP=(Resolve-Path .task-temp).Path
$target=(Resolve-Path tests/desktop/Scanner.targets).Path
$out=Join-Path $env:TEMP ('scanner-'+[guid]::NewGuid().ToString('N'))
& 'C:\Windows\Microsoft.NET\Framework\v4.0.30319\MSBuild.exe' desktop/GarmentManager/GarmentManager.Desktop.csproj /p:Configuration=Release /p:Platform=$Platform "/p:CustomAfterMicrosoftCommonTargets=$target" "/p:OutputPath=$out\bin" "/p:IntermediateOutputPath=..\..\.task-temp\$(Split-Path -Leaf $out)\obj\" /p:DefineConstants=GARMENT_MANAGER_TEST /p:OutputType=Exe /p:StartupObject=GarmentManager.MainWindow /verbosity:quiet
if($LASTEXITCODE){throw 'test compilation failed'}
& "$out\bin\GarmentManager.exe"
if($LASTEXITCODE){throw 'Scanner and recovery test failed'}
Write-Output "Verified test executable: $out\bin\GarmentManager.exe"
exit 0
