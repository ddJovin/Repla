param([string]$Output = (Join-Path $PSScriptRoot '..\Repla.exe'), [string]$CheckSource = '')
$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path -LiteralPath (Join-Path $framework 'csc.exe'))) { $framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319' }
$compiler = Join-Path $framework 'csc.exe'
$flags = @('/nologo','/utf8output','/codepage:65001','/optimize+','/warn:4','/platform:anycpu',"/out:$Output")
foreach ($ref in @('System','System.Core','System.Xml','System.Security','System.Drawing','System.Windows.Forms','System.Web.Extensions','System.Xaml')) {
    $flags += '/reference:' + (Join-Path $framework ($ref + '.dll'))
}
foreach ($ref in @('PresentationCore','PresentationFramework','WindowsBase','UIAutomationClient','UIAutomationTypes')) {
    $flags += '/reference:' + (Join-Path $framework ('WPF\' + $ref + '.dll'))
}
foreach ($res in @('Main.xaml','Preferences.xaml','Theme.xaml','Repla.ico')) {
    $flags += '/resource:' + (Join-Path $PSScriptRoot $res) + ',Repla.' + $res
}
$flags += '/win32icon:' + (Join-Path $PSScriptRoot 'Repla.ico')
$flags += '/win32manifest:' + (Join-Path $PSScriptRoot 'Repla.manifest')
if ($CheckSource) {
    $flags += @('/target:exe','/main:Repla.Checks',$CheckSource)
} else {
    $flags += @('/target:winexe','/main:Repla.Program')
}
$flags += (Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' | ForEach-Object { $_.FullName })
& $compiler @flags
if ($LASTEXITCODE -ne 0) { throw "C# compilation failed ($LASTEXITCODE)" }
