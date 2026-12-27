param(
    [Parameter(Mandatory)][string]$Archive,
    [Parameter(Mandatory)][ValidateSet('x64','x86')][string]$Architecture
)

. "$PSScriptRoot\portableUpdate.ps1"

$nightly = $env:GITHUB_REF -eq 'refs/heads/develop'
$tag = if ($nightly) { 'Nightly' } else { $env:GITHUB_REF_NAME }
if (!$nightly -and $tag -cnotmatch '^v?\d+\.\d+\.\d+(\.\d+)?$') {
    Write-Host 'No auto-update metadata will be added to this non-stable tagged release.'
    return
}

$archivePath = (Resolve-Path -LiteralPath $Archive).Path
$stage = [IO.Directory]::CreateTempSubdirectory('VocaluxePortablePack').FullName
try {
    $helper = Join-Path $stage 'Vocaluxe.Update.ps1'
    Copy-Item -LiteralPath "$PSScriptRoot\portableUpdate.ps1" -Destination $helper
    $zip = [IO.Compression.ZipFile]::OpenRead($archivePath)
    try {
        $hasher = [Security.Cryptography.SHA256]::Create()
        try {
            $files = @(foreach ($entry in $zip.Entries) {
                $path = $entry.FullName.Replace('\', '/')
                if (!(Test-PortablePayloadPath $path)) { continue }
                $stream = $entry.Open()
                try {
                    @{ Path = $path; Hash = [Convert]::ToHexString($hasher.ComputeHash($stream)) }
                } finally {
                    $stream.Dispose()
                }
            })
        } finally {
            $hasher.Dispose()
        }
    } finally {
        $zip.Dispose()
    }

    $files += @{ Path = 'Vocaluxe.Update.ps1'; Hash = (Get-FileHash -LiteralPath $helper -Algorithm SHA256).Hash }
    $manifest = @{
        Schema = 1
        Channel = if ($nightly) { 'nightly' } else { 'stable' }
        Tag = $tag
        Build = [long]$env:GITHUB_RUN_NUMBER
        Attempt = [int]$env:GITHUB_RUN_ATTEMPT
        Architecture = $Architecture
        Files = $files
    }
    [void](Get-PortableFileTable ([pscustomobject]$manifest))
    $manifest | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $stage 'Vocaluxe.Update.json') -Encoding utf8

    Push-Location -LiteralPath $stage
    try {
        7z a $archivePath Vocaluxe.Update.json Vocaluxe.Update.ps1
        if ($LASTEXITCODE -ne 0) { throw 'Could not add updater to the Windows ZIP.' }
    } finally {
        Pop-Location
    }
} finally {
    [IO.Directory]::Delete($stage, $true)
}
