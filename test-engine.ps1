param([Parameter(Mandatory=$true)][string]$TestDataDirectory,[string]$ObsArchive)
$ErrorActionPreference='Stop'
$output=Join-Path $PSScriptRoot '.build'
& (Join-Path $PSScriptRoot 'build.ps1') -OutputDirectory $output
New-Item -ItemType Directory -Path $TestDataDirectory -Force | Out-Null
if(Test-Path -LiteralPath (Join-Path $TestDataDirectory 'settings.json')){throw 'Use a fresh test data directory to avoid touching existing preferences.'}
if($ObsArchive){Copy-Item -LiteralPath $ObsArchive -Destination (Join-Path $TestDataDirectory 'OBS-Studio-33.0.3-Windows-x64.zip')}
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$target=Join-Path $output 'EngineSmoke.exe'
& $compiler /nologo /target:exe /platform:x64 /codepage:65001 "/out:$target" "/r:$output\ScreenReplay.exe" /r:System.Windows.Forms.dll (Join-Path $PSScriptRoot 'tests\EngineSmoke.cs')
if($LASTEXITCODE -ne 0){throw 'Integration test compilation failed'}
# Explicit opt-in: records the real desktop and audio into the isolated test directory.
& $target $output ([IO.Path]::GetFullPath($TestDataDirectory))
if($LASTEXITCODE -ne 0){throw 'Engine integration test failed'}
