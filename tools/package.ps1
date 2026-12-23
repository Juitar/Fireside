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
foreach ($path in @($zip, (Join-Path $PWD 'dist/Fireside.exe'))) {
    $name = [IO.Path]::GetFileName($path)
    $hash = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
    [IO.File]::WriteAllText((Join-Path $PWD "$name.sha256"),"$hash  $name"+[Environment]::NewLine,[Text.Encoding]::ASCII)
    Write-Output "$name  SHA256 $hash"
}
