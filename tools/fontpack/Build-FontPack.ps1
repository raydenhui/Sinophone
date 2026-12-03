<#
.SYNOPSIS
    Builds one Sinophone CJK .ttmp2 font pack with Soreepeong's FontEditor.

.DESCRIPTION
    Windows-only. Opens a FontEditor preset, enables the lobby mapping, and exports a
    TexTools pack. The font itself is not in this repository; the caller supplies the
    installed font the preset names.

.PARAMETER FontEditor
    Path to XivRes.FontGenerator64.exe.

.PARAMETER Preset
    Path to the FontEditor preset JSON.

.PARAMETER Output
    Path of the .ttmp2 to write.

.PARAMETER TimeoutMinutes
    How long to wait for the export.
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory)][string]$FontEditor,
    [Parameter(Mandatory)][string]$Preset,
    [Parameter(Mandatory)][string]$Output,
    [int]$TimeoutMinutes = 30
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$tracePath = Join-Path ([System.IO.Path]::GetTempPath()) 'fontpack-trace.log'
Start-Transcript -Path $tracePath -Force | Out-Null
Write-Host "Transcript: $tracePath"

if (-not (Test-Path -LiteralPath $FontEditor -PathType Leaf)) {
    throw "FontEditor not found: $FontEditor"
}
if (-not (Test-Path -LiteralPath $Preset -PathType Leaf)) {
    throw "Preset not found: $Preset"
}

if (-not $PSCmdlet.ShouldProcess($Output, "Export the font pack with FontEditor")) {
    Stop-Transcript | Out-Null
    return
}

$outputDirectory = Split-Path -Parent $Output
if ($outputDirectory) {
    New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null
}
if (Test-Path -LiteralPath $Output) {
    Remove-Item -LiteralPath $Output -Force
}

Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName Microsoft.VisualBasic
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class FontPackWin32 {
    [DllImport("user32.dll")]
    public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hWnd);
}
"@

function Find-FontEditorDialog($processId) {
    $conditions = [System.Windows.Automation.AndCondition]::new(
        [System.Windows.Automation.Condition[]]@(
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $processId),
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::ClassNameProperty, '#32770')
        ))
    return [System.Windows.Automation.AutomationElement]::RootElement.FindFirst(
        [System.Windows.Automation.TreeScope]::Children, $conditions)
}

function Find-DialogEdit($dialog) {
    $editCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Edit)
    return $dialog.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $editCondition)
}

function Dismiss-FontEditorDialog($dialog) {
    $okCondition = [System.Windows.Automation.AndCondition]::new(
        [System.Windows.Automation.Condition[]]@(
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
                [System.Windows.Automation.ControlType]::Button),
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::NameProperty, 'OK')
        ))
    $ok = $dialog.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $okCondition)
    if (-not $ok) {
        return $false
    }

    $invoke = $ok.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
    $invoke.Invoke()
    return $true
}

$process = Start-Process -FilePath $FontEditor -ArgumentList @('"' + $Preset + '"') -PassThru
Write-Host "Started FontEditor pid $($process.Id)"
try {
    $deadline = (Get-Date).AddMinutes(2)
    do {
        Start-Sleep -Milliseconds 500
        $process.Refresh()
        if ($process.HasExited) {
            throw "FontEditor exited before opening the preset (exit $($process.ExitCode))."
        }
    } while ($process.MainWindowHandle -eq 0 -and (Get-Date) -lt $deadline)

    if ($process.MainWindowHandle -eq 0) {
        throw "FontEditor did not open a window."
    }
    Write-Host "Main window: $($process.MainWindowTitle)"

    # The preset loads asynchronously. Give it time to read the font list.
    Start-Sleep -Seconds 30
    $process.Refresh()
    $hwnd = $process.MainWindowHandle

    Write-Host "Looking for a startup dialog"
    $startupDialog = Find-FontEditorDialog $process.Id
    if ($startupDialog) {
        Write-Host "Startup dialog: '$($startupDialog.Current.Name)'"
        if (Dismiss-FontEditorDialog $startupDialog) {
            Start-Sleep -Seconds 2
        }
    }

    Write-Host "Sending the lobby mapping command"
    # Export > additionally map font_lobby{} to font{}(&M).
    [FontPackWin32]::PostMessage($hwnd, 0x111, [IntPtr]40176, [IntPtr]::Zero) | Out-Null
    Start-Sleep -Seconds 1

    Write-Host "Sending the export command"
    # Export > .ttmp (compress while packing)(&W).
    [FontPackWin32]::PostMessage($hwnd, 0x111, [IntPtr]40066, [IntPtr]::Zero) | Out-Null

    Write-Host "Waiting for the save dialog"
    # The save dialog starts with the preset name selected. Set the full output path.
    $saveDeadline = (Get-Date).AddMinutes(5)
    $dialog = $null
    $edit = $null
    do {
        Start-Sleep -Milliseconds 500
        $process.Refresh()
        $dialog = Find-FontEditorDialog $process.Id
        if ($dialog) {
            $edit = Find-DialogEdit $dialog
            if (-not $edit) {
                Write-Host "Dialog: '$($dialog.Current.Name)'"
                if (Dismiss-FontEditorDialog $dialog) {
                    Start-Sleep -Seconds 1
                }
                $dialog = $null
            }
        }
    } while (-not $edit -and (Get-Date) -lt $saveDeadline)

    if (-not $dialog -or -not $edit) {
        throw "FontEditor did not open the save dialog."
    }

    Write-Host "Found the save dialog and file name field"
    $value = $edit.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
    $value.SetValue($Output)
    $edit.SetFocus()
    [System.Windows.Forms.SendKeys]::SendWait('{ENTER}')
    Write-Host "Saving the pack to $Output"

    Write-Host "Waiting for the exported file"
    $exportDeadline = (Get-Date).AddMinutes($TimeoutMinutes)
    while (-not (Test-Path -LiteralPath $Output) -and (Get-Date) -lt $exportDeadline) {
        Start-Sleep -Seconds 2
        $process.Refresh()
        if ($process.HasExited) {
            break
        }
    }

    if (-not (Test-Path -LiteralPath $Output)) {
        throw "FontEditor did not write $Output."
    }

    $size = [math]::Round((Get-Item -LiteralPath $Output).Length / 1MB, 1)
    Write-Host "Wrote $Output ($size MiB)."
}
finally {
    if (-not $process.HasExited) {
        Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue
    }
    Stop-Transcript | Out-Null
}