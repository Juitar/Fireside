$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$refs = @('System.dll','System.Core.dll','System.Xml.dll','System.Xml.Linq.dll','System.Web.Extensions.dll','System.Xaml.dll','WPF\PresentationCore.dll','WPF\PresentationFramework.dll','WPF\WindowsBase.dll') | ForEach-Object { '/reference:' + (Join-Path $fx $_) }
New-Item -Type Directory -Force dist,.work | Out-Null
$files = @(Get-ChildItem src/*.cs | ForEach-Object FullName)
& "$fx\csc.exe" /nologo /utf8output /codepage:65001 /optimize+ /target:winexe /out:dist\Mulligan.exe /resource:src\Main.xaml,Main.xaml @refs @files
if ($LASTEXITCODE) { throw 'Build failed' }
& "$fx\csc.exe" /nologo /utf8output /codepage:65001 /optimize+ /target:exe /main:Checks /out:.work\Checks.exe /resource:src\Main.xaml,Main.xaml @refs @files tests\Checks.cs tests\MatchingChecks.cs tests\VisualChecks.cs tests\TailChecks.cs
if ($LASTEXITCODE) { throw 'Test build failed' }
& .\.work\Checks.exe
if ($LASTEXITCODE) { throw 'Checks failed' }
