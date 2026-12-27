# Run with Windows PowerShell 5.1 to exercise the actual installation helper.
. "$PSScriptRoot\..\..\.build\portableUpdate.ps1"

function Set-TestFile([string]$folder, [string]$name, [string]$content) {
    $path = Join-Path $folder $name
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path)) | Out-Null
    [IO.File]::WriteAllText($path, $content)
}

function Assert-TestFile([string]$folder, [string]$name, [string]$content) {
    if ([IO.File]::ReadAllText((Join-Path $folder $name)) -cne $content) {
        throw "Unexpected file content: $name"
    }
}

function New-TestPackage([string]$folder, [string]$version, [int]$build, [string[]]$files) {
    $payload = @(foreach ($file in $files) {
        Set-TestFile $folder $file $version
        @{ Path = $file; Hash = (Get-FileHash -LiteralPath (Join-Path $folder $file)).Hash }
    })
    $manifest = @{ Schema = 1; Tag = 'Nightly'; Channel = 'nightly'; Architecture = 'x64'; Build = $build; Attempt = 1; Files = $payload }
    Set-TestFile $folder 'Vocaluxe.Update.json' ($manifest | ConvertTo-Json -Depth 4)
}

$fixture = Join-Path ([IO.Path]::GetTempPath()) ('VocaluxePortableTest-' + [guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($fixture) | Out-Null
try {
    $installed = Join-Path $fixture 'Current build'
    $package = Join-Path $fixture 'New build'
    $oldFiles = @('Vocaluxe.exe', 'Vocaluxe.dll', 'Vocaluxe.Update.ps1', 'Themes/Customizable.xml', 'libs/old.dll')
    $newFiles = @('Vocaluxe.exe', 'Vocaluxe.dll', 'Vocaluxe.Update.ps1', 'Themes/Customizable.xml', 'libs/new.dll')
    New-TestPackage $installed 'old' 10 $oldFiles
    New-TestPackage $package 'new' 11 $newFiles

    $userFiles = @('Config.xml', 'Highscores.sqlite', 'Songs/custom.txt', 'Profiles/guest1.xml', 'Playlists/party.xml', 'Themes/Customizable.xml')
    foreach ($file in $userFiles) {
        Set-TestFile $installed $file 'user data'
    }
    # Some files (such as guest profiles) are present in the ZIP but must not be copied by the updater.
    Set-TestFile $package 'Profiles/guest1.xml' 'bundled profile'

    $archive = Join-Path $fixture 'update.zip'
    [IO.Compression.ZipFile]::CreateFromDirectory($package, $archive)
    $expected = @{ Tag = 'Nightly'; Build = 11; Attempt = 1 }

    # Force a failure at the final marker replacement, after the payload files have been moved.
    $marker = Join-Path $installed 'Vocaluxe.Update.json'
    $locked = [IO.File]::Open($marker, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::Read)
    try {
        $failed = $false
        try {
            Install-PortablePackage $installed $archive (Join-Path $fixture 'stage-failure') $expected
        } catch {
            if ((@($_.Exception.Message, $_.Exception.InnerException.Message) -join ' ') -notmatch '(?i)Move|Vocaluxe\.Update\.json') { throw }
            $failed = $true
        }
        if (!$failed) { throw 'Expected the locked marker to prevent installation.' }
    } finally {
        $locked.Dispose()
    }
    Assert-TestFile $installed 'Vocaluxe.exe' 'old'
    Assert-TestFile $installed 'Vocaluxe.dll' 'old'
    Assert-TestFile $installed 'libs/old.dll' 'old'
    if (Test-Path -LiteralPath (Join-Path $installed 'libs/new.dll')) { throw 'Rollback left a new file behind.' }

    Install-PortablePackage $installed $archive (Join-Path $fixture 'stage-success') $expected
    Assert-TestFile $installed 'Vocaluxe.exe' 'new'
    Assert-TestFile $installed 'Vocaluxe.dll' 'new'
    Assert-TestFile $installed 'libs/new.dll' 'new'
    if (Test-Path -LiteralPath (Join-Path $installed 'libs/old.dll')) { throw 'The obsolete library was not removed.' }
    foreach ($file in $userFiles) {
        Assert-TestFile $installed $file 'user data'
    }
    if ((Get-Content -LiteralPath $marker -Raw | ConvertFrom-Json).Build -ne 11) { throw 'The installed build was not recorded.' }
    Write-Host 'Portable update: installation, user file preservation and rollback passed.'
} finally {
    [IO.Directory]::Delete($fixture, $true)
}
