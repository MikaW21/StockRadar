# 编译包含 Go 扫描引擎的 64 位 Windows 桌面程序。
[CmdletBinding()]
param([string] $GoExe)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'go-toolchain.ps1')
$root = Split-Path -Parent $PSScriptRoot
$src = Join-Path $root 'src'
$scanner = Join-Path $root 'scanner'
$framework = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
$icon = Join-Path $root 'assets\StockRadar.ico'
$output = Join-Path $root 'StockRadar.exe'

foreach ($file in @($compiler, $icon, (Join-Path $src 'Main.xaml'))) {
    if (-not (Test-Path -LiteralPath $file -PathType Leaf)) {
        throw "缺少编译所需文件 $file"
    }
}

$options = @(
    '/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/langversion:5',
    '/codepage:65001', '/main:StockRadar.App', "/win32icon:$icon", "/out:$output"
)
foreach ($name in @('System', 'System.Core', 'System.Xaml', 'System.Xml', 'System.Xml.Linq',
        'System.Drawing', 'System.Windows.Forms', 'System.Runtime.Serialization', 'System.Web.Extensions', 'System.Net.Http', 'System.Security',
        'WPF\WindowsBase', 'WPF\PresentationCore', 'WPF\PresentationFramework', 'WPF\System.Speech', 'WPF\UIAutomationClient', 'WPF\UIAutomationTypes', 'WPF\UIAutomationProvider', 'System.IO.Compression', 'System.IO.Compression.FileSystem')) {
    $options += "/reference:$framework\$name.dll"
}

# 窗口由 XamlReader 加载，清单中的资源名与 XAML 文件名一致。
foreach ($file in (Get-ChildItem -LiteralPath $src -File -Filter '*.xaml' | Sort-Object Name)) {
    $options += "/resource:$($file.FullName),$($file.Name)"
}
$sources = @(Get-ChildItem -LiteralPath $src -File -Filter '*.cs' | Sort-Object Name)
if (-not $sources.Count) { throw 'src 目录下未找到 C# 源文件。' }
$temp = Join-Path ([IO.Path]::GetTempPath()) ('StockRadar-build-' + [Guid]::NewGuid().ToString('N'))
$core = Join-Path $temp 'MarketCore.exe'
[void][IO.Directory]::CreateDirectory($temp)
try {
    New-StockRadarCore -Scanner $scanner -Output $core -GoExe $GoExe
    $options += @(Get-StockRadarResourceOptions -Scanner $scanner -Core $core)
    $options += $sources.FullName
    & $compiler @options
    if ($LASTEXITCODE -ne 0) { throw "StockRadar 编译失败，编译器退出码 $LASTEXITCODE" }
} finally {
    if (Test-Path -LiteralPath $core -PathType Leaf) { Remove-Item -LiteralPath $core -Force }
    [IO.Directory]::Delete($temp)
}
Write-Host "已编译 $output"
