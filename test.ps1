param([string]$OutputDirectory = (Join-Path $PSScriptRoot '.build'))
$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot 'build.ps1') -OutputDirectory $OutputDirectory
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$target = Join-Path $OutputDirectory 'CoreTests.exe'
& $compiler /nologo /target:exe /platform:x64 /codepage:65001 "/out:$target" "/r:$OutputDirectory\ScreenReplay.exe" /r:System.Windows.Forms.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll (Join-Path $PSScriptRoot 'tests\CoreTests.cs')
if ($LASTEXITCODE -ne 0) { throw 'Test compilation failed' }
& $target
if ($LASTEXITCODE -ne 0) { throw 'Core tests failed' }
$audioTarget = Join-Path $OutputDirectory 'AudioRoutingTests.exe'
& $compiler /nologo /target:exe /platform:x64 /codepage:65001 "/out:$audioTarget" "/r:$OutputDirectory\ScreenReplay.exe" (Join-Path $PSScriptRoot 'tests\AudioRoutingTests.cs')
if ($LASTEXITCODE -ne 0) { throw 'Audio routing test compilation failed' }
& $audioTarget
if ($LASTEXITCODE -ne 0) { throw 'Audio routing tests failed' }
$captureTarget = Join-Path $OutputDirectory 'CaptureHealthTests.exe'
& $compiler /nologo /target:exe /platform:x64 /codepage:65001 "/out:$captureTarget" "/r:$OutputDirectory\ScreenReplay.exe" /r:System.Core.dll (Join-Path $PSScriptRoot 'tests\CaptureHealthTests.cs')
if ($LASTEXITCODE -ne 0) { throw 'Capture health test compilation failed' }
& $captureTarget
if ($LASTEXITCODE -ne 0) { throw 'Capture health tests failed' }
