# Presses the real Update button in an installed older copy, and checks that the latest release replaces it and opens.
# Changes the PC, so CI runs it. Before this, install a copy whose version is lower than the latest release.
param([Parameter(Mandatory)][string]$Latest)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$ui = [Windows.Automation.AutomationElement]
$exe = "$env:LOCALAPPDATA\Programs\AppShelf\AppShelf.exe"
function Get-Installed { if (Test-Path $exe) { ([version](Get-Item $exe).VersionInfo.FileVersion).ToString(3) } }
"Installed: $(Get-Installed). Latest release: $Latest"
if ([version](Get-Installed) -ge [version]$Latest) { throw 'The installed copy must be older than the latest release' }

$app = Start-Process $exe -PassThru
$pressed = $false
for ($i = 0; $i -lt 60 -and -not $pressed; $i++) {
    Start-Sleep 1
    $app.Refresh()
    if ($app.HasExited) { throw 'The app closed before it offered the update' }
    if (-not $app.MainWindowHandle) { continue }
    $button = $ui::FromHandle($app.MainWindowHandle).FindFirst('Descendants', [Windows.Automation.PropertyCondition]::new($ui::AutomationIdProperty, 'UpdateNow'))
    if ($button -and $button.Current.IsEnabled) {
        "Offered after $i s: $($button.Current.Name)"
        $button.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
        $pressed = $true
    }
}
if (-not $pressed) { throw 'No update was offered within a minute' }

for ($i = 0; $i -lt 180; $i++) {
    Start-Sleep 1
    $new = Get-Process AppShelf -ErrorAction SilentlyContinue | Where-Object Id -ne $app.Id
    if ($new -and (Get-Installed) -eq $Latest) { break }
}
"Installed now: $(Get-Installed)"
if ((Get-Installed) -ne $Latest) { throw 'The update did not install' }
if (-not $new) { throw 'The new version did not open' }
Start-Sleep 8
$new.Refresh()
if ($new.HasExited -or $new.MainWindowTitle -ne 'AppShelf') { throw 'The new version opened, but did not stay open' }
"The new version is open after $i s"
$new | Stop-Process
