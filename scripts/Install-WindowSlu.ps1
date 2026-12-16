<#
.SYNOPSIS
Installs the latest WindowSlu to one fixed place and points the Start menu (and desktop) shortcut at it.

.DESCRIPTION
The executable always lives at %LOCALAPPDATA%\Programs\WindowSlu\WindowSlu.exe, so the Start menu icon,
the desktop icon and "Start with Windows" open the same, newest copy, whatever checkout or download it came from.

Sources:
  -Source Build    (default) dotnet publish of this checkout (self-contained single file; needs the .NET 10 SDK)
  -Source Release  the newest GitHub Release zip
  -PublishDirectory <folder>  an already verified publish folder

Steps: get the new executable -> ask a running WindowSlu to exit (WindowSlu.exe --exit, v2.5.0 and later)
-> move the previous files to backup\<time> -> copy and check SHA256 -> Start menu / desktop shortcuts
-> repoint HKCU\...\Run\WindowSlu if it starts another copy. The settings in %APPDATA%\WindowSlu are never
changed; their SHA256 is compared before and after.

.EXAMPLE
powershell -ExecutionPolicy Bypass -File scripts\Install-WindowSlu.ps1 -Launch
.EXAMPLE
powershell -ExecutionPolicy Bypass -File scripts\Install-WindowSlu.ps1 -Source Release -DesktopShortcut
#>
[CmdletBinding()]
param(
    [ValidateSet('Build', 'Release')][string]$Source = 'Build',
    [string]$PublishDirectory,
    [string]$InstallDirectory = (Join-Path $env:LOCALAPPDATA 'Programs\WindowSlu'),
    [switch]$DesktopShortcut,
    [switch]$Force,
    [switch]$Launch,
    [string]$Repository = 'YuShimoji/WindowSlu'
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$exeName = 'WindowSlu.exe'
$InstallDirectory = [IO.Path]::GetFullPath($InstallDirectory)
$targetExe = Join-Path $InstallDirectory $exeName
$work = Join-Path ([IO.Path]::GetTempPath()) ('WindowSlu-install-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Path $work -Force | Out-Null

function Get-ProfileHashes {
    $profileDir = Join-Path ([Environment]::GetFolderPath('ApplicationData')) 'WindowSlu'
    $result = @{}
    if (Test-Path -LiteralPath $profileDir) {
        foreach ($file in Get-ChildItem -LiteralPath $profileDir -File) {
            $result[$file.FullName] = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
        }
    }
    return $result
}

function Set-Shortcut([string]$path, [string]$target) {
    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut($path)
    $shortcut.TargetPath = $target
    $shortcut.Arguments = ''
    $shortcut.WorkingDirectory = Split-Path -Parent $target
    $shortcut.IconLocation = $target + ',0'
    $shortcut.Description = 'WindowSlu'
    $shortcut.WindowStyle = 1
    $shortcut.Save()
    $readback = $shell.CreateShortcut($path)
    if ($readback.TargetPath -ne $target) { throw "Shortcut readback failed: $path points to $($readback.TargetPath)" }
    return [pscustomobject]@{ path = $path; target = $readback.TargetPath }
}

try {
    # 1) The new files.
    if ($PublishDirectory) {
        $sourceDir = [IO.Path]::GetFullPath($(if ([IO.Path]::IsPathRooted($PublishDirectory)) { $PublishDirectory } else { Join-Path $repoRoot $PublishDirectory }))
        $sourceLabel = "publish folder $sourceDir"
    }
    elseif ($Source -eq 'Build') {
        if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw 'dotnet was not found. Install the .NET 10 SDK, or run with -Source Release.' }
        $sourceDir = Join-Path $work 'publish'
        $project = Join-Path $repoRoot 'WindowSlu\WindowSlu.csproj'
        Write-Host "Building $project ..."
        & dotnet publish $project -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o $sourceDir --nologo
        if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed (exit code $LASTEXITCODE)." }
        $commit = $(if (Get-Command git -ErrorAction SilentlyContinue) { (& git -C $repoRoot rev-parse --short HEAD | Select-Object -First 1) } else { $null })
        $sourceLabel = "build of $repoRoot" + $(if ($commit) { " at $commit" } else { '' })
    }
    else {
        [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
        $headers = @{ 'User-Agent' = 'WindowSlu-installer'; 'Accept' = 'application/vnd.github+json' }
        $release = Invoke-RestMethod -Uri "https://api.github.com/repos/$Repository/releases/latest" -Headers $headers
        $asset = $release.assets | Where-Object { $_.name -like 'WindowSlu-*-win-x64.zip' } | Select-Object -First 1
        if (-not $asset) { throw "Release $($release.tag_name) has no WindowSlu-*-win-x64.zip asset." }
        $zip = Join-Path $work $asset.name
        Write-Host "Downloading $($asset.name) from release $($release.tag_name) ..."
        Invoke-WebRequest -Uri $asset.browser_download_url -OutFile $zip -UseBasicParsing -Headers $headers
        $sourceDir = Join-Path $work 'release'
        Expand-Archive -LiteralPath $zip -DestinationPath $sourceDir -Force
        $found = Get-ChildItem -LiteralPath $sourceDir -Recurse -Filter $exeName | Select-Object -First 1
        if (-not $found) { throw "$($asset.name) does not contain $exeName." }
        $sourceDir = $found.DirectoryName
        $sourceLabel = "GitHub release $($release.tag_name)"
    }
    $newExe = Join-Path $sourceDir $exeName
    if (-not (Test-Path -LiteralPath $newExe -PathType Leaf)) { throw "Executable not found: $newExe" }
    if ([IO.Path]::GetFullPath($sourceDir) -eq $InstallDirectory) { throw 'The source folder is the install folder itself.' }
    $newVersion = (Get-Item -LiteralPath $newExe).VersionInfo.ProductVersion

    # 2) A running WindowSlu keeps its exe locked: ask it to exit normally (it saves its settings on exit).
    $running = @(Get-Process -Name WindowSlu -ErrorAction SilentlyContinue)
    if ($running.Count) {
        Write-Host 'WindowSlu is running; asking it to exit ...'
        Start-Process -FilePath $newExe -ArgumentList '--exit' -Wait | Out-Null
        $running | Wait-Process -Timeout 15 -ErrorAction SilentlyContinue
        $still = @(Get-Process -Name WindowSlu -ErrorAction SilentlyContinue)
        if ($still.Count) {
            if (-not $Force) {
                throw 'WindowSlu is still running (versions before 2.5.0 cannot be asked to exit). Use Exit in its tray menu and run this script again, or add -Force to stop it without saving.'
            }
            Write-Warning 'Stopping WindowSlu without letting it save (-Force).'
            $still | Stop-Process -Force
            $still | Wait-Process -Timeout 10 -ErrorAction SilentlyContinue
        }
    }
    $profileBefore = Get-ProfileHashes

    # 3) Back up the previous files, then copy the new ones.
    New-Item -ItemType Directory -Path $InstallDirectory -Force | Out-Null
    $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    $backup = Join-Path $InstallDirectory ('backup\' + $stamp)
    $previous = @(Get-ChildItem -LiteralPath $InstallDirectory -Force | Where-Object { $_.Name -ne 'backup' -and $_.Name -ne 'install-receipt.json' })
    $previousVersion = $(if (Test-Path -LiteralPath $targetExe) { (Get-Item -LiteralPath $targetExe).VersionInfo.ProductVersion } else { $null })
    if ($previous.Count) {
        New-Item -ItemType Directory -Path $backup -Force | Out-Null
        foreach ($item in $previous) { Move-Item -LiteralPath $item.FullName -Destination $backup }
    }
    $files = @()
    try {
        foreach ($file in Get-ChildItem -LiteralPath $sourceDir -Recurse -File) {
            $relative = $file.FullName.Substring($sourceDir.TrimEnd('\').Length + 1)
            $destination = Join-Path $InstallDirectory $relative
            New-Item -ItemType Directory -Path (Split-Path -Parent $destination) -Force | Out-Null
            Copy-Item -LiteralPath $file.FullName -Destination $destination -Force
            $expected = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
            $actual = (Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash
            if ($expected -ne $actual) { throw "Copied file hash mismatch: $relative" }
            $files += [pscustomobject]@{ name = $relative; sha256 = $actual }
        }
    }
    catch {
        # Put the previous version back so the shortcuts keep working.
        Get-ChildItem -LiteralPath $InstallDirectory -Force | Where-Object { $_.Name -ne 'backup' -and $_.Name -ne 'install-receipt.json' } | Remove-Item -Recurse -Force
        if (Test-Path -LiteralPath $backup) { Get-ChildItem -LiteralPath $backup -Force | Move-Item -Destination $InstallDirectory }
        throw
    }

    # 4) Shortcuts: Start menu always; desktop when one exists or -DesktopShortcut.
    $shortcuts = @()
    $startMenu = Join-Path ([Environment]::GetFolderPath('Programs')) 'WindowSlu.lnk'
    $shortcuts += Set-Shortcut $startMenu $targetExe
    $desktop = Join-Path ([Environment]::GetFolderPath('Desktop')) 'WindowSlu.lnk'
    if ($DesktopShortcut -or (Test-Path -LiteralPath $desktop)) { $shortcuts += Set-Shortcut $desktop $targetExe }

    # 5) Start with Windows: keep it on, but for this copy.
    $runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
    $runValue = (Get-ItemProperty -Path $runKey -Name WindowSlu -ErrorAction SilentlyContinue).WindowSlu
    $runState = 'not registered (unchanged)'
    if ($runValue) {
        $wanted = '"' + $targetExe + '"'
        if ($runValue -ne $wanted) {
            Set-ItemProperty -Path $runKey -Name WindowSlu -Value $wanted
            $runState = "moved from $runValue to $wanted"
        }
        else { $runState = 'already this copy' }
    }

    # 6) The settings must be untouched by the installation.
    $profileAfter = Get-ProfileHashes
    foreach ($path in $profileBefore.Keys) {
        if ($profileAfter[$path] -ne $profileBefore[$path]) { throw "A settings file changed during installation: $path" }
    }

    $receipt = [pscustomobject]@{
        installedAt = [DateTimeOffset]::Now.ToString('o'); source = $sourceLabel; version = $newVersion; previousVersion = $previousVersion
        executable = $targetExe; backup = $(if ($previous.Count) { $backup } else { $null }); files = $files; shortcuts = $shortcuts
        startWithWindows = $runState; settingsUnchanged = $true
    }
    $receipt | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $InstallDirectory 'install-receipt.json') -Encoding UTF8

    Write-Host ''
    Write-Host "Installed WindowSlu $newVersion ($sourceLabel)"
    Write-Host "  Executable : $targetExe"
    if ($previousVersion) { Write-Host "  Previous   : $previousVersion (backup: $backup)" }
    foreach ($s in $shortcuts) { Write-Host "  Shortcut   : $($s.path)" }
    Write-Host "  Startup    : $runState"
    Write-Host '  Settings   : %APPDATA%\WindowSlu unchanged'

    if ($Launch) { Start-Process -FilePath $targetExe -WorkingDirectory $InstallDirectory | Out-Null }
}
finally {
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
