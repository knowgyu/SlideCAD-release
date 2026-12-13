$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$folder=Join-Path $PSScriptRoot 'out/win-x64/SlideCAD'
dotnet publish src/SlideCAD -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:SatelliteResourceLanguages=ko -o $folder
if ($LASTEXITCODE) {throw '게시 실패'}
$zip=Join-Path $PSScriptRoot 'out/SlideCAD-win-x64.zip'
$exe=Join-Path $folder 'SlideCAD.exe'
if (!(Test-Path -LiteralPath $exe -PathType Leaf)) { throw '실행 파일이 없습니다.' }
$version=(Get-Item -LiteralPath $exe).VersionInfo.ProductVersion.Split('+')[0]
if ($env:GITHUB_REF_TYPE -eq 'tag' -and $env:GITHUB_REF_NAME -ne "v$version") { throw '태그와 제품 버전이 다릅니다.' }
# Package only the current executable, even if the output folder contains older files.
Add-Type -AssemblyName System.IO.Compression.FileSystem
$temporary=Join-Path (Split-Path $zip) ([IO.Path]::GetRandomFileName())
$archive=[IO.Compression.ZipFile]::Open($temporary, [IO.Compression.ZipArchiveMode]::Create)
try { [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$exe,'SlideCAD/SlideCAD.exe') | Out-Null }
finally { $archive.Dispose() }
Move-Item -LiteralPath $temporary -Destination $zip -Force
$bytes=(Get-ChildItem $folder -File -Recurse|Measure-Object Length -Sum).Sum
Write-Output "폴더 $bytes 바이트"
Get-Item $zip | Select-Object FullName,Length
$hash=(Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
Set-Content -LiteralPath "$zip.sha256" -Encoding ascii -Value "$hash  SlideCAD-win-x64.zip"
Write-Output $hash
