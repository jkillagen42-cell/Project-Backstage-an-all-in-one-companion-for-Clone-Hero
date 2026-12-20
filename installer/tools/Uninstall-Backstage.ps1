#Requires -Version 5.1
<#
.SYNOPSIS
  Removes Backstage Studio when the coordinated bootstrapper is uninstalled.

.DESCRIPTION
  Runs Backstage's own uninstaller and removes the desktop shortcut this bootstrapper created.
  Pocket Remix Studio is a separately licensed product with its own uninstaller and is left for the
  user to remove from Apps & features.

  %LOCALAPPDATA%\Backstage (Performance Sessions, controller and MIDI profiles, library database,
  settings and update journal) is deliberately preserved, as are the user's Clone Hero songs.
#>
[CmdletBinding()]
param([Parameter(Mandatory = $true)][string]$LogPath)

$ErrorActionPreference = 'Continue'

function Write-Log {
    param([string]$Message)
    $line = (Get-Date).ToString('yyyy-MM-dd HH:mm:ss') + '  ' + $Message
    Write-Host $line
    try {
        $dir = Split-Path -Parent $LogPath
        if ($dir -and -not (Test-Path $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
        Add-Content -Path $LogPath -Value $line -Encoding UTF8
    } catch { }
}

Write-Log 'Backstage Studio coordinated uninstall started.'
Get-Process -Name 'Backstage.App' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue

$entry = Get-ChildItem 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall' -ErrorAction SilentlyContinue |
    Where-Object { $_.GetValue('DisplayName') -like '*Backstage*' } | Select-Object -First 1
if ($entry) {
    $command = [string]$entry.GetValue('UninstallString')
    if ($command) {
        try {
            $exe = $null
            $arguments = ''
            if ($command.StartsWith('"')) {
                $end = $command.IndexOf('"', 1)
                $exe = $command.Substring(1, $end - 1)
                $arguments = $command.Substring($end + 1).Trim()
            } else {
                $parts = $command.Split(' ', 2)
                $exe = $parts[0]
                if ($parts.Count -gt 1) { $arguments = $parts[1] }
            }
            if ($arguments -notmatch '--uninstall') { $arguments = ($arguments + ' --uninstall').Trim() }
            if ($arguments -notmatch '--silent') { $arguments = ($arguments + ' --silent').Trim() }
            $p = Start-Process -FilePath $exe -ArgumentList $arguments -WindowStyle Hidden -PassThru
            if (-not $p.WaitForExit(180000)) {
                try { $p.Kill() } catch { }
                Write-Log 'The Backstage uninstaller did not finish within 180 seconds.'
            } else {
                Write-Log "Backstage uninstaller finished with exit code $($p.ExitCode)."
            }
        } catch {
            Write-Log "Backstage uninstaller could not run: $($_.Exception.Message)."
        }
    }
} else {
    Write-Log 'No Backstage per-user uninstall entry was found; nothing to remove.'
}

$shortcut = Join-Path ([Environment]::GetFolderPath('Desktop')) 'Backstage Studio.lnk'
if (Test-Path $shortcut) {
    Remove-Item -Path $shortcut -Force -ErrorAction SilentlyContinue
    Write-Log "Desktop shortcut removed: $shortcut"
}

$data = Join-Path $env:LOCALAPPDATA 'Backstage'
Write-Log ("Backstage user data at {0} is preserved: {1}" -f $data, (Test-Path $data))
Write-Log 'Pocket Remix Studio, if installed, keeps its own uninstaller in Apps & features.'
Write-Log 'Backstage Studio coordinated uninstall finished.'
exit 0
