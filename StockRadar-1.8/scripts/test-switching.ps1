param([string] $Token, [switch] $Fixture)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if($Fixture){
    Add-Type -AssemblyName PresentationFramework
    $next=[Threading.EventWaitHandle]::OpenExisting($Token+'next')
    $done=[Threading.EventWaitHandle]::OpenExisting($Token+'done')
    $win=New-Object System.Windows.Window
    $win.Title='Synthetic finance window | SH600519'
    $win.ShowActivated=$false
    $win.IsHitTestVisible=$false
    $win.Opacity=.01
    $win.Width=340; $win.Height=144
    $txt=New-Object System.Windows.Controls.TextBlock
    $txt.Text='Generic custom chart'
    $win.Content=$txt
    $step=0
    $timer=New-Object System.Windows.Threading.DispatcherTimer
    $timer.Interval=[timespan]::FromMilliseconds(100)
    $expiry=[DateTime]::UtcNow.AddMinutes(3)
    $timer.Add_Tick({
        if([DateTime]::UtcNow -gt $expiry){$timer.Stop();$win.Close();return}
        if(!$next.WaitOne(0)){return}
        $script:step++
        switch ($script:step) {
            1 {$win.Title='Synthetic finance window | 【深Ａ：０００００１】'}
            2 {$win.Title='Synthetic finance window | 上证指数 000001'}
            3 {$win.Title='Synthetic finance window | 登录 600519'}
            4 {$win.Title='Synthetic finance window | 日线'; $txt.Text='股票代码：SH600519'}
            5 {$win.WindowState=[Windows.WindowState]::Minimized}
            6 {$timer.Stop();$win.Close()}
        }
        $win.UpdateLayout()
        [void]$done.Set()
    })
    $win.Add_ContentRendered({[void]$done.Set()})
    $timer.Start()
    [void]$win.ShowDialog()
    $next.Dispose();$done.Dispose()
    return
}

function Move-FixtureStage{
    [void]$next.Set()
    if(!$done.WaitOne(20000)){throw 'Window did not change'}
}
$Token='Local\StockRadarTest_'+[guid]::NewGuid().ToString('N')
$next=[Threading.EventWaitHandle]::new($false,[Threading.EventResetMode]::AutoReset,$Token+'next')
$done=[Threading.EventWaitHandle]::new($false,[Threading.EventResetMode]::AutoReset,$Token+'done')
$assembly=[Reflection.Assembly]::LoadFrom((Join-Path (Split-Path -Parent $PSScriptRoot) 'StockRadar.exe'))
$reader=$assembly.GetType('StockRadar.LinkReader',$true)
$flags=[Reflection.BindingFlags]'NonPublic, Static'
$inspect=$reader.GetMethod('Inspect',$flags)
$caption=$reader.GetMethod('Caption',$flags)
$proc=Start-Process -FilePath "$env:windir\System32\WindowsPowerShell\v1.0\powershell.exe" -WindowStyle Hidden -PassThru -ArgumentList @('-STA','-NoProfile','-ExecutionPolicy','Bypass','-File',('"'+$PSCommandPath+'"'),'-Token',$Token,'-Fixture')
try{
    if(!$done.WaitOne(60000)){throw 'No synthetic window'}
    $proc.Refresh()
    if($proc.MainWindowTitle -ne 'Synthetic finance window | SH600519'){throw 'Wrong synthetic window'}
    $source=$inspect.Invoke($null,@($proc.MainWindowHandle))
    if(!$source -or $source.ProcessId -ne $proc.Id -or $source.Kind -ne 'other'){throw 'Wrong source scope'}
    if($caption.Invoke($null,@($source)).Text -ne 'sh600519'){throw 'First caption mismatch'}
    Move-FixtureStage
    if($caption.Invoke($null,@($source)).Text -ne 'sz000001'){throw 'Second fullwidth caption mismatch'}
    Move-FixtureStage
    if($caption.Invoke($null,@($source)).Text -ne ''){throw 'Index confused with a stock'}
    Move-FixtureStage
    if($reader::IsValid($source) -or $caption.Invoke($null,@($source)).Text -ne ''){throw 'Authentication window was not blocked'}
    Move-FixtureStage
    $result=$reader::ReadAsync($source,$false,8000).GetAwaiter().GetResult()
    if($result.Text -ne 'sh600519' -or !$result.Review){throw "Label mismatch $($result.Message)"}
    Move-FixtureStage
    if($reader::IsValid($source)){throw 'Minimized source still valid'}
    Move-FixtureStage
    if(!$proc.WaitForExit(15000) -or $reader::IsValid($source)){throw 'Stale source valid after exit'}
    Write-Host 'Dynamic synthetic process passed: live caption change, fullwidth digits, index, private screen, public label, minimize and exit.'
}finally{
    if(!$proc.HasExited -and $proc.MainWindowTitle -like 'Synthetic finance window*'){
        [void]$proc.CloseMainWindow()
        [void]$proc.WaitForExit(5000)
    }
    $proc.Dispose();$next.Dispose();$done.Dispose()
}
