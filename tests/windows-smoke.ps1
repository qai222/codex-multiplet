# Run in a fresh Windows PowerShell process on an interactive Windows 11 desktop.
# Opens a disposable Windows Terminal window. Do not type in the test tabs.
param(
    [Parameter(Mandatory=$true)][string]$Executable,
    [switch]$IsolatedShortcuts
)
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class MultipletSmoke {
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr window, uint msg, IntPtr w, IntPtr l);
}
"@
function Wait-ForCondition([scriptblock] $Check, [string] $Failure) {
    for ($i = 0; $i -lt 50; $i++) {
        if (& $Check) { return }
        Start-Sleep -Milliseconds 200
    }
    throw $Failure
}
function Get-GridRows {
    $condition = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, "SessionList")
    $element = $form.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
    if (!$element) { return }
    $grid = $element.GetCurrentPattern([System.Windows.Automation.GridPattern]::Pattern)
    for ($i = 0; $i -lt $grid.Current.RowCount; $i++) {
        $name = $grid.GetItem($i,2).GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value
        $state = $grid.GetItem($i,3).GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value
        [pscustomobject]@{Name=$name; State=$state; Link=$grid.GetItem($i,1); NameLink=$grid.GetItem($i,2)}
    }
}
function Test-ForegroundTitle([string] $Title) {
    $handle = [MultipletSmoke]::GetForegroundWindow()
    if ($handle -eq [IntPtr]::Zero) { return $false }
    $foreground = [System.Windows.Automation.AutomationElement]::FromHandle($handle)
    return $foreground.Current.Name -eq $Title
}
if (Get-Process CodexMultiplet -ErrorAction SilentlyContinue) {
    throw "Close existing Multiplet instances to free the global shortcuts before this test."
}
$path = (Resolve-Path -LiteralPath $Executable).Path
$token = "Smoke" + [guid]::NewGuid().ToString("N").Substring(0,8)
$titleA = "$token-A | codex | Ready | $([guid]::NewGuid())"
$titleB = "[ ! ] Action Required | $token-B | codex | $([guid]::NewGuid())"
$ordinary = "$token-Idle | project"
$marker = Join-Path $env:TEMP "$token.done"
# Bound the tab lifetime even if the smoke test itself is terminated.
$script = 'for ($i=0; $i -lt 90; $i++) { if (Test-Path (Join-Path $env:TEMP "TOKEN.done")) { break }; Start-Sleep 1 }'
$wait = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($script.Replace('TOKEN', $token)))
$app = $null
try {
    & wt.exe -w new new-tab --title $titleA --suppressApplicationTitle powershell.exe -NoProfile -NonInteractive -EncodedCommand $wait ';' new-tab --title $titleB --suppressApplicationTitle powershell.exe -NoProfile -NonInteractive -EncodedCommand $wait ';' new-tab --title $titleA --suppressApplicationTitle powershell.exe -NoProfile -NonInteractive -EncodedCommand $wait ';' new-tab --title $ordinary --suppressApplicationTitle powershell.exe -NoProfile -NonInteractive -EncodedCommand $wait
    # Terminal may start behind another window. Require the ordinary tab to
    # be selected here, then require exact foreground focus after the jump.
    $fixture = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty, $ordinary)
    Wait-ForCondition {
        [System.Windows.Automation.AutomationElement]::RootElement.FindFirst(
            [System.Windows.Automation.TreeScope]::Children, $fixture)
    } "Fixture did not open with the ordinary tab selected."
    $app = Start-Process $path -WorkingDirectory (Split-Path $path) -PassThru
    Wait-ForCondition { $app.Refresh(); $app.MainWindowHandle -ne 0 } "Multiplet did not start."
    $form = [System.Windows.Automation.AutomationElement]::FromHandle($app.MainWindowHandle)
    Wait-ForCondition { @((Get-GridRows) | Where-Object Name -like "$token-*").Count -eq 4 } "Expected all fixture tabs."
    $rows = @(Get-GridRows)
    $waiting = $rows | Where-Object Name -eq "$token-B"
    $idle = $rows | Where-Object Name -eq "$token-Idle"
    if ($waiting.State -ne "Input" -or $idle.State -ne "Ready*") {
        throw "Unexpected attention or idle status."
    }
    [void][MultipletSmoke]::SetForegroundWindow($app.MainWindowHandle)
    $options = $form.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
        (New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::NameProperty, "Options")))
    $options.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $filterName = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty, "Hide unconfirmed tabs")
    Wait-ForCondition {
        $form.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $filterName)
    } "Options menu did not open."
    $filter = $form.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $filterName)
    $filter.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
    Wait-ForCondition { @((Get-GridRows) | Where-Object Name -like "$token-*").Count -eq 3 } "Idle filter failed."
    Write-Output "PASS background tabs, attention and idle filtering"

    $tabCondition = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::TabItem)
    foreach ($ordinal in 3,1) {
        $ready = (Get-GridRows) | Where-Object Name -eq "$token-A (tab $ordinal)"
        if ($ready.State -ne "Ready") { throw "Repeated title not resolved on tab $ordinal" }
        [void][MultipletSmoke]::SetForegroundWindow($app.MainWindowHandle)
        $link = if ($ordinal -eq 3) { $ready.NameLink } else { $ready.Link }
        $link.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        Wait-ForCondition {
            if (!(Test-ForegroundTitle $titleA)) { return $false }
            $terminal = [System.Windows.Automation.AutomationElement]::FromHandle([MultipletSmoke]::GetForegroundWindow())
            $tabs = $terminal.FindAll([System.Windows.Automation.TreeScope]::Descendants, $tabCondition)
            $tabs[$ordinal-1].GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected
        } "Wrong duplicate selected for tab $ordinal."
        Write-Output "PASS exact duplicate tab $ordinal"
        Start-Sleep -Milliseconds 300
    }
    if ($IsolatedShortcuts) {
        Start-Sleep -Milliseconds 500
        # Only on an isolated desktop session. Global shortcuts re-scan every
        # Terminal window and may jump to any newly arrived attention request.
        foreach ($id in 1,2) {
            $pending = @((Get-GridRows) | Where-Object State -eq 'Input')
            if ($pending.Count -ne 1 -or $pending[0].Name -ne "$token-B") {
                throw "Use a Windows account without other pending sessions for shortcut checks."
            }
            [void][MultipletSmoke]::SetForegroundWindow($app.MainWindowHandle)
            if (![MultipletSmoke]::PostMessage($app.MainWindowHandle, 0x0312, [IntPtr]$id, [IntPtr]0)) {
                throw "Could not post the shortcut message."
            }
            Wait-ForCondition { Test-ForegroundTitle $titleB } "Attention shortcut handler failed."
            Write-Output "PASS attention message $id and exact tab focus"
            if ($id -eq 1) {
                Start-Sleep -Milliseconds 500
                [void][MultipletSmoke]::SetForegroundWindow($app.MainWindowHandle)
                $ready = (Get-GridRows) | Where-Object Name -eq "$token-A (tab 1)"
                $ready.Link.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
                Wait-ForCondition { Test-ForegroundTitle $titleA } "Could not reset to Ready."
                Start-Sleep -Milliseconds 500
            }
        }
    }
} finally {
    if ($app -and !$app.HasExited) { [void]$app.CloseMainWindow() }
    New-Item -ItemType File -Path $marker | Out-Null
    Start-Sleep -Seconds 3
    Remove-Item -LiteralPath $marker
}
