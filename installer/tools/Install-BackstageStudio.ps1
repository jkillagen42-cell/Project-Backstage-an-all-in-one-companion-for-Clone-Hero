#Requires -Version 5.1
<#
.SYNOPSIS
  Installs Backstage Studio and, only when the user asked for it, Pocket Remix Studio.

.DESCRIPTION
  This script is called by the coordinated bootstrapper after its files are in place. It never
  elevates, never installs anything the user did not confirm, and never writes into Clone Hero.

  Backstage is installed from the Velopack setup bundled in the bootstrapper. Pocket Remix Studio
  is downloaded from its own official release only when -PocketRemix is passed, then its SHA-256 is
  checked against the pinned manifest value or the checksum asset published in that release. If the
  package cannot be verified, nothing is installed for it and the reason is logged.

  On a failure after Backstage was installed, Backstage is uninstalled again so the machine is left
  as it was; %LOCALAPPDATA%\Backstage user data is never deleted by this script.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$PayloadDir,
    [Parameter(Mandatory = $true)][string]$ManifestPath,
    [Parameter(Mandatory = $true)][string]$LogPath,
    [switch]$PocketRemix
)

$ErrorActionPreference = 'Stop'
$script:LogFile = $LogPath
$script:BackstageInstalled = $false

function Write-Log {
    param([string]$Message)
    $line = (Get-Date).ToString('yyyy-MM-dd HH:mm:ss') + '  ' + $Message
    Write-Host $line
    try {
        $dir = Split-Path -Parent $script:LogFile
        if ($dir -and -not (Test-Path $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
        Add-Content -Path $script:LogFile -Value $line -Encoding UTF8
    } catch { }
}

function Invoke-HiddenProcess {
    param([string]$FilePath, [string]$Arguments, [int]$TimeoutSeconds = 300)
    $p = Start-Process -FilePath $FilePath -ArgumentList $Arguments -WindowStyle Hidden -PassThru
    if (-not $p.WaitForExit($TimeoutSeconds * 1000)) {
        try { $p.Kill() } catch { }
        throw "The process did not finish within $TimeoutSeconds seconds: $FilePath $Arguments"
    }
    return $p.ExitCode
}

function Get-BackstageUninstallCommand {
    $key = Get-ChildItem 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall' -ErrorAction SilentlyContinue |
        Where-Object { $_.GetValue('DisplayName') -like '*Backstage*' } | Select-Object -First 1
    if (-not $key) { return $null }
    return [pscustomobject]@{
        DisplayName = $key.GetValue('DisplayName')
        Command = $key.GetValue('UninstallString')
        KeyPath = $key.PSPath
    }
}

function Remove-BackstageIfInstalled {
    param([string]$Reason)
    $uninstall = Get-BackstageUninstallCommand
    if (-not $uninstall -or -not $uninstall.Command) { return }
    Write-Log "Rolling back Backstage because $Reason."
    try {
        # Velopack's uninstall command lives in Update.exe; run it without a window and wait.
        $command = $uninstall.Command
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
        $exit = Invoke-HiddenProcess -FilePath $exe -Arguments $arguments -TimeoutSeconds 180
        Write-Log "Backstage uninstaller finished with exit code $exit."
    } catch {
        Write-Log "Backstage rollback could not run: $($_.Exception.Message). Remove it from Apps & features."
    }
    Write-Log 'Backstage user data in %LOCALAPPDATA%\Backstage was left in place.'
}

function Install-Backstage {
    $setup = Join-Path $PayloadDir 'BackstageSetup.exe'
    if (-not (Test-Path $setup)) { throw "The bundled Backstage setup is missing: $setup" }
    Write-Log "Installing Backstage from the bundled setup (per-user, no elevation)."
    $exit = Invoke-HiddenProcess -FilePath $setup -Arguments '--silent' -TimeoutSeconds 600
    Write-Log "Backstage setup exited with code $exit."
    if ($exit -ne 0) { throw "Backstage setup failed with exit code $exit." }
    $script:BackstageInstalled = $true
    $app = Join-Path $env:LOCALAPPDATA 'ProjectBackstage\current\Backstage.App.exe'
    if (-not (Test-Path $app)) { throw "Backstage did not install to the expected per-user location: $app" }
    # A one-click installer may start the app; stop it so no file is locked while the rest runs.
    Get-Process -Name 'Backstage.App' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue

    $desktop = [Environment]::GetFolderPath('Desktop')
    $shortcut = Join-Path $desktop 'Backstage Studio.lnk'
    try {
        $shell = New-Object -ComObject WScript.Shell
        $link = $shell.CreateShortcut($shortcut)
        $link.TargetPath = $app
        $link.WorkingDirectory = Split-Path -Parent $app
        $link.Description = 'Backstage Studio'
        $link.Save()
        Write-Log "Desktop shortcut created: $shortcut"
    } catch {
        Write-Log "The desktop shortcut could not be created: $($_.Exception.Message)."
    }
}

function Get-PocketRemixState {
    if (-not (Test-Path $ManifestPath)) { return [pscustomobject]@{ Available = $false; Reason = "The Pocket Remix package manifest is missing: $ManifestPath" } }
    try { $manifest = Get-Content -Path $ManifestPath -Raw | ConvertFrom-Json } catch {
        return [pscustomobject]@{ Available = $false; Reason = "The Pocket Remix package manifest is not valid JSON." }
    }
    if ($manifest.format -ne 'backstage-pocket-remix/1') {
        return [pscustomobject]@{ Available = $false; Reason = 'The Pocket Remix package manifest has an unknown format.' }
    }
    if (-not $manifest.url -or -not ($manifest.url -match '^https://')) {
        return [pscustomobject]@{ Available = $false; Reason = 'The Pocket Remix package URL is not https.' }
    }
    $uri = [Uri]$manifest.url
    $official = @('github.com', 'objects.githubusercontent.com', 'release-assets.githubusercontent.com')
    if ($official -notcontains $uri.Host.ToLowerInvariant()) {
        return [pscustomobject]@{ Available = $false; Reason = "The Pocket Remix package does not come from its official GitHub release host ($($uri.Host))." }
    }
    $hash = ''
    if ($manifest.sha256) { $hash = ([string]$manifest.sha256).Trim() }
    if ($hash -and ($hash -notmatch '^[0-9a-fA-F]{64}$')) {
        return [pscustomobject]@{ Available = $false; Reason = 'The pinned Pocket Remix SHA-256 is not 64 hexadecimal characters.' }
    }
    if (-not $hash -and -not $manifest.checksumAsset) {
        return [pscustomobject]@{ Available = $false; Reason = 'The Pocket Remix release provides no SHA-256 to check, so Backstage will not install it unverified.' }
    }
    return [pscustomobject]@{ Available = $true; Manifest = $manifest; PinnedHash = $hash.ToLowerInvariant() }
}

function Get-PublishedChecksum {
    param($Manifest, [string]$InstallerFileName)
    $asset = [string]$Manifest.checksumAsset
    if (-not $asset) { return $null }
    $checksumUrl = $Manifest.url.Substring(0, $Manifest.url.LastIndexOf('/') + 1) + $asset
    $temp = Join-Path $env:TEMP ('backstage-checksums-' + [Guid]::NewGuid().ToString('N') + '.txt')
    Write-Log "Downloading the published checksum asset: $checksumUrl"
    Invoke-WebRequest -Uri $checksumUrl -OutFile $temp -UseBasicParsing
    try {
        foreach ($raw in (Get-Content -Path $temp)) {
            $line = $raw.Trim()
            if ($line.Length -lt 66) { continue }
            $candidate = $line.Substring(0, 64)
            if ($candidate -notmatch '^[0-9a-fA-F]{64}$') { continue }
            $name = $line.Substring(64).Trim()
            if ($name.StartsWith('*')) { $name = $name.Substring(1) }
            $name = ($name -replace '\\', '/')
            $slash = $name.LastIndexOf('/')
            if ($slash -ge 0) { $name = $name.Substring($slash + 1) }
            if ($name -ieq $InstallerFileName) { return $candidate.ToLowerInvariant() }
        }
    } finally {
        Remove-Item -Path $temp -Force -ErrorAction SilentlyContinue
    }
    return $null
}

function Install-PocketRemixPackage {
    $state = Get-PocketRemixState
    if (-not $state.Available) {
        Write-Log "Pocket Remix Studio was not installed: $($state.Reason)"
        return 3
    }
    $manifest = $state.Manifest
    $fileName = [System.IO.Path]::GetFileName(([Uri]$manifest.url).AbsolutePath)
    $expected = $state.PinnedHash
    if (-not $expected) {
        try { $expected = Get-PublishedChecksum -Manifest $manifest -InstallerFileName $fileName }
        catch {
            Write-Log "Pocket Remix Studio was not installed: its checksum could not be downloaded ($($_.Exception.Message))."
            return 3
        }
        if (-not $expected) {
            Write-Log 'Pocket Remix Studio was not installed: the release publishes no SHA-256 entry for its installer.'
            return 3
        }
    }

    $tempDir = Join-Path $env:TEMP ('backstage-pocket-remix-' + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Force -Path $tempDir | Out-Null
    $installer = Join-Path $tempDir $fileName
    try {
        Write-Log "Downloading the official Pocket Remix Studio $($manifest.version) installer."
        try {
            Invoke-WebRequest -Uri $manifest.url -OutFile $installer -UseBasicParsing
        } catch {
            Write-Log "Pocket Remix Studio was not installed: its official installer could not be downloaded ($($_.Exception.Message))."
            return 3
        }
        $actual = (Get-FileHash -Path $installer -Algorithm SHA256).Hash.ToLowerInvariant()
        Write-Log "Pocket Remix installer SHA-256: $actual"
        if ($actual -ne $expected) {
            Write-Log "Pocket Remix Studio was not installed: SHA-256 mismatch (expected $expected). Nothing was run."
            return 3
        }
        Write-Log 'Pocket Remix installer SHA-256 matches the official release; running its own installer silently.'
        $exit = Invoke-HiddenProcess -FilePath $installer -Arguments '/S' -TimeoutSeconds 600
        Write-Log "Pocket Remix installer exited with code $exit."
        if ($exit -ne 0) { return 5 }
        $entry = Get-ChildItem 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall' -ErrorAction SilentlyContinue |
            Where-Object { $_.GetValue('DisplayName') -like '*Pocket Remix*' } | Select-Object -First 1
        if (-not $entry) {
            Write-Log 'Pocket Remix Studio installer finished but no per-user uninstall entry was registered.'
            return 5
        }
        Write-Log "Pocket Remix Studio installed with its own uninstaller: $($entry.GetValue('DisplayName'))."
        return 0
    } finally {
        Remove-Item -Path $tempDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}

try {
    Write-Log 'Backstage Studio coordinated installer started.'
    Install-Backstage

    if ($PocketRemix) {
        $code = Install-PocketRemixPackage
        if ($code -eq 3) {
            Write-Log 'Pocket Remix Studio was skipped because no verified official package was available. Backstage Studio stays installed.'
            Write-Log 'Backstage Studio installation finished successfully without the optional second application.'
            exit 3
        }
        elseif ($code -ne 0) {
            Remove-BackstageIfInstalled -Reason 'the optional Pocket Remix Studio installation did not complete'
            Write-Log "Backstage Studio was rolled back after Pocket Remix Studio step failed with code $code."
            Write-Log 'Nothing was left half-installed. User data in %LOCALAPPDATA%\Backstage was preserved.'
            exit $code
        }
    }

    Write-Log 'Backstage Studio installation finished successfully.'
    exit 0
} catch {
    Write-Log "Installation failed: $($_.Exception.Message)"
    if ($script:BackstageInstalled) {
        Remove-BackstageIfInstalled -Reason 'the Backstage installation failed'
    }
    exit 1
}
