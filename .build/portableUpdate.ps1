# This file is shipped in the portable Windows ZIP. It must run on Windows PowerShell 5.1.
param([string]$Request)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem

function Test-PortablePayloadPath([string]$path) {
    foreach ($part in $path.Split('/')) {
        if (!$part -or $part -match '[<>:"\\|?*\x00-\x1f]|[. ]$|^(CON|PRN|AUX|NUL|COM[0-9\u00b9\u00b2\u00b3]|LPT[0-9\u00b9\u00b2\u00b3])(\.|$)') {
            return $false
        }
    }

    # Config, songs, profiles, databases, playlists and other user data are not payload.
    return $path -match '^(libs|dotnet|Website|Themes|PartyModes|Languages|BackgroundMusic|Cover|Fonts|Graphics|Licenses|Sounds)/.+' -or
           $path -match '^(Vocaluxe\.(exe|dll|pdb|ico|runtimeconfig\.json|deps\.json|Update\.ps1)|LICENSE\.txt|Readme\.txt|RequiredSkinElements\.xml)$'
}

function Get-PortableFilePath([string]$root, [string]$relative) {
    $target = $root
    foreach ($part in $relative.Split('/')) {
        $target = Join-Path $target $part
        try {
            if ([IO.File]::GetAttributes($target) -band [IO.FileAttributes]::ReparsePoint) {
                throw "Update path is a symlink or junction: $target"
            }
        } catch [IO.FileNotFoundException], [IO.DirectoryNotFoundException] {
            # New files do not yet have attributes.
        }
    }
    return $target
}

function Get-PortableFileTable($manifest) {
    $files = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($file in $manifest.Files) {
        if (!(Test-PortablePayloadPath $file.Path) -or $file.Hash -notmatch '^[0-9a-f]{64}$') {
            throw "Invalid payload entry: $($file.Path)"
        }
        $files.Add($file.Path, $file.Hash)
    }
    foreach ($required in @('Vocaluxe.exe', 'Vocaluxe.dll', 'Vocaluxe.Update.ps1')) {
        if (!$files.ContainsKey($required)) { throw "Missing package file: $required" }
    }
    return ,$files
}

function Install-PortablePackage([string]$root, [string]$archive, [string]$stage, $expected) {
    $marker = 'Vocaluxe.Update.json'
    $installedMarker = Get-PortableFilePath $root $marker
    $old = Get-Content -LiteralPath $installedMarker -Encoding UTF8 -Raw | ConvertFrom-Json
    $payload = [IO.Directory]::CreateDirectory((Join-Path $stage 'payload')).FullName
    $rollback = [IO.Directory]::CreateDirectory((Join-Path $stage 'rollback')).FullName
    $zip = [IO.Compression.ZipFile]::OpenRead($archive)
    try {
        $entries = [Collections.Generic.Dictionary[string,IO.Compression.ZipArchiveEntry]]::new([StringComparer]::OrdinalIgnoreCase)
        foreach ($entry in $zip.Entries) {
            $path = $entry.FullName.Replace('\', '/')
            if ($path -eq $marker -or (Test-PortablePayloadPath $path)) { $entries.Add($path, $entry) }
        }

        $newMarker = Join-Path $payload $marker
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entries[$marker], $newMarker)
        $new = Get-Content -LiteralPath $newMarker -Encoding UTF8 -Raw | ConvertFrom-Json
        if ($new.Schema -ne 1 -or $old.Schema -ne 1 -or $new.Channel -ne $old.Channel -or
            $new.Architecture -ne $old.Architecture -or $new.Tag -cne $expected.Tag) {
            throw 'The package does not match this release channel or architecture.'
        }
        if ($new.Channel -eq 'nightly') {
            if ($new.Build -ne $expected.Build -or $new.Attempt -ne $expected.Attempt -or
                $new.Build -lt $old.Build -or ($new.Build -eq $old.Build -and $new.Attempt -le $old.Attempt)) {
                throw 'The Nightly package is not newer than this installation or does not match the release.'
            }
        } elseif ($new.Channel -ne 'stable' -or [version]($new.Tag -replace '^v', '') -le [version]($old.Tag -replace '^v', '')) {
            throw 'The stable package is not newer than this installation.'
        }

        $oldFiles = Get-PortableFileTable $old
        $newFiles = Get-PortableFileTable $new
        foreach ($path in $newFiles.Keys) {
            $file = Get-PortableFilePath $payload $path
            [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($file)) | Out-Null
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entries[$path], $file)
            if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $newFiles[$path]) {
                throw "Package file hash mismatch: $path"
            }
        }
    } finally {
        $zip.Dispose()
    }

    $paths = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $paths.UnionWith($oldFiles.Keys)
    $paths.UnionWith($newFiles.Keys)
    $changes = [Collections.Generic.List[object]]::new()
    foreach ($path in $paths) {
        $target = Get-PortableFilePath $root $path
        if ([IO.Directory]::Exists($target)) { throw "A directory occupies the update path: $path" }
        $exists = [IO.File]::Exists($target)
        $hasNewFile = $newFiles.ContainsKey($path)
        if ($exists) {
            $actual = (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash
            if ($hasNewFile -and $actual -eq $newFiles[$path]) { continue }
            if (!$oldFiles.ContainsKey($path) -or $actual -ne $oldFiles[$path]) {
                if ($path -match '^(libs|dotnet|Website)/|^Vocaluxe\.(exe|dll|runtimeconfig\.json|deps\.json|Update\.ps1)$') {
                    throw "A locally modified program file prevents the update: $path"
                }
                Write-Warning "Keeping the locally modified file: $path"
                continue
            }
        } elseif (!$hasNewFile) {
            continue
        }
        $changes.Add(@{ Path = $path; HadOriginal = $exists; HasReplacement = $hasNewFile })
    }
    # Record the installed version only after every other change has succeeded.
    $changes.Add(@{ Path = $marker; HadOriginal = $true; HasReplacement = $true })

    $started = [Collections.Generic.List[object]]::new()
    try {
        foreach ($change in $changes) {
            $target = Get-PortableFilePath $root $change.Path
            $backup = Get-PortableFilePath $rollback $change.Path
            $change.Moved = $false
            $change.Replaced = $false
            $started.Add($change)
            if ($change.HadOriginal) {
                [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($backup)) | Out-Null
                [IO.File]::Move($target, $backup)
                $change.Moved = $true
            }
            if ($change.HasReplacement) {
                [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target)) | Out-Null
                [IO.File]::Move((Get-PortableFilePath $payload $change.Path), $target)
                $change.Replaced = $true
            }
        }
    } catch {
        $failure = $_
        $rollbackErrors = @()
        for ($i = $started.Count - 1; $i -ge 0; $i--) {
            $change = $started[$i]
            try {
                $target = Get-PortableFilePath $root $change.Path
                if ($change.Replaced) { [IO.File]::Delete($target) }
                if ($change.Moved) { [IO.File]::Move((Get-PortableFilePath $rollback $change.Path), $target) }
            } catch {
                $rollbackErrors += $_
            }
        }
        if ($rollbackErrors.Count) {
            [IO.File]::WriteAllText((Join-Path $stage 'RollbackFailed.txt'), "$failure`n$($rollbackErrors -join "`n")")
            throw "Update and rollback failed. Backups are in $rollback. $failure"
        }
        throw $failure
    }
}

if (!$Request) { return }

$job = Get-Content -LiteralPath $Request -Encoding UTF8 -Raw | ConvertFrom-Json
$root = $job.Root
$mutex = [Threading.Mutex]::new($false, $job.Mutex)
$owned = $false
$restart = $true
$stage = $null
try {
    $parent = Get-Process -Id $job.ProcessId -ErrorAction SilentlyContinue
    if ($parent -and !$parent.WaitForExit(15000)) { throw 'Vocaluxe did not exit in time.' }
    try {
        $owned = $mutex.WaitOne(5000)
    } catch [Threading.AbandonedMutexException] {
        $owned = $true
    }
    if (!$owned) { throw 'Another instance of Vocaluxe is still running.' }
    if ([IO.File]::GetAttributes($root) -band [IO.FileAttributes]::ReparsePoint) {
        throw 'The portable installation directory is a symlink or junction.'
    }

    $stage = [IO.Directory]::CreateDirectory((Join-Path $root ('Vocaluxe.Update-' + [guid]::NewGuid().ToString('N')))).FullName
    $archive = Join-Path $stage 'update.zip'
    Write-Host "Downloading Vocaluxe $($job.Tag)..."
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    $ProgressPreference = 'SilentlyContinue'
    Invoke-WebRequest -UseBasicParsing -Uri $job.Url -OutFile $archive -TimeoutSec 300
    if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $job.Hash) {
        throw 'The downloaded ZIP does not match the GitHub release digest.'
    }

    Write-Host 'Installing update...'
    Install-PortablePackage $root $archive $stage $job
    Write-Host 'Update installed.'
} catch {
    $restart = $owned -and (!$stage -or ![IO.File]::Exists((Join-Path $stage 'RollbackFailed.txt')))
    $message = "Vocaluxe update failed: $_"
    Write-Warning $message
    try {
        [IO.File]::AppendAllText((Get-PortableFilePath $root 'Vocaluxe.Update.log'), "$(Get-Date -Format o) $message$([Environment]::NewLine)")
    } catch {
        Write-Warning "Could not write update log: $_"
    }
} finally {
    if ($stage -and $restart) {
        try { [IO.Directory]::Delete($stage, $true) } catch { Write-Warning "Could not remove update staging directory: $_" }
    }
    if ($owned) { $mutex.ReleaseMutex() }
    $mutex.Dispose()
}

if ($restart) {
    try {
        $env:VOCALUXE_UPDATE_RESTART = $job.Restart
        Start-Process -FilePath (Join-Path $root 'Vocaluxe.exe') -WorkingDirectory $job.WorkingDirectory
    } catch {
        Write-Warning "Could not restart Vocaluxe: $_"
        Start-Sleep -Seconds 5
    }
} else {
    Start-Sleep -Seconds 5
}
Remove-Item -LiteralPath $Request, $PSCommandPath -ErrorAction Continue
[IO.Directory]::Delete([IO.Path]::GetDirectoryName($Request))
