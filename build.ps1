param([string]$OutDir = (Join-Path $PSScriptRoot 'dist'), [switch]$Smoke)
$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319'
if (!(Test-Path (Join-Path $framework 'csc.exe'))) {
    $framework = Join-Path $env:windir 'Microsoft.NET\Framework\v4.0.30319'
}
$metadata = Join-Path $env:windir 'System32\WinMetadata'
$references = @(
    'System.dll', 'System.Runtime.dll', 'System.Core.dll', 'System.Xml.dll', 'System.Xml.Linq.dll',
    'System.Web.Extensions.dll', 'System.IO.Compression.dll', 'System.IO.Compression.FileSystem.dll',
    'System.Runtime.WindowsRuntime.dll', 'System.Xaml.dll', 'WPF\WindowsBase.dll',
    'WPF\PresentationCore.dll', 'WPF\PresentationFramework.dll', 'System.Windows.Forms.dll', 'System.Drawing.dll'
) | ForEach-Object { '/reference:' + (Join-Path $framework $_) }
$references += 'Windows.Data.winmd', 'Windows.Foundation.winmd', 'Windows.Storage.winmd' |
    ForEach-Object { '/reference:' + (Join-Path $metadata $_) }
$source = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs' | ForEach-Object FullName)
New-Item -ItemType Directory -Path $OutDir -Force | Out-Null
$entry = @('/target:winexe', '/main:Dafdefet.Program')
$name = 'Dafdefet.exe'
if ($Smoke) {
    $source += Join-Path $PSScriptRoot 'tests\Smoke.cs'
    $entry = @('/target:exe', '/main:Dafdefet.Smoke')
    $name = 'Dafdefet.Smoke.exe'
}
$exe = Join-Path (Resolve-Path -LiteralPath $OutDir).Path $name
$iconOptions = @()
if (!$Smoke) {
    $icon = Join-Path (Split-Path -Parent $exe) 'Dafdefet.ico'
    & (Join-Path $PSScriptRoot 'tools\New-AppIcon.ps1') -Path $icon
    $iconOptions += '/win32icon:' + $icon
}
& (Join-Path $framework 'csc.exe') /nologo @entry /platform:anycpu /optimize+ /unsafe /utf8output "/out:$exe" @iconOptions @references @source
if ($LASTEXITCODE -ne 0) { throw "Compilation failed (exit $LASTEXITCODE)." }
Get-Item -LiteralPath $exe | Select-Object FullName, Length
if ($Smoke) {
    & $exe
    if ($LASTEXITCODE -ne 0) { throw "Smoke check failed (exit $LASTEXITCODE)." }
}
