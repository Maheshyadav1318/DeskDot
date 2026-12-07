<#
.SYNOPSIS
    Runs a stability and resource-soak monitor against DeskDot.
.EXAMPLE
    .\scripts\soak-check.ps1 -DurationMinutes 1440 -SampleIntervalSeconds 60
#>
[CmdletBinding()]
param(
    [string]$ExecutablePath = '',
    [int]$DurationMinutes = 1440,
    [int]$SampleIntervalSeconds = 60,
    [string]$ReportPath = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($ExecutablePath)) {
    $distCandidate = Get-ChildItem -Path (Join-Path $repoRoot 'dist') -Filter 'DeskDot-v*-win-x64.exe' -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($null -eq $distCandidate) {
        throw 'No published executable found in dist\. Run .\scripts\build.ps1 first or pass -ExecutablePath.'
    }

    $ExecutablePath = $distCandidate.FullName
}

if (-not (Test-Path $ExecutablePath)) {
    throw "Executable not found: $ExecutablePath"
}

if ([string]::IsNullOrWhiteSpace($ReportPath)) {
    $ReportPath = Join-Path ([System.IO.Path]::GetTempPath()) ("deskdot-soak-" + (Get-Date -Format 'yyyyMMdd-HHmmss') + '.csv')
}

$totalSeconds = [Math]::Max(5, $DurationMinutes * 60)
$interval = [Math]::Max(1, $SampleIntervalSeconds)
$samples = [Math]::Max(1, [int][Math]::Ceiling($totalSeconds / [double]$interval))

"TimestampUtc,ElapsedSeconds,CpuSeconds,PrivateMemoryMB,WorkingSetMB,HandleCount,SocketCount" | Out-File -FilePath $ReportPath -Encoding utf8

Add-Type @"
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

public static class SoakWin32 {
    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowTextW(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    public static bool HasWindowTitle(uint pid, string expected) {
        bool found = false;
        EnumWindows((hwnd, _) => {
            uint winPid;
            GetWindowThreadProcessId(hwnd, out winPid);
            if (winPid == pid) {
                var sb = new StringBuilder(256);
                GetWindowTextW(hwnd, sb, sb.Capacity);
                if (string.Equals(sb.ToString(), expected, StringComparison.Ordinal)) {
                    found = true;
                    return false;
                }
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }
}
"@

$proc = Start-Process -FilePath $ExecutablePath -PassThru
$started = [DateTimeOffset]::UtcNow
try {
    $windowReady = $false
    for ($w = 0; $w -lt 20; $w++) {
        Start-Sleep -Milliseconds 500
        $proc.Refresh()
        if ($proc.HasExited) {
            throw "DeskDot exited during startup with exit code $($proc.ExitCode)."
        }

        if ([SoakWin32]::HasWindowTitle([uint32]$proc.Id, 'DeskDot Startup Error')) {
            throw "DeskDot displayed 'DeskDot Startup Error' during startup."
        }

        if ([SoakWin32]::HasWindowTitle([uint32]$proc.Id, 'DeskDot')) {
            $windowReady = $true
            break
        }
    }

    if (-not $windowReady) {
        throw "DeskDot main overlay window ('DeskDot') did not appear."
    }

    for ($i = 1; $i -le $samples; $i++) {
        $proc.Refresh()
        if ($proc.HasExited) {
            throw "DeskDot exited unexpectedly during soak test (exit code $($proc.ExitCode)) after sample $i."
        }

        $now = [DateTimeOffset]::UtcNow
        $elapsed = [Math]::Round(($now - $started).TotalSeconds, 1)
        $cpuSec = [Math]::Round($proc.TotalProcessorTime.TotalSeconds, 3)
        $privMb = [Math]::Round($proc.PrivateMemorySize64 / 1MB, 2)
        $wsMb = [Math]::Round($proc.WorkingSet64 / 1MB, 2)
        $handles = $proc.HandleCount
        $sockets = @(netstat -ano | Select-String -Pattern "\s+$($proc.Id)\s*$").Count

        "$($now.ToString('o')),$elapsed,$cpuSec,$privMb,$wsMb,$handles,$sockets" | Out-File -FilePath $ReportPath -Append -Encoding utf8
        if ($i -lt $samples) {
            Start-Sleep -Seconds $interval
        }
    }

    $proc.Refresh()
    Write-Output "SoakComplete: True"
    Write-Output "Executable: $ExecutablePath"
    Write-Output "DurationSeconds: $([Math]::Round(([DateTimeOffset]::UtcNow - $started).TotalSeconds, 1))"
    Write-Output "FinalPrivateMemoryMB: $([Math]::Round($proc.PrivateMemorySize64 / 1MB, 2))"
    Write-Output "FinalWorkingSetMB: $([Math]::Round($proc.WorkingSet64 / 1MB, 2))"
    Write-Output "FinalHandleCount: $($proc.HandleCount)"
    Write-Output "ReportCsv: $ReportPath"
}
finally {
    if ($proc -and -not $proc.HasExited) {
        Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
    }
}
