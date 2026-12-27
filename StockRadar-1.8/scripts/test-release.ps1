# Smoke test the shipped assembly and its embedded views without a user's profile,
# live prices, tray, clipboard, third-party apps, or API credentials.
[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if ([Threading.Thread]::CurrentThread.ApartmentState -ne 'STA') { throw 'Use powershell.exe -STA.' }
if (![Environment]::Is64BitProcess) { throw 'Use a 64-bit PowerShell process.' }
Add-Type -AssemblyName PresentationFramework,PresentationCore,WindowsBase
$root=Split-Path -Parent $PSScriptRoot
$exe=Join-Path $root 'StockRadar.exe'
$asm=[Reflection.Assembly]::LoadFrom($exe)
$version=$asm.GetName().Version
if ($version.ToString() -ne '1.8.0.0') {throw "Unexpected assembly version $version"}
foreach ($name in 'Main.xaml','AiWindow.xaml','market_seed.tsv','MarketCore.exe','Go-LICENSE.txt') {
    $resource=$asm.GetManifestResourceStream($name)
    if (!$resource -or $resource.Length -lt 1) {throw "Missing resource $name"}
    $resource.Dispose()
}
if ([Windows.Application]::Current) { throw 'Run this check in its own process.' }
$app=New-Object Windows.Application
$app.ShutdownMode='OnExplicitShutdown'
$tag='StockRadar-release-'+[Guid]::NewGuid().ToString('N')
$base=[IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$dir=[IO.Directory]::CreateDirectory((Join-Path $base $tag)).FullName
$path=Join-Path $dir 'settings.xml'
$flags=[Reflection.BindingFlags]'Public,NonPublic,Instance'
$window=$null
try {
    $prefType=$asm.GetType('StockRadar.Preferences',$true)
    $prefConstructor=$prefType.GetConstructor($flags,$null,[type[]]@([string]),$null)
    $prefs=$prefConstructor.Invoke([object[]]@([string]$path))
    $prefs.Live=$false
    $prefs.Popup=$false
    $viewType=$asm.GetType('StockRadar.Radar',$true)
    $viewConstructor=$viewType.GetConstructor($flags,$null,[type[]]@($prefType,[bool]),$null)
    $ui=$viewConstructor.Invoke([object[]]@($prefs,$false))
    $window=$viewType.GetField('Window',$flags).GetValue($ui)
    $window.ShowActivated=$false
    $window.ShowInTaskbar=$false
    $window.Show()
    $window.UpdateLayout()
    if ($window.Title -notlike 'StockRadar *1.8*' -or !$window.FindName('AiButton').IsVisible) {
        throw 'Main window or version marker missing.'
    }
    foreach ($target in 'DeskFour','DeskSingle','DeskTheme','DeskDensity','DeskTheme','DeskDensity') {
        $button=$window.FindName($target)
        if (!$button.IsVisible -or !$button.IsEnabled) { throw "Inaccessible desk control $target" }
        $button.RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Button]::ClickEvent))
        $window.UpdateLayout()
        if ($target -eq 'DeskFour' -and (!$window.FindName('DeskBoard').IsVisible -or $window.FindName('BoardTiles').Children.Count -ne 4)) {
            throw 'The four-stock board failed to open.'
        }
    }
    if (!$window.FindName('DeskQuote').IsVisible -or !$prefs.View.Night -or $prefs.View.Dense) {
        throw 'The original layout was not restored.'
    }
    $window.FindName('AiButton').RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Button]::ClickEvent))
    $desk=$viewType.GetProperty('AiWindow',$flags).GetValue($ui,$null)
    $desk.UpdateLayout()
    if (!$desk.IsVisible -or $desk.FindName('Send').IsVisible -or !$desk.FindName('Quote').Text) {
        throw 'Simulation assistant unavailable or online controls active.'
    }
    $desk.FindName('Config').RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Button]::ClickEvent))
    $desk.UpdateLayout()
    if (!$desk.FindName('Settings').IsVisible -or !$desk.FindName('Model').Text) {
        throw 'Missing AI configuration.'
    }
    $window.Close()
    if ($desk.IsVisible -or $app.Windows.Count -ne 0) {throw 'Residual UI after main window closed.'}
    if ([IO.File]::Exists((Join-Path $dir 'openai.dpapi')) -or [IO.File]::Exists((Join-Path $dir 'ai-usage-1.8.txt'))) {
        throw 'Opening settings must not create credential or usage files.'
    }
    Write-Host "StockRadar $version packaged UI passed. Embedded resources, simulation, chart board, appearance, AI, settings, close."
} finally {
    if ($window -and $window.IsVisible) { $window.Close() }
    $app.Shutdown()
    if ([IO.File]::Exists($path)) { Remove-Item -LiteralPath $path -Force }
    if ([IO.Path]::GetFileName($dir) -eq $tag -and [IO.Path]::GetDirectoryName($dir) -eq $base.TrimEnd('\')) {
        [IO.Directory]::Delete($dir,$false)
    }
}
