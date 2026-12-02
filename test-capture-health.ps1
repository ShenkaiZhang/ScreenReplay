param([Parameter(Mandatory=$true)][string]$TestDataDirectory,[string]$ObsArchive)
$ErrorActionPreference='Stop'
$TestDataDirectory=[IO.Path]::GetFullPath($TestDataDirectory)
if($TestDataDirectory.TrimEnd('\') -ieq (Join-Path $env:LOCALAPPDATA 'ScreenReplayCommunity')){throw 'Use an isolated test directory, not the normal application data directory.'}
if(Test-Path -LiteralPath (Join-Path $TestDataDirectory 'settings.json')){throw 'Use a fresh test directory to avoid touching existing preferences.'}
$output=Join-Path $PSScriptRoot '.build'
& (Join-Path $PSScriptRoot 'build.ps1') -OutputDirectory $output
New-Item -ItemType Directory -Path $TestDataDirectory -Force | Out-Null
if($ObsArchive){Copy-Item -LiteralPath $ObsArchive -Destination (Join-Path $TestDataDirectory 'OBS-Studio-33.0.3-Windows-x64.zip')}
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$target=Join-Path $output 'CaptureHealthIntegration.exe'
& $compiler /nologo /target:winexe /platform:x64 /codepage:65001 "/out:$target" "/r:$output\ScreenReplay.exe" /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll (Join-Path $PSScriptRoot 'tests\CaptureHealthIntegration.cs')
if($LASTEXITCODE -ne 0){throw 'Capture integration test compilation failed'}
# Explicit opt-in: shows a test window and records the desktop and audio locally.
$process=Start-Process -FilePath $target -ArgumentList ('"'+$TestDataDirectory+'"') -WindowStyle Hidden -PassThru -Wait
if($process.ExitCode -ne 0){throw "Capture integration test failed. Inspect result.json in the test directory."}
Write-Output "Capture integration passed: $TestDataDirectory"
