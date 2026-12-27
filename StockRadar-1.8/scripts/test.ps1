# 在独立临时目录编译和运行测试。指定 -Screenshots 时另存窗口预览。
[CmdletBinding()]
param([string] $Screenshots, [switch] $Online, [string] $GoExe)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'go-toolchain.ps1')
$root = Split-Path -Parent $PSScriptRoot
$src = Join-Path $root 'src'
$scanner = Join-Path $root 'scanner'
$framework = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
$temp = Join-Path ([IO.Path]::GetTempPath()) ('StockRadar-tests-' + [Guid]::NewGuid().ToString('N'))
$uiTest = Join-Path $temp 'UiTests.exe'
$core = Join-Path $temp 'MarketCore.exe'
$offline = [Environment]::GetEnvironmentVariable('STOCKRADAR_MARKET_OFFLINE', 'Process')
$common = @('/nologo', '/target:exe', '/platform:x64', '/optimize+', '/langversion:5', '/codepage:65001')
[void][IO.Directory]::CreateDirectory($temp)
try {
    New-StockRadarCore -Scanner $scanner -Output $core -GoExe $GoExe -RunTests
    $options = $common + @('/main:StockRadar.UiTests', "/out:$uiTest", "/win32icon:$root\assets\StockRadar.ico")
    $options += @(Get-StockRadarResourceOptions -Scanner $scanner -Core $core)
    foreach ($name in @('System', 'System.Core', 'System.Xaml', 'System.Xml', 'System.Xml.Linq',
            'System.Drawing', 'System.Windows.Forms', 'System.Runtime.Serialization', 'System.Web.Extensions', 'System.Net.Http', 'System.Security',
            'WPF\WindowsBase', 'WPF\PresentationCore', 'WPF\PresentationFramework', 'WPF\System.Speech', 'WPF\UIAutomationClient', 'WPF\UIAutomationTypes', 'WPF\UIAutomationProvider', 'System.IO.Compression', 'System.IO.Compression.FileSystem')) {
        $options += "/reference:$framework\$name.dll"
    }
    foreach ($file in (Get-ChildItem -LiteralPath $src -File -Filter '*.xaml')) {
        $options += "/resource:$($file.FullName),$($file.Name)"
    }
    $options += @(Get-ChildItem -LiteralPath $src -File -Filter '*.cs' | ForEach-Object { $_.FullName })
    $options += @(Get-ChildItem -LiteralPath "$root\tests" -File -Filter '*.cs' | ForEach-Object { $_.FullName })
    & $compiler @options
    if ($LASTEXITCODE -ne 0) { throw '界面测试编译失败。' }
    $testArgs = @()
    if ($Online) {
        $testArgs += '--online'
    } else {
        $env:STOCKRADAR_MARKET_OFFLINE = '1'
    }
    if (-not [string]::IsNullOrWhiteSpace($Screenshots)) {
        $testArgs += $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Screenshots)
    }
    & $uiTest @testArgs
    if ($LASTEXITCODE -ne 0) { throw '界面测试失败。' }
} finally {
    [Environment]::SetEnvironmentVariable('STOCKRADAR_MARKET_OFFLINE', $offline, 'Process')
    foreach ($file in @($uiTest, $core)) {
        if (Test-Path -LiteralPath $file -PathType Leaf) { Remove-Item -LiteralPath $file -Force }
    }
    [IO.Directory]::Delete($temp)
}
