# Verify the compiled reader against a separate WPF process containing only synthetic rows.
[CmdletBinding()]
param([switch] $Fixture)
$ErrorActionPreference='Stop'
if($Fixture){
    Add-Type -AssemblyName PresentationFramework
    $w=New-Object System.Windows.Window
    $w.Width=345; $w.Height=175; $w.Opacity=0.01
    $w.ShowActivated=$false; $w.IsHitTestVisible=$false
    $w.Title="StockRadar test window $PID"
    $list=New-Object System.Windows.Controls.ListBox
    foreach($s in '000001  Alpha','600519  Beta','920001  Gamma'){
        $item=New-Object System.Windows.Controls.ListBoxItem
        $item.Content=$s
        [System.Windows.Automation.AutomationProperties]::SetName($item,$s)
        [void]$list.Items.Add($item)
    }
    $list.SelectedIndex=1
    $w.Content=$list
    $timer=New-Object System.Windows.Threading.DispatcherTimer
    # Leave enough time for a cold CLR launch and the two UI Automation reads.
    $timer.Interval=[TimeSpan]::FromSeconds(70)
    $timer.Add_Tick({$timer.Stop(); $w.Close()})
    $timer.Start()
    [void]$w.ShowDialog()
    return
}
$exe=Join-Path (Split-Path -Parent $PSScriptRoot) 'StockRadar.exe'
$assembly=[Reflection.Assembly]::LoadFrom($exe)
$reader=$assembly.GetType('StockRadar.LinkReader',$true)
$inspect=$reader.GetMethod('Inspect',[Reflection.BindingFlags]'NonPublic, Static')
$proc=Start-Process -FilePath "$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe" -WindowStyle Hidden -PassThru -ArgumentList @('-STA','-NoProfile','-ExecutionPolicy','Bypass','-File',('"'+$PSCommandPath+'"'),'-Fixture')
try{
    $ready=[Diagnostics.Stopwatch]::StartNew()
    while($ready.Elapsed.TotalSeconds -lt 60){
        Start-Sleep -Milliseconds 200
        $proc.Refresh()
        if($proc.HasExited){throw 'Fixture exited early'}
        if($proc.MainWindowTitle -eq "StockRadar test window $($proc.Id)"){break}
    }
    if($proc.MainWindowTitle -ne "StockRadar test window $($proc.Id)"){throw 'Fixture did not create its WPF window within 60 seconds'}
    $fixtureWindow=$inspect.Invoke($null,@($proc.MainWindowHandle))
    if(!$fixtureWindow -or $fixtureWindow.ProcessId -ne $proc.Id){throw 'Wrong fixture identity'}
    $one=$reader::ReadAsync($fixtureWindow,$false,4500).GetAwaiter().GetResult()
    $all=$reader::ReadAsync($fixtureWindow,$true,4500).GetAwaiter().GetResult()
    if($one.Text -ne 'sh600519' -or !$all.Partial){throw "Unexpected single result $($one.Text) or missing partial flag"}
    foreach($value in '000001','600519','920001'){
        if(!$all.Text.Contains($value)){throw "Missing visible row $value"}
    }
    Write-Host 'Packaged reader passed cross-process selection and visible-list checks.'
}finally{
    if(!$proc.HasExited -and $proc.MainWindowTitle -eq "StockRadar test window $($proc.Id)"){
        [void]$proc.CloseMainWindow()
        [void]$proc.WaitForExit(5000)
    }
    $proc.Dispose()
}
