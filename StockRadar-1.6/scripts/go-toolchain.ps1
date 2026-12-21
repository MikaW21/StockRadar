# 仅 -Download 显式下载 SDK。日常构建不联网下载工具链，不更改系统 PATH。
[CmdletBinding()]
param([switch] $Download)

$stockRadarVersion = 'go1.27.5'
$stockRadarGoRoot = Join-Path $env:LOCALAPPDATA "StockRadar\Toolchains\$stockRadarVersion"
$stockRadarGoFile = Join-Path $stockRadarGoRoot 'go\bin\go.exe'

function Get-StockRadarGo {
    param([string] $GoExe)
    if ([string]::IsNullOrWhiteSpace($GoExe)) {
        if (Test-Path -LiteralPath $stockRadarGoFile -PathType Leaf) {
            $GoExe = $stockRadarGoFile
        } else {
            $installed = Get-Command 'go.exe' -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
            if ($null -ne $installed) { $GoExe = $installed.Source }
        }
    }
    if ([string]::IsNullOrWhiteSpace($GoExe) -or -not (Test-Path -LiteralPath $GoExe -PathType Leaf)) {
        throw '编译需要 64 位 Go 1.23 或更新版本。可运行 .\scripts\go-toolchain.ps1 -Download，或用 -GoExe 指定 go.exe 路径。'
    }
    $GoExe = (Get-Item -LiteralPath $GoExe).FullName
    $versionText = & $GoExe version
    if ($LASTEXITCODE -ne 0 -or $versionText -notmatch '^go version go1\.(\d+)(?:\.\d+)? windows/amd64$' -or [int]$Matches[1] -lt 23) {
        throw "请使用 64 位 Windows Go 1.23 或更新版本。检测结果为 $versionText"
    }
    Write-Host $versionText
    return $GoExe
}

function New-StockRadarCore {
    param(
        [Parameter(Mandatory)][string] $Scanner,
        [Parameter(Mandatory)][string] $Output,
        [string] $GoExe,
        [switch] $RunTests
    )
    # 限制冷编译并发。禁用自动工具链切换和外部依赖拉取。临时变量在退出时还原。
    $settings = @{
        GOOS = 'windows'; GOARCH = 'amd64'; CGO_ENABLED = '0'; GOMAXPROCS = '2'
        GOWORK = 'off'; GOENV = 'off'; GOTOOLCHAIN = 'local'; GOPROXY = 'off'
        GOFLAGS = $null; GOROOT = $null; GO111MODULE = 'on'
        STOCKRADAR_MARKET_OFFLINE = '1'
        STOCKRADAR_ONE_SCAN = $null; LITESTOCK_CHART_LIVE = $null; LITESTOCK_FLOW_ONLINE = $null
        LITESTOCK_HISTORY_LIVE = $null; LITESTOCK_MARKET_ONLINE = $null; LITESTOCK_ROSTER_ONLINE = $null
    }
    $saved = @{}
    Push-Location -LiteralPath $Scanner
    try {
        foreach ($key in $settings.Keys) {
            $saved[$key] = [Environment]::GetEnvironmentVariable($key, 'Process')
            [Environment]::SetEnvironmentVariable($key, $settings[$key], 'Process')
        }
        $go = Get-StockRadarGo -GoExe $GoExe
        if ($RunTests) {
            & $go test -p 2 -trimpath -buildvcs=false -count=1 .
            if ($LASTEXITCODE -ne 0) { throw "扫描引擎测试失败，退出码 $LASTEXITCODE" }
        }
        # 保持控制台子系统，启动方通过重定向标准输入输出和 CreateNoWindow 通信。
        & $go build -p 2 -buildvcs=false -trimpath -ldflags '-s -w' -o $Output .
        if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $Output -PathType Leaf)) {
            throw "扫描引擎编译失败，退出码 $LASTEXITCODE"
        }
    } finally {
        foreach ($key in $saved.Keys) {
            [Environment]::SetEnvironmentVariable($key, $saved[$key], 'Process')
        }
        Pop-Location
    }
}

function Get-StockRadarResourceOptions {
    param([string] $Scanner, [string] $Core)
    foreach ($file in @($Core, (Join-Path $Scanner 'market_seed.tsv'), (Join-Path $Scanner 'ui\Go-LICENSE.txt'))) {
        $item = Get-Item -LiteralPath $file -ErrorAction Stop
        if ($item.Length -lt 1) { throw "嵌入文件为空 $file" }
        "/resource:$($item.FullName),$($item.Name)"
    }
}

if ($Download) {
    $ErrorActionPreference = 'Stop'
    if (Test-Path -LiteralPath $stockRadarGoFile -PathType Leaf) {
        Get-StockRadarGo -GoExe $stockRadarGoFile
        return
    }
    $fileName = "$stockRadarVersion.windows-amd64.zip"
    $expected = 'd32fac0b088b92c35df5c230fd5e8a71f3b68c5196c5c53dd349cbcb989e1847'
    $archive = Join-Path ([IO.Path]::GetTempPath()) ("StockRadar-" + [Guid]::NewGuid().ToString('N') + '.zip')
    $protocol = [Net.ServicePointManager]::SecurityProtocol
    try {
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        $index = Invoke-RestMethod -Uri 'https://go.dev/dl/?mode=json&include=all' -TimeoutSec 60
        $release = $index | Where-Object { $_.version -eq $stockRadarVersion }
        $metadata = $release.files | Where-Object { $_.filename -eq $fileName }
        if ($metadata.sha256 -ne $expected) { throw "Go 官方清单与锁定版本不符 $fileName" }
        $client = New-Object Net.WebClient
        try { $client.DownloadFile("https://go.dev/dl/$fileName", $archive) } finally { $client.Dispose() }
        if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $expected) {
            throw 'Go 压缩包 SHA-256 校验失败，不解压。'
        }
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        [void][IO.Directory]::CreateDirectory($stockRadarGoRoot)
        [IO.Compression.ZipFile]::ExtractToDirectory($archive, $stockRadarGoRoot)
        Get-StockRadarGo -GoExe $stockRadarGoFile
    } finally {
        [Net.ServicePointManager]::SecurityProtocol = $protocol
        if (Test-Path -LiteralPath $archive -PathType Leaf) { Remove-Item -LiteralPath $archive -Force }
    }
}
