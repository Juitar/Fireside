$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$refs = @('System.dll','System.Core.dll','System.Xml.dll','System.Xml.Linq.dll','System.Web.Extensions.dll','System.Xaml.dll','WPF\PresentationCore.dll','WPF\PresentationFramework.dll','WPF\WindowsBase.dll') | ForEach-Object { '/reference:' + (Join-Path $fx $_) }
New-Item -Type Directory -Force dist,.work | Out-Null
$files = @(Get-ChildItem src/*.cs | ForEach-Object FullName)
& "$fx\csc.exe" /nologo /utf8output /codepage:65001 /optimize+ /target:winexe /win32icon:src\Fireside.ico /out:.work\Fireside.exe /resource:src\Fireside.ico,Fireside.ico /resource:src\Main.xaml,Main.xaml /resource:src\Cards.tsv.gz,Cards.tsv.gz /resource:src\Tavern.png,Tavern.png /resource:src\Table.png,Table.png @refs @files
if ($LASTEXITCODE) { throw 'Build failed' }
& "$fx\csc.exe" /nologo /utf8output /codepage:65001 /optimize+ /target:exe /main:Checks /out:.work\Checks.exe /resource:src\Fireside.ico,Fireside.ico /resource:src\Main.xaml,Main.xaml /resource:src\Cards.tsv.gz,Cards.tsv.gz /resource:src\Tavern.png,Tavern.png /resource:src\Table.png,Table.png @refs @files tests\Checks.cs tests\HistoryChecks.cs tests\GameChecks.cs tests\MatchChecks.cs tests\MatchingChecks.cs tests\VisualChecks.cs tests\TailChecks.cs
if ($LASTEXITCODE) { throw 'Test build failed' }
& .\.work\Checks.exe --native
if ($LASTEXITCODE) { throw 'Checks failed' }
$stage = Join-Path $PSScriptRoot '.work\Fireside.exe'
$target = Join-Path $PSScriptRoot 'dist\Fireside.exe'
if (Test-Path -LiteralPath $target) {
    $backup = Join-Path $PSScriptRoot '.work\Fireside.last-build.exe'
    try {
        [System.IO.File]::Replace($stage, $target, $backup)
    } catch [System.IO.IOException] {
        # A running image may still hold the previous backup open.
        if (!(Test-Path -LiteralPath $backup) -or !(Test-Path -LiteralPath $stage)) { throw }
        $nextBackup = Join-Path $PSScriptRoot ('.work\Fireside.' + [Guid]::NewGuid().ToString('N') + '.exe')
        [System.IO.File]::Replace($stage, $target, $nextBackup)
    }
} else {
    [System.IO.File]::Move($stage, $target)
}
Copy-Item -LiteralPath README.md,LICENSE -Destination dist -Force
Copy-Item -LiteralPath docs -Destination dist -Recurse -Force
