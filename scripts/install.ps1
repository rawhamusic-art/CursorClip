param(
    [switch]$NoAutoStart,
    [switch]$NoLaunch,
    [switch]$SkipOnnxModels
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
$installRoot = Join-Path $env:LOCALAPPDATA "CursorClip"
$appDir = Join-Path $installRoot "app"
$stagingDir = "$appDir.staging"
$prevDir = "$appDir.prev"
$exePath = Join-Path $appDir "CursorClip.App.exe"
$settingsPath = Join-Path $installRoot "settings.json"

function Stop-CursorClip {
    Get-Process -Name "CursorClip.App" -ErrorAction SilentlyContinue | ForEach-Object {
        $_.CloseMainWindow() | Out-Null
        if (-not $_.WaitForExit(2000)) {
            $_ | Stop-Process -Force
        }
    }
    Start-Sleep -Milliseconds 300
}

function Backup-UserData {
    $files = @("history.db", "history.db-wal", "history.db-shm", "key.dpapi", "settings.json")
    $existing = $files | Where-Object { Test-Path (Join-Path $installRoot $_) }
    if (-not $existing) { return }

    $backupsRoot = Join-Path $installRoot "backups"
    $stamp = Get-Date -Format "yyyyMMdd-HHmmss"
    $dest = Join-Path $backupsRoot "pre-update-$stamp"
    New-Item -ItemType Directory -Force -Path $dest | Out-Null
    foreach ($name in $existing) {
        Copy-Item -Path (Join-Path $installRoot $name) -Destination (Join-Path $dest $name) -Force
    }

    # Retain only the 3 most recent pre-update backups
    Get-ChildItem -Path $backupsRoot -Directory -Filter "pre-update-*" -ErrorAction SilentlyContinue |
        Sort-Object Name -Descending |
        Select-Object -Skip 3 |
        Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
}

# 1. Build UI and stage publish BEFORE stopping any running CursorClip instance
Write-Host "==> 1. Building Liquid Glass UI..."
Push-Location (Join-Path $repoRoot "src\CursorClip.Ui")
try {
    & pnpm build
    if ($LASTEXITCODE -ne 0) { throw "UI build failed with exit code $LASTEXITCODE" }
} finally {
    Pop-Location
}

Write-Host "==> 2. Publishing self-contained win-x64 build to staging directory $stagingDir ..."
if (Test-Path $stagingDir) { Remove-Item -Path $stagingDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $stagingDir | Out-Null
try {
    & (Join-Path $PSScriptRoot "dotnet.ps1") publish (Join-Path $repoRoot "src\CursorClip.App\CursorClip.App.csproj") `
        --configuration Release --runtime win-x64 --self-contained true `
        -p:PublishReadyToRun=true `
        --output $stagingDir
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }

    if (-not (Test-Path (Join-Path $stagingDir "CursorClip.App.exe"))) {
        throw "Staged output is missing CursorClip.App.exe"
    }
    if (-not (Test-Path (Join-Path $stagingDir "ui-dist\index.html"))) {
        throw "Staged output is missing ui-dist\index.html"
    }
} catch {
    Remove-Item -Path $stagingDir -Recurse -Force -ErrorAction SilentlyContinue
    throw
}

if (-not $SkipOnnxModels) {
    Write-Host "==> 3. Ensuring PP-OCRv6 Small ONNX models in $installRoot\ocr-models\v6 ..."
    $v6Dir = Join-Path $installRoot "ocr-models\v6"
    New-Item -ItemType Directory -Force -Path $v6Dir | Out-Null
    $models = @(
        @{
            Name = "PP-OCRv6_det_small.onnx"
            Url  = "https://www.modelscope.cn/models/RapidAI/RapidOCR/resolve/v3.10.0/onnx/PP-OCRv6/det/PP-OCRv6_det_small.onnx"
            Sha  = "090f04abcd9d9a7498bc4ebf677e4cb9bdce1fe4197ddb7e529f1ef44e1ff94f"
        },
        @{
            Name = "PP-OCRv6_rec_small.onnx"
            Url  = "https://www.modelscope.cn/models/RapidAI/RapidOCR/resolve/v3.10.0/onnx/PP-OCRv6/rec/PP-OCRv6_rec_small.onnx"
            Sha  = "6f327246b50388f3c176ae304bd95767ea6dc0c9ae92153ef8cbe210b3c14884"
        },
        @{
            Name = "ppocrv6_small_dict.txt"
            Url  = "https://www.modelscope.cn/models/RapidAI/RapidOCR/resolve/v3.10.0/paddle/PP-OCRv6/rec/PP-OCRv6_rec_small/ppocrv6_dict.txt"
            Sha  = "b5f2bfe2bdd9448429e3e82b51c789775d9b42f2403d082b00662eb77e401c5d"
        }
    )
    foreach ($m in $models) {
        $dest = Join-Path $v6Dir $m.Name
        $needsDownload = (-not (Test-Path $dest)) -or ((Get-Item $dest).Length -eq 0)
        if (-not $needsDownload -and $m.Sha) {
            $existingHash = (Get-FileHash -Path $dest -Algorithm SHA256).Hash.ToLowerInvariant()
            if ($existingHash -ne $m.Sha) {
                Write-Host "    Existing $($m.Name) failed SHA-256 check; re-downloading..."
                $needsDownload = $true
            }
        }
        if ($needsDownload) {
            Write-Host "    Downloading $($m.Name)..."
            $tmp = "$dest.part"
            & curl.exe -fSL $m.Url -o $tmp
            if ($LASTEXITCODE -ne 0) { throw "Failed to download $($m.Name)" }
            if ($m.Sha) {
                $actual = (Get-FileHash -Path $tmp -Algorithm SHA256).Hash.ToLowerInvariant()
                if ($actual -ne $m.Sha) {
                    Remove-Item $tmp -Force -ErrorAction SilentlyContinue
                    throw "SHA-256 mismatch for $($m.Name): $actual"
                }
            }
            Move-Item -Path $tmp -Destination $dest -Force
        }
    }
}

# 4. Stop running app, snapshot user data (DB + key + settings), and swap staged build with readiness verification & automatic rollback
Write-Host "==> 4. Stopping running CursorClip and snapshotting user data..."
Stop-CursorClip
Backup-UserData

$readyFile = Join-Path $installRoot "startup.ready"
$runKeyPath = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run"
$startMenuDir = Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs"
$shortcutPath = Join-Path $startMenuDir "CursorClip.lnk"
$hadPrev = $false
$promotedStaging = $false
$createdShortcut = $false
$settingsBackupTmp = $null
$modifiedSettings = $false
$modifiedRunKey = $false
$hadRunKey = $false
$prevRunValue = $null

function Retire-Directory {
    param([string]$Path)
    if (-not (Test-Path $Path)) { return }
    # Rename before recursive deletion so a partial cleanup can never block promotion/rollback or impersonate app.prev.
    $obsolete = "$appDir.obsolete.$([Guid]::NewGuid().ToString('N'))"
    Move-Item -Path $Path -Destination $obsolete -Force -ErrorAction Stop
    Remove-Item -Path $obsolete -Recurse -Force -ErrorAction SilentlyContinue
}

# Best-effort sweep of any previously retired app.obsolete.* directories
Get-ChildItem -Path $installRoot -Directory -Filter "app.obsolete.*" -ErrorAction SilentlyContinue |
    Remove-Item -Recurse -Force -ErrorAction SilentlyContinue

try {
    if (Test-Path $prevDir) {
        # Preserve an existing app.prev as the last verified-good rollback target if a prior update was interrupted.
        Write-Warning "Detected an interrupted previous update; preserving $prevDir as rollback target."
        $hadPrev = $true
        Retire-Directory -Path $appDir
    } elseif (Test-Path $appDir) {
        Move-Item -Path $appDir -Destination $prevDir -Force
        $hadPrev = $true
    }
    Move-Item -Path $stagingDir -Destination $appDir -Force
    $promotedStaging = $true

    Write-Host "==> 5. Creating Start Menu shortcut..."
    $hadShortcutBefore = Test-Path $shortcutPath
    $wshell = New-Object -ComObject WScript.Shell
    $shortcut = $wshell.CreateShortcut($shortcutPath)
    $shortcut.TargetPath = $exePath
    $shortcut.WorkingDirectory = $appDir
    $shortcut.IconLocation = (Join-Path $appDir "assets\icon.ico")
    $shortcut.Description = "CursorClip — Liquid Glass Clipboard Manager"
    $shortcut.Save()
    if (-not $hadShortcutBefore) { $createdShortcut = $true }

    if (-not $NoAutoStart) {
        Write-Host "==> 6. Registering Windows logon auto-start..."
        $existingRunProp = Get-ItemProperty -Path $runKeyPath -Name "CursorClip" -ErrorAction SilentlyContinue
        if ($null -ne $existingRunProp) {
            $hadRunKey = $true
            $prevRunValue = $existingRunProp.CursorClip
        }
        Set-ItemProperty -Path $runKeyPath -Name "CursorClip" -Value "`"$exePath`""
        $modifiedRunKey = $true

        # Sync LaunchAtWindowsStartup in settings.json using BOM-free UTF-8 only when needed
        if (Test-Path $settingsPath) {
            try {
                $rawJson = [System.IO.File]::ReadAllText($settingsPath, [System.Text.Encoding]::UTF8)
                $json = $rawJson | ConvertFrom-Json
                if ($json.LaunchAtWindowsStartup -ne $true) {
                    $settingsBackupTmp = "$settingsPath.pre-install.$([Guid]::NewGuid().ToString('N')).tmp"
                    Copy-Item -Path $settingsPath -Destination $settingsBackupTmp -Force

                    $json.LaunchAtWindowsStartup = $true
                    $tmpSettings = "$settingsPath.$([Guid]::NewGuid().ToString('N')).tmp"
                    $utf8NoBom = [System.Text.UTF8Encoding]::new($false)
                    [System.IO.File]::WriteAllText($tmpSettings, ($json | ConvertTo-Json -Depth 10), $utf8NoBom)
                    Move-Item -Path $tmpSettings -Destination $settingsPath -Force
                    $modifiedSettings = $true
                }
            } catch {
                Write-Warning "Could not update LaunchAtWindowsStartup in settings.json: $_"
            }
        }
    }

    if (Test-Path $readyFile) {
        Remove-Item -Path $readyFile -Force -ErrorAction SilentlyContinue
    }

    if (-not $NoLaunch) {
        Write-Host "==> 7. Starting CursorClip in system tray and waiting for startup readiness signal..."
        $launched = Start-Process -FilePath $exePath -WorkingDirectory $appDir -PassThru
        $deadline = (Get-Date).AddSeconds(25)
        $isReady = $false
        while ((Get-Date) -lt $deadline) {
            Start-Sleep -Milliseconds 200
            $launched.Refresh()
            if ($launched.HasExited) {
                throw "CursorClip.App exited prematurely during startup (exit code $($launched.ExitCode))."
            }
            if (Test-Path $readyFile) {
                try {
                    $ready = [System.IO.File]::ReadAllText($readyFile, [System.Text.Encoding]::UTF8) | ConvertFrom-Json
                    if ($ready -and ([int]$ready.pid -eq $launched.Id)) {
                        $liveProc = Get-Process -Id $launched.Id -ErrorAction SilentlyContinue
                        if ($liveProc -and -not $liveProc.HasExited) {
                            $isReady = $true
                            Write-Host "CursorClip is ready (PID: $($liveProc.Id), WorkingSet: $([Math]::Round($liveProc.WorkingSet64 / 1MB, 1)) MB)"
                            break
                        }
                    }
                } catch {
                    # Signal file may still be moving into place; retry until deadline.
                }
            }
        }
        if (-not $isReady) {
            throw "CursorClip.App did not signal startup readiness within 25 seconds."
        }
    } else {
        Write-Host "==> 7. Verifying installed build with isolated --smoke-test..."
        $smokeDir = Join-Path ([System.IO.Path]::GetTempPath()) "CursorClip_InstallSmoke_$([Guid]::NewGuid().ToString('N'))"
        try {
            & $exePath --smoke-test --data-dir $smokeDir
            if ($LASTEXITCODE -ne 0) {
                throw "CursorClip.App --smoke-test failed with exit code $LASTEXITCODE."
            }
        } finally {
            if (Test-Path $smokeDir) { Remove-Item -Path $smokeDir -Recurse -Force -ErrorAction SilentlyContinue }
        }
    }

    if ($hadPrev -and (Test-Path $prevDir)) {
        try {
            Retire-Directory -Path $prevDir
        } catch {
            Write-Warning "Could not retire previous installation directory ${prevDir}: $_"
        }
    }
    if ($settingsBackupTmp -and (Test-Path $settingsBackupTmp)) {
        Remove-Item -Path $settingsBackupTmp -Force -ErrorAction SilentlyContinue
    }
} catch {
    $originalError = $_
    Write-Warning "Update failed ($originalError); rolling back..."
    Stop-CursorClip
    if (Test-Path $readyFile) { Remove-Item -Path $readyFile -Force -ErrorAction SilentlyContinue }

    $rollbackWarnings = @()
    if ($modifiedSettings -and $settingsBackupTmp -and (Test-Path $settingsBackupTmp)) {
        try {
            Move-Item -Path $settingsBackupTmp -Destination $settingsPath -Force -ErrorAction Stop
        } catch {
            $rollbackWarnings += "Failed to restore settings.json from $settingsBackupTmp (backup preserved): $_"
        }
    } elseif (-not $modifiedSettings -and $settingsBackupTmp -and (Test-Path $settingsBackupTmp)) {
        Remove-Item -Path $settingsBackupTmp -Force -ErrorAction SilentlyContinue
    }

    if ($modifiedRunKey) {
        try {
            if ($hadRunKey) {
                Set-ItemProperty -Path $runKeyPath -Name "CursorClip" -Value $prevRunValue -ErrorAction Stop
            } else {
                Remove-ItemProperty -Path $runKeyPath -Name "CursorClip" -ErrorAction Stop
            }
        } catch {
            $rollbackWarnings += "Failed to restore Windows auto-start registry value: $_"
        }
    }

    if ($hadPrev -and (Test-Path $prevDir)) {
        $restoredPrev = $false
        try {
            Retire-Directory -Path $appDir
            Move-Item -Path $prevDir -Destination $appDir -Force -ErrorAction Stop
            $restoredPrev = $true
        } catch {
            $rollbackWarnings += "Failed to restore previous installation from $prevDir (preserved on disk): $_"
        }
        if ($restoredPrev -and -not $NoLaunch -and (Test-Path $exePath)) {
            try {
                Start-Process -FilePath $exePath -WorkingDirectory $appDir -ErrorAction Stop
            } catch {
                $rollbackWarnings += "Restored previous installation, but failed to relaunch ${exePath}: $_"
            }
        }
    } elseif ($promotedStaging -and -not $hadPrev) {
        # Clean up a failed fresh installation only when this invocation promoted staging and had no previous install.
        try {
            Retire-Directory -Path $appDir
        } catch {
            $rollbackWarnings += "Failed to remove failed fresh installation at ${appDir}: $_"
        }
        if ($createdShortcut -and (Test-Path $shortcutPath)) {
            Remove-Item -Path $shortcutPath -Force -ErrorAction SilentlyContinue
        }
    } elseif ($hadPrev) {
        $rollbackWarnings += "Previous installation directory $prevDir is unavailable; skipped destructive cleanup."
    } elseif (-not $NoLaunch -and (Test-Path $exePath)) {
        # Failure occurred before staging promotion; keep existing verified app intact and relaunch it.
        try {
            Start-Process -FilePath $exePath -WorkingDirectory $appDir -ErrorAction Stop
        } catch {
            $rollbackWarnings += "Preserved existing installation, but failed to relaunch ${exePath}: $_"
        }
    }

    if (Test-Path $stagingDir) { Remove-Item -Path $stagingDir -Recurse -Force -ErrorAction SilentlyContinue }
    foreach ($warn in $rollbackWarnings) {
        Write-Warning $warn
    }
    throw $originalError
}

Write-Host "==> Done! Installed at: $exePath"
