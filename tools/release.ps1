<#
.SYNOPSIS
    Builds Czft.exe and carloader.dll and makes dist\Czft-v<version>.zip (one folder Czft\ inside).
.DESCRIPTION
    The version is the AppVersion in app\Czft.cs. The DLL is built with the user folder taken out of its paths,
    and the zip is checked to hold no trace of it.
#>
$ErrorActionPreference = 'Stop'
$Root = Split-Path -Parent $PSScriptRoot
$Version = [regex]::Match((Get-Content -Raw -Encoding UTF8 (Join-Path $Root 'app\Czft.cs')), 'AppVersion = "([0-9.]+)"').Groups[1].Value
if (-not $Version) { throw 'no AppVersion in app\Czft.cs' }

& cmd /c (Join-Path $Root 'app\build.cmd')
if ($LASTEXITCODE -ne 0) { throw 'Czft.exe did not build' }

$home1 = $env:USERPROFILE; $home2 = $env:USERPROFILE -replace '\\', '/'
$env:RUSTFLAGS = "--remap-path-prefix=$home1=~ --remap-path-prefix=$home2=~"
Push-Location (Join-Path $Root 'loader')
try { cargo build --release; if ($LASTEXITCODE -ne 0) { throw 'carloader.dll did not build' } } finally { Pop-Location; Remove-Item Env:RUSTFLAGS }

$dist = Join-Path $Root 'dist'
$pack = Join-Path $dist 'Czft'
if (Test-Path $pack) { Remove-Item -Recurse -Force $pack }
New-Item -ItemType Directory -Force (Join-Path $pack 'engine') | Out-Null
Copy-Item (Join-Path $Root 'app\Czft.exe') $pack
Copy-Item (Join-Path $Root 'loader\target\release\carloader.dll') $pack
# The car list is inside Czft.exe too; this copy lets it be changed without a build, and Czft 1.0.0 takes an update
# only when the zip has an engine folder.
Copy-Item (Join-Path $Root 'engine\cars.json') (Join-Path $pack 'engine')
Copy-Item (Join-Path $Root 'LICENSE') (Join-Path $pack 'LICENSE.txt')
Copy-Item (Join-Path $Root 'README.md') (Join-Path $pack 'README.md')

$user = Split-Path -Leaf $env:USERPROFILE
foreach ($f in Get-ChildItem -Recurse -File $pack) {
    $bytes = [IO.File]::ReadAllBytes($f.FullName)
    foreach ($enc in [Text.Encoding]::ASCII, [Text.Encoding]::Unicode) {
        if ($enc.GetString($bytes).IndexOf($user, [StringComparison]::OrdinalIgnoreCase) -ge 0) { throw "$($f.Name) holds the user folder name" }
    }
}

$zip = Join-Path $dist "Czft-v$Version.zip"
if (Test-Path $zip) { Remove-Item $zip }
# Entry names with forward slashes (CreateFromDirectory of .NET Framework writes backslashes).
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::Open($zip, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($f in Get-ChildItem -Recurse -File $pack | Sort-Object FullName) {
        $name = 'Czft/' + $f.FullName.Substring($pack.Length + 1).Replace('\', '/')
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $f.FullName, $name, [IO.Compression.CompressionLevel]::Optimal)
    }
} finally { $archive.Dispose() }
$sha = (Get-FileHash -Algorithm SHA256 $zip).Hash.ToLower()
"$zip  $((Get-Item $zip).Length) bytes  sha256 $sha"
