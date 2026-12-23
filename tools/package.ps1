# Build into dist first. Only ship the public app, documentation and license.
$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = Join-Path $PWD 'Fireside.zip'
$files = @('Fireside.exe','README.md','LICENSE') + @(
    Get-ChildItem -LiteralPath docs -File -Filter '*.png' | ForEach-Object { 'docs/' + $_.Name }
)
$stream = [IO.File]::Open($zip,[IO.FileMode]::Create)
$archive = [IO.Compression.ZipArchive]::new($stream,[IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($file in $files) {
        $src = (Resolve-Path -LiteralPath (Join-Path dist $file)).Path
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$src,$file) | Out-Null
    }
} finally {
    $archive.Dispose()
    $stream.Dispose()
}
$hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText((Join-Path $PWD 'Fireside.zip.sha256'),"$hash  Fireside.zip"+[Environment]::NewLine,[Text.Encoding]::ASCII)
Write-Output "Fireside.zip  SHA256 $hash"
