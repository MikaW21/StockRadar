# 仅打包运行文件、源码、图标、构建脚本、单元测试和说明。
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$root = Split-Path -Parent $PSScriptRoot
$version = Split-Path -Leaf $root
if ($version -notmatch '^StockRadar-\d+(\.\d+)+$') { throw "需要使用带版本号的目录名，例如 StockRadar-1.0。" }
$destination = "$root.zip"
$temporary = "$destination.$([Guid]::NewGuid().ToString('N')).tmp"

$paths = @(
    'StockRadar.exe', 'README.md', 'assets\StockRadar.ico', 'assets\preview.png', 'assets\candles.png',
    'assets\market-popup.png', 'assets\market-rules.png', 'assets\combo-editor.png', 'assets\notice-editor.png', 'assets\sources.png',
    'assets\event-history.png', 'assets\signal-window.png', 'assets\health.png',
    'assets\import-start.png', 'assets\import-preview.png', 'assets\import-market.png', 'assets\library.png',
    'assets\follow.png', 'assets\link-settings.png', 'docs\联动指南.md',
    'assets\desk-four.png', 'assets\desk-light.png', 'assets\desk-daily.png',
    'assets\home.png','assets\ai-local.png','assets\ai-settings.png','assets\ai-market.png','assets\ai-evidence.png','assets\chart-recovery.png',
    'scripts\test-switching.ps1','scripts\test-release.ps1',
    'scripts\build.ps1', 'scripts\generate-icon.ps1', 'scripts\package-release.ps1', 'scripts\test.ps1',
    'scripts\go-toolchain.ps1', 'scripts\test-window.ps1', 'scanner\go.mod', 'scanner\market_seed.tsv',
    'scanner\cp936.bin', 'scanner\ui\Go-LICENSE.txt'
)
foreach ($extra in @('scanner\go.sum','scanner\README.md')) {
    if (Test-Path -LiteralPath (Join-Path $root $extra) -PathType Leaf) { $paths += $extra }
}
foreach ($pattern in @('src\*.cs', 'src\*.xaml', 'tests\*.cs', 'scanner\*.go')) {
    $folder = Join-Path $root (Split-Path -Parent $pattern)
    $files = @(Get-ChildItem -LiteralPath $folder -Filter (Split-Path -Leaf $pattern) -File | Sort-Object Name)
    if (-not $files.Count) { throw "未找到 $pattern" }
    foreach ($file in $files) {
        $paths += $file.FullName.Substring($root.Length + 1)
    }
}
if ('src\Main.xaml' -notin $paths) { throw '缺少主窗口文件。' }

$expected = @{}
foreach ($path in $paths) {
    $file = Get-Item -LiteralPath (Join-Path $root $path)
    if ($file.Length -eq 0) { throw "文件内容为空 $path" }
    $entryName = "$version/" + $path.Replace('\', '/')
    $expected[$entryName] = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
}
try {
    $zip = [IO.Compression.ZipFile]::Open($temporary, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($path in $paths) {
            $entryName = "$version/" + $path.Replace('\', '/')
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                $zip, (Join-Path $root $path), $entryName, [IO.Compression.CompressionLevel]::Optimal)
        }
    } finally { $zip.Dispose() }

    # 从压缩包重新读取全部文件，校验目录、条目数量和内容后才替换上次交付包。
    $zip = [IO.Compression.ZipFile]::OpenRead($temporary)
    try {
        if ($zip.Entries.Count -ne $expected.Count) { throw '压缩包条目数量不符。' }
        foreach ($entry in $zip.Entries) {
            $name = $entry.FullName
            if (-not $expected.ContainsKey($name)) { throw "发现意外或重复的条目 $name" }
            $stream = $entry.Open()
            try {
                $hash = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash
                if ($hash -ne $expected[$name]) { throw "文件校验失败 $name" }
            } finally { $stream.Dispose() }
            $expected.Remove($name)
        }
        if ($expected.Count) { throw '压缩包缺少交付文件。' }
    } finally { $zip.Dispose() }
    if ([IO.File]::Exists($destination)) {
        [IO.File]::Replace($temporary, $destination, [System.Management.Automation.Language.NullString]::Value)
    } else {
        [IO.File]::Move($temporary, $destination)
    }
} finally {
    if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary -Force }
}
Write-Host "已打包并逐项验证 $($paths.Count) 个文件 $destination"
Write-Host "SHA256 $((Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash)"
