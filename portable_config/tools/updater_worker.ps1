param(
    [Parameter(Mandatory=$true)][ValidateSet("check","install")][string]$Action,
    [string]$AppDir,
    [string]$ReopenFile = "",
    [int]$CurrentPid = 0
)

$ErrorActionPreference = "Stop"
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$Owner = "49ylp"
$Repo = "Solo-Player"
$Branch = "main"

if (-not $AppDir) {
    $AppDir = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
}

$PortableConfig = Join-Path $AppDir "portable_config"
$VersionFile = Join-Path $PortableConfig "version.json"
$ConfigFile = Join-Path $PortableConfig "script-opts\updater_config.json"

function Read-JsonFile($path) {
    if (Test-Path $path) {
        try {
            $raw = Get-Content $path -Raw -Encoding UTF8
            if ($raw) { return ($raw | ConvertFrom-Json) }
        } catch {}
    }
    return $null
}

function Write-JsonFile($path, $obj) {
    $dir = Split-Path -Parent $path
    if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
    $obj | ConvertTo-Json -Depth 6 | Set-Content -Path $path -Encoding UTF8
}

function Get-GitHubToken($cfg) {
    if ($cfg -and $cfg.github_token -and $cfg.github_token.Trim() -ne "") {
        return $cfg.github_token.Trim()
    }
    try {
        $git = Get-Command git -ErrorAction SilentlyContinue
        if ($git) {
            $psi = New-Object System.Diagnostics.ProcessStartInfo
            $psi.FileName = $git.Source
            $psi.Arguments = "credential fill"
            $psi.UseShellExecute = $false
            $psi.RedirectStandardInput = $true
            $psi.RedirectStandardOutput = $true
            $psi.RedirectStandardError = $true
            $psi.CreateNoWindow = $true
            $p = [System.Diagnostics.Process]::Start($psi)
            $p.StandardInput.Write("protocol=https`nhost=github.com`n`n")
            $p.StandardInput.Close()
            $out = $p.StandardOutput.ReadToEnd()
            $p.WaitForExit(3000) | Out-Null
            foreach ($line in ($out -split "`n")) {
                if ($line -match "^password=(.+)$") {
                    return $Matches[1].Trim()
                }
            }
        }
    } catch {}
    return $null
}

function Invoke-GhApi($uri, $token) {
    $headers = @{
        "User-Agent" = "SoloPlayer-Updater"
        "Accept" = "application/vnd.github+json"
    }
    if ($token) {
        $headers["Authorization"] = "Bearer $token"
    }
    return Invoke-RestMethod -Uri $uri -Headers $headers -Method Get -TimeoutSec 15
}

$cfg = Read-JsonFile $ConfigFile
$ver = Read-JsonFile $VersionFile

$localSha = if ($ver -and $ver.commit_sha) { [string]$ver.commit_sha } else { "" }
$localRelUpdated = if ($ver -and $ver.release_updated_at) { [string]$ver.release_updated_at } else { "" }
$localBuiltAt = if ($ver -and $ver.built_at) { [string]$ver.built_at } else { "" }
$localTag = if ($ver -and $ver.tag) { [string]$ver.tag } else { "v1.0.0" }

# First try unauthenticated (works if repo is Public), then try token if 404/401
$usedToken = $null
$commitInfo = $null
$releaseInfo = $null

try {
    $commitInfo = Invoke-GhApi "https://api.github.com/repos/$Owner/$Repo/commits/$Branch" $null
    try { $releaseInfo = Invoke-GhApi "https://api.github.com/repos/$Owner/$Repo/releases/latest" $null } catch {}
} catch {
    $token = Get-GitHubToken $cfg
    if (-not $token) {
        @{
            status = "auth_required"
            message = "Repository is private or unreachable without authentication."
            auto_update = ($cfg -and $cfg.auto_update -eq $true)
        } | ConvertTo-Json -Compress
        exit 0
    }
    $usedToken = $token
    try {
        $commitInfo = Invoke-GhApi "https://api.github.com/repos/$Owner/$Repo/commits/$Branch" $usedToken
        try { $releaseInfo = Invoke-GhApi "https://api.github.com/repos/$Owner/$Repo/releases/latest" $usedToken } catch {}
    } catch {
        @{
            status = "error"
            message = $_.Exception.Message
            auto_update = ($cfg -and $cfg.auto_update -eq $true)
        } | ConvertTo-Json -Compress
        exit 0
    }
}

$remoteSha = if ($commitInfo -and $commitInfo.sha) { [string]$commitInfo.sha } else { "" }
$commitMsg = ""
if ($commitInfo -and $commitInfo.commit -and $commitInfo.commit.message) {
    $commitMsg = (($commitInfo.commit.message -split "`n")[0]).Trim()
    if ($commitMsg.Length -gt 70) { $commitMsg = $commitMsg.Substring(0, 70) + "..." }
}

$setupAsset = $null
$zipAsset = $null
$remoteRelUpdated = ""
$remoteTag = $localTag

if ($releaseInfo) {
    if ($releaseInfo.tag_name) { $remoteTag = [string]$releaseInfo.tag_name }
    foreach ($a in $releaseInfo.assets) {
        if ($a.name -eq "Solo-Player-Setup.exe") { $setupAsset = $a }
        elseif ($a.name -like "*.zip") { $zipAsset = $a }
    }
    if ($setupAsset -and $setupAsset.updated_at) { $remoteRelUpdated = [string]$setupAsset.updated_at }
    elseif ($zipAsset -and $zipAsset.updated_at) { $remoteRelUpdated = [string]$zipAsset.updated_at }
}

$hasReleaseUpdate = $false
if ($remoteRelUpdated -ne "") {
    if ($localRelUpdated -ne "" -and $remoteRelUpdated -ne $localRelUpdated) {
        $hasReleaseUpdate = $true
    } elseif ($localRelUpdated -eq "" -and $localBuiltAt -ne "") {
        try {
            $dtRemote = [DateTimeOffset]::Parse($remoteRelUpdated)
            $dtBuilt = [DateTimeOffset]::Parse($localBuiltAt)
            if ($dtRemote -gt $dtBuilt) { $hasReleaseUpdate = $true }
        } catch {}
    } elseif ($localRelUpdated -eq "" -and $localSha -eq "") {
        $hasReleaseUpdate = $true
    }
}
$hasCommitUpdate = ($remoteSha -ne "" -and $remoteSha -ne $localSha)
$updateAvailable = ($hasReleaseUpdate -or $hasCommitUpdate)

if ($Action -eq "check") {
    $kind = "none"
    if ($hasReleaseUpdate) { $kind = "release" }
    elseif ($hasCommitUpdate) { $kind = "files" }

    @{
        status = if ($updateAvailable) { "update_available" } else { "up_to_date" }
        update_kind = $kind
        local_sha = $localSha
        remote_sha = $remoteSha
        local_release_updated = $localRelUpdated
        remote_release_updated = $remoteRelUpdated
        tag = $remoteTag
        commit_message = $commitMsg
        auto_update = ($cfg -and $cfg.auto_update -eq $true)
    } | ConvertTo-Json -Compress
    exit 0
}

# --- ACTION: INSTALL ---
if (-not $updateAvailable) {
    @{ status = "up_to_date"; message = "Already on latest version." } | ConvertTo-Json -Compress
    exit 0
}

$isInstalled = (Test-Path (Join-Path $AppDir "unins000.exe"))
$dlDir = Join-Path $env:TEMP ("SoloPlayerUpdate_" + [Guid]::NewGuid().ToString("N").Substring(0, 8))
New-Item -ItemType Directory -Path $dlDir -Force | Out-Null

function Download-Asset($asset, $destPath, $token) {
    $headers = @{ "User-Agent" = "SoloPlayer-Updater" }
    $uri = $asset.browser_download_url
    if ($token) {
        $headers["Authorization"] = "Bearer $token"
        $headers["Accept"] = "application/octet-stream"
        $uri = $asset.url
    }
    Invoke-WebRequest -Uri $uri -Headers $headers -OutFile $destPath -TimeoutSec 600 -UseBasicParsing
}

$targetExe = if (Test-Path (Join-Path $AppDir "SoloPlayer.exe")) {
    Join-Path $AppDir "SoloPlayer.exe"
} else {
    Join-Path $AppDir "mpv.exe"
}

$newVersionObj = @{
    tag = $remoteTag
    commit_sha = $remoteSha
    release_updated_at = if ($remoteRelUpdated -ne "") { $remoteRelUpdated } else { $localRelUpdated }
}

if ($hasReleaseUpdate -and $isInstalled -and $setupAsset) {
    $setupDl = Join-Path $dlDir "Solo-Player-Setup.exe"
    Download-Asset $setupAsset $setupDl $usedToken

    # Launch detached swapper that waits for current mpv/SoloPlayer to exit, installs silently, stamps version.json, and relaunches
    $runner = Join-Path $dlDir "apply_update.ps1"
    $safeReopen = if ($ReopenFile -and (Test-Path $ReopenFile)) { $ReopenFile.Replace('"', '') } else { "" }
    $scriptBody = @"
`$ErrorActionPreference = 'SilentlyContinue'
if ($CurrentPid -gt 0) {
    try { Wait-Process -Id $CurrentPid -Timeout 15 } catch {}
}
Start-Sleep -Milliseconds 600
Start-Process -FilePath `"$setupDl`" -ArgumentList '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS' -Wait
$($newVersionObj | ConvertTo-Json -Compress) | Set-Content -Path `"$VersionFile`" -Encoding UTF8
`$reopen = `"$safeReopen`"
if (`$reopen -ne '') { Start-Process -FilePath `"$targetExe`" -ArgumentList (`'"`' + `$reopen + `'"`') }
else { Start-Process -FilePath `"$targetExe`" }
Remove-Item -Path `"$dlDir`" -Recurse -Force
"@
    Set-Content -Path $runner -Value $scriptBody -Encoding UTF8
    Start-Process -FilePath "powershell.exe" -ArgumentList "-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File `"$runner`"" -WindowStyle Hidden
    @{ status = "installing"; mode = "installer"; message = "Installing Solo Player update..." } | ConvertTo-Json -Compress
    exit 0
}
else {
    # Portable release ZIP OR GitHub main files zipball update
    $zipDl = Join-Path $dlDir "update.zip"
    if ($hasReleaseUpdate -and $zipAsset) {
        Download-Asset $zipAsset $zipDl $usedToken
    } else {
        $headers = @{ "User-Agent" = "SoloPlayer-Updater" }
        if ($usedToken) { $headers["Authorization"] = "Bearer $usedToken" }
        Invoke-WebRequest -Uri "https://api.github.com/repos/$Owner/$Repo/zipball/$Branch" -Headers $headers -OutFile $zipDl -TimeoutSec 300 -UseBasicParsing
    }

    $extractDir = Join-Path $dlDir "extracted"
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [System.IO.Compression.ZipFile]::ExtractToDirectory($zipDl, $extractDir)

    # Locate folder containing portable_config inside extracted archive
    $subRoot = Get-ChildItem -Path $extractDir -Directory | Select-Object -First 1
    $srcBase = if ($subRoot -and (Test-Path (Join-Path $subRoot.FullName "portable_config"))) { $subRoot.FullName } else { $extractDir }

    $runner = Join-Path $dlDir "apply_zip_update.ps1"
    $safeReopen = if ($ReopenFile -and (Test-Path $ReopenFile)) { $ReopenFile.Replace('"', '') } else { "" }
    $scriptBody = @"
`$ErrorActionPreference = 'SilentlyContinue'
if ($CurrentPid -gt 0) {
    try { Wait-Process -Id $CurrentPid -Timeout 15 } catch {}
}
Start-Sleep -Milliseconds 600

# Copy updated binaries if present in release zip
foreach (`$f in @('SoloPlayer.exe', 'mpv.exe', 'SoloEditor.exe', 'ffmpeg.exe', 'd3dcompiler_43.dll', 'vulkan-1.dll', 'README.md')) {
    `$srcF = Join-Path `"$srcBase`" `$f
    if (Test-Path `$srcF) {
        if (`$f -eq 'mpv.exe' -and (Test-Path `"$AppDir\SoloPlayer.exe`") -and -not (Test-Path `"$srcBase\SoloPlayer.exe`")) {
            Copy-Item `$srcF `"$AppDir\SoloPlayer.exe`" -Force
        }
        Copy-Item `$srcF (Join-Path `"$AppDir`" `$f) -Force
    }
}

# Sync portable_config while preserving user state JSONs & caches
`$srcCfg = Join-Path `"$srcBase`" 'portable_config'
if (Test-Path `$srcCfg) {
    `$preserve = @('controls_hidden.json', 'audio_mixer_profiles.json', 'seek_step.json', 'updater_config.json')
    Get-ChildItem -Path `$srcCfg -Recurse -File | ForEach-Object {
        `$rel = `$_.FullName.Substring(`$srcCfg.Length).TrimStart('\')
        if (`$rel -like 'cache\*' -or `$rel -like 'watch_later\*') { return }
        if (`$preserve -contains `$_.Name) {
            `$destCheck = Join-Path `"$PortableConfig`" `$rel
            if (Test-Path `$destCheck) { return }
        }
        `$dest = Join-Path `"$PortableConfig`" `$rel
        `$destDir = Split-Path -Parent `$dest
        if (-not (Test-Path `$destDir)) { New-Item -ItemType Directory -Path `$destDir -Force | Out-Null }
        Copy-Item `$_.FullName `$dest -Force
    }
}

$($newVersionObj | ConvertTo-Json -Compress) | Set-Content -Path `"$VersionFile`" -Encoding UTF8
`$reopen = `"$safeReopen`"
if (`$reopen -ne '') { Start-Process -FilePath `"$targetExe`" -ArgumentList (`'"`' + `$reopen + `'"`') }
else { Start-Process -FilePath `"$targetExe`" }
Remove-Item -Path `"$dlDir`" -Recurse -Force
"@
    Set-Content -Path $runner -Value $scriptBody -Encoding UTF8
    Start-Process -FilePath "powershell.exe" -ArgumentList "-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File `"$runner`"" -WindowStyle Hidden
    @{ status = "installing"; mode = "portable_zip"; message = "Applying Solo Player update..." } | ConvertTo-Json -Compress
    exit 0
}
