param([string]$OutputDirectory=(Join-Path $PSScriptRoot 'dist'))
$ErrorActionPreference='Stop'
$version='1.1.2'
& (Join-Path $PSScriptRoot 'build.ps1')
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory)
function Write-Archive([string]$Path,[object[]]$Entries){
    # A whitelist, not a recursive copy of the developer's working directory.
    $stream=[IO.File]::Open($Path,[IO.FileMode]::Create)
    $zip=New-Object IO.Compression.ZipArchive($stream,[IO.Compression.ZipArchiveMode]::Create)
    try{foreach($entry in $Entries){[IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$entry.Source,$entry.Name,[IO.Compression.CompressionLevel]::Optimal) | Out-Null}}finally{$zip.Dispose();$stream.Dispose()}
}
$binaryEntries=@()
foreach($file in @('ScreenReplay.exe','ScreenReplay.exe.config','app.ico')){$binaryEntries+=@{Source=(Join-Path $PSScriptRoot ".build\$file");Name="ScreenReplay/$file"}}
foreach($file in @('README.md','QUICKSTART.txt','LICENSE','THIRD-PARTY-NOTICES.md')){$binaryEntries+=@{Source=(Join-Path $PSScriptRoot $file);Name="ScreenReplay/$file"}}
foreach($file in Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'docs') -File){$binaryEntries+=@{Source=$file.FullName;Name="ScreenReplay/docs/$($file.Name)"}}
Write-Archive (Join-Path $OutputDirectory "ScreenReplay-$version-win-x64.zip") $binaryEntries
$sourceEntries=@()
foreach($file in @('README.md','QUICKSTART.txt','LICENSE','THIRD-PARTY-NOTICES.md','CHANGELOG.md','.gitignore','.gitattributes','app.ico','app.manifest','ScreenReplay.exe.config','build.ps1','test.ps1','test-engine.ps1','test-capture-health.ps1','package.ps1')){$sourceEntries+=@{Source=(Join-Path $PSScriptRoot $file);Name="ScreenReplay/$file"}}
foreach($directory in @('src','tests','docs','.github')){foreach($file in Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot $directory) -File -Recurse){$relative=$file.FullName.Substring($PSScriptRoot.Length+1).Replace('\','/');$sourceEntries+=@{Source=$file.FullName;Name="ScreenReplay/$relative"}}}
Write-Archive (Join-Path $OutputDirectory "ScreenReplay-$version-source.zip") $sourceEntries
$checksums=foreach($name in @("ScreenReplay-$version-win-x64.zip","ScreenReplay-$version-source.zip")){"$((Get-FileHash -LiteralPath (Join-Path $OutputDirectory $name) -Algorithm SHA256).Hash.ToLowerInvariant())  $name"}
[IO.File]::WriteAllLines((Join-Path $OutputDirectory 'SHA256SUMS.txt'),$checksums,(New-Object Text.UTF8Encoding($false)))
Write-Output "Packages: $OutputDirectory"
