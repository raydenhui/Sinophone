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

.PARAMETER TracePath
    Optional transcript log path. Defaults to fontpack-trace.log under the temp directory.
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory)][string]$FontEditor,
    [Parameter(Mandatory)][string]$Preset,
    [Parameter(Mandatory)][string]$Output,
    [int]$TimeoutMinutes = 30,
    [string]$TracePath = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if ([string]::IsNullOrWhiteSpace($TracePath)) {
    $TracePath = Join-Path ([System.IO.Path]::GetTempPath()) 'fontpack-trace.log'
}
Start-Transcript -Path $TracePath -Force | Out-Null
Write-Host "Transcript: $TracePath"

if (-not (Test-Path -LiteralPath $FontEditor -PathType Leaf)) {
    throw "FontEditor not found: $FontEditor"
}
if (-not (Test-Path -LiteralPath $Preset -PathType Leaf)) {
    throw "Preset not found: $Preset"
}

$FontEditor = (Resolve-Path -LiteralPath $FontEditor).Path
$Preset = (Resolve-Path -LiteralPath $Preset).Path
$Output = [System.IO.Path]::GetFullPath($Output)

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
    [DllImport("user32.dll")]
    public static extern IntPtr GetMenu(IntPtr hWnd);
    [DllImport("user32.dll")]
    public static extern IntPtr GetSubMenu(IntPtr hMenu, int nPos);
    [DllImport("user32.dll")]
    public static extern uint GetMenuState(IntPtr hMenu, uint uId, uint uFlags);
    [DllImport("user32.dll")]
    public static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
}
"@

function Find-FontEditorMainWindow($processId) {
    $conditions = [System.Windows.Automation.AndCondition]::new(
        [System.Windows.Automation.Condition[]]@(
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $processId),
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::ClassNameProperty, 'FontEditorWindowClass')
        ))
    return [System.Windows.Automation.AutomationElement]::RootElement.FindFirst(
        [System.Windows.Automation.TreeScope]::Children, $conditions)
}

function Find-FontEditorDialog($processId, $mainWin) {
    $conditions = [System.Windows.Automation.AndCondition]::new(
        [System.Windows.Automation.Condition[]]@(
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $processId),
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::ClassNameProperty, '#32770')
        ))
    if ($mainWin) {
        $found = $mainWin.FindFirst([System.Windows.Automation.TreeScope]::Children, $conditions)
        if ($found) { return $found }
    }
    return [System.Windows.Automation.AutomationElement]::RootElement.FindFirst(
        [System.Windows.Automation.TreeScope]::Children, $conditions)
}

function Find-DialogEdit($dialog) {
    $fileNameCondition = [System.Windows.Automation.AndCondition]::new(
        [System.Windows.Automation.Condition[]]@(
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
                [System.Windows.Automation.ControlType]::Edit),
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::AutomationIdProperty, '1001')
        ))
    $found = $dialog.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $fileNameCondition)
    if ($found) { return $found }
    $editCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Edit)
    return $dialog.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $editCondition)
}

function Dismiss-FontEditorDialog($dialog) {
    $idOkCondition = [System.Windows.Automation.AndCondition]::new(
        [System.Windows.Automation.Condition[]]@(
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
                [System.Windows.Automation.ControlType]::Button),
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::AutomationIdProperty, '1')
        ))
    $ok = $dialog.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $idOkCondition)
    if (-not $ok) {
        $nameOkCondition = [System.Windows.Automation.AndCondition]::new(
            [System.Windows.Automation.Condition[]]@(
                [System.Windows.Automation.PropertyCondition]::new(
                    [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
                    [System.Windows.Automation.ControlType]::Button),
                [System.Windows.Automation.PropertyCondition]::new(
                    [System.Windows.Automation.AutomationElement]::NameProperty, 'OK')
            ))
        $ok = $dialog.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $nameOkCondition)
    }

    if ($ok) {
        $invoke = $ok.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
        $invoke.Invoke()
        return $true
    }

    $dlgHwnd = [IntPtr]$dialog.Current.NativeWindowHandle
    if ($dlgHwnd -ne [IntPtr]::Zero) {
        [FontPackWin32]::PostMessage($dlgHwnd, 0x0111, [IntPtr]1, [IntPtr]::Zero) | Out-Null
        return $true
    }

    return $false
}

$process = Start-Process -FilePath $FontEditor -ArgumentList @('"' + $Preset + '"') -PassThru
Write-Host "Started FontEditor pid $($process.Id)"
try {
    $deadline = (Get-Date).AddMinutes(2)
    $mainWin = $null
    do {
        Start-Sleep -Milliseconds 500
        $process.Refresh()
        if ($process.HasExited) {
            throw "FontEditor exited before opening the preset (exit $($process.ExitCode))."
        }
        $mainWin = Find-FontEditorMainWindow $process.Id
    } while (-not $mainWin -and (Get-Date) -lt $deadline)

    if (-not $mainWin) {
        throw "FontEditor did not open a window."
    }
    $hwnd = [IntPtr]$mainWin.Current.NativeWindowHandle
    Write-Host "Main window: $($mainWin.Current.Name)"

    # Poll until the Export submenu is ready instead of sleeping blindly.
    $menuDeadline = (Get-Date).AddSeconds(30)
    $hMenu = [IntPtr]::Zero
    $hExportMenu = [IntPtr]::Zero
    do {
        $hMenu = [FontPackWin32]::GetMenu($hwnd)
        if ($hMenu -ne [IntPtr]::Zero) {
            $hExportMenu = [FontPackWin32]::GetSubMenu($hMenu, 3)
        }
        if ($hExportMenu -eq [IntPtr]::Zero) {
            Start-Sleep -Milliseconds 500
            $process.Refresh()
            if ($process.HasExited) {
                throw "FontEditor exited while loading the preset (exit $($process.ExitCode))."
            }
        }
    } while ($hExportMenu -eq [IntPtr]::Zero -and (Get-Date) -lt $menuDeadline)

    if ($hExportMenu -eq [IntPtr]::Zero) {
        throw "FontEditor Export menu did not become ready in time."
    }

    Write-Host "Looking for a startup dialog"
    $startupDialog = Find-FontEditorDialog $process.Id $mainWin
    if ($startupDialog) {
        Write-Host "Startup dialog: '$($startupDialog.Current.Name)'"
        if (Dismiss-FontEditorDialog $startupDialog) {
            Start-Sleep -Seconds 2
        }
    }

    # Export > additionally map font_lobby{} to font{}(&M).
    # FontEditor updates checkmarks on WM_INITMENUPOPUP (0x0117), so initialize the Export
    # submenu before reading GetMenuState; otherwise MF_CHECKED reads 0 and toggles it off.
    [FontPackWin32]::SendMessage($hwnd, 0x0117, $hExportMenu, [IntPtr]3) | Out-Null
    $lobbyState = [FontPackWin32]::GetMenuState($hExportMenu, 40176, 0)
    if (($lobbyState -band 0x8) -eq 0) {
        Write-Host "Enabling lobby mapping"
        [FontPackWin32]::PostMessage($hwnd, 0x111, [IntPtr]40176, [IntPtr]::Zero) | Out-Null
        Start-Sleep -Seconds 1
    } else {
        Write-Host "Lobby mapping is already enabled"
    }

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
        $dialog = Find-FontEditorDialog $process.Id $mainWin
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
    Start-Sleep -Milliseconds 300
    $saveBtnCond = [System.Windows.Automation.AndCondition]::new(
        [System.Windows.Automation.Condition[]]@(
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
                [System.Windows.Automation.ControlType]::Button),
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::AutomationIdProperty, '1')
        ))
    $saveBtn = $dialog.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $saveBtnCond)
    if ($saveBtn) {
        $btnHwnd = [IntPtr]$saveBtn.Current.NativeWindowHandle
        [FontPackWin32]::PostMessage($btnHwnd, 0x00F5, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null
    } else {
        $dlgHwnd = [IntPtr]$dialog.Current.NativeWindowHandle
        [FontPackWin32]::PostMessage($dlgHwnd, 0x0111, [IntPtr]1, [IntPtr]::Zero) | Out-Null
    }
    Write-Host "Saving the pack to $Output"

    Write-Host "Waiting for the exported file"
    $exportDeadline = (Get-Date).AddMinutes($TimeoutMinutes)
    $lastSize = -1L
    $stableTicks = 0
    while ((Get-Date) -lt $exportDeadline) {
        Start-Sleep -Seconds 2
        $process.Refresh()
        if ($process.HasExited) {
            break
        }
        $dlg = Find-FontEditorDialog $process.Id $mainWin
        if ($dlg) {
            if (Dismiss-FontEditorDialog $dlg) {
                Start-Sleep -Seconds 1
            }
        }
        if (Test-Path -LiteralPath $Output) {
            $item = Get-Item -LiteralPath $Output
            $locked = $false
            try {
                $fs = [System.IO.File]::Open($Output, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::None)
                $fs.Close()
            } catch {
                $locked = $true
            }
            if (-not $locked -and $item.Length -gt 0 -and -not $dlg) {
                if ($item.Length -eq $lastSize) {
                    $stableTicks++
                    if ($stableTicks -ge 2) {
                        break
                    }
                } else {
                    $lastSize = $item.Length
                    $stableTicks = 0
                }
            } else {
                $lastSize = $item.Length
                $stableTicks = 0
            }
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