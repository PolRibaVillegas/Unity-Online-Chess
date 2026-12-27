<#
.SYNOPSIS
Makes the zip that is sent to players, from the Windows build in client/Builds/UnityOnlineChess.
.EXAMPLE
.\tools\release\New-Release.ps1 -Address https://some-words.trycloudflare.com
#>
param(
    # The public address of the server, as the tunnel prints it.
    [Parameter(Mandatory = $true)]
    [string] $Address
)

$ErrorActionPreference = 'Stop'
$repository = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$build = Join-Path $repository 'client\Builds\UnityOnlineChess'

# Only https: a plain address reaches this PC or the local network, not a friend's home.
$Address = $Address.Trim().TrimEnd('/')
if ($Address -notmatch '^https://[A-Za-z0-9.-]+(:\d{1,5})?$') {
    throw "The address must look like https://some-words.trycloudflare.com, not `"$Address`"."
}

if (-not (Test-Path (Join-Path $build 'Unity Online Chess.exe'))) {
    throw "There is no build in $build. Make one in Unity first."
}

$settings = Get-Content (Join-Path $repository 'client\ProjectSettings\ProjectSettings.asset') -Raw
$version = [regex]::Match($settings, '(?m)^  bundleVersion: (\S+)').Groups[1].Value
if (-not $version) { throw 'The version was not found in ProjectSettings.asset.' }

# The build holds the version it was made with, so an old build does not get a new number.
$built = [System.Text.Encoding]::ASCII.GetString(
    [System.IO.File]::ReadAllBytes((Join-Path $build 'Unity Online Chess_Data\globalgamemanagers')))
if (-not $built.Contains($version)) {
    throw "The project is version $version, but the build is not. Make a new build in Unity."
}

try {
    $answer = (Invoke-WebRequest "$Address/" -UseBasicParsing -TimeoutSec 10).Content
}
catch {
    $answer = ''
}
if ($answer -ne 'Chess server is running.') {
    Write-Warning "The server does not answer at $Address. The zip is made anyway: check the address, the server and the tunnel."
}

$name = "UnityOnlineChess-$version"
$zipPath = Join-Path $repository "client\Builds\$name.zip"

Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
if (Test-Path $zipPath) { Remove-Item $zipPath }
$zip = [System.IO.Compression.ZipFile]::Open($zipPath, 'Create')
try {
    foreach ($file in Get-ChildItem $build -Recurse -File) {
        $relative = $file.FullName.Substring($build.Length + 1)
        # Debug data, which Unity marks as not to be shipped, and the address used for testing here.
        if ($relative -match '^[^\\]*(DoNotShip|DontShipItWithYourGame)\\' -or $relative -eq 'server.txt') { continue }

        $entry = "$name/" + $relative.Replace('\', '/')
        [void] [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $file.FullName, $entry)
    }

    $readme = (Get-Content (Join-Path $PSScriptRoot 'README.txt') -Raw).Replace('{version}', $version)
    # The font's license asks to be included with it.
    $license = Get-Content (Join-Path $repository 'client\Assets\Resources\Fonts\Oxanium-License.txt') -Raw
    foreach ($text in @{ 'server.txt' = $Address; 'README.txt' = $readme; 'Oxanium-License.txt' = $license }.GetEnumerator()) {
        $writer = New-Object System.IO.StreamWriter ($zip.CreateEntry("$name/$($text.Key)").Open())
        try { $writer.Write($text.Value) } finally { $writer.Dispose() }
    }
}
finally {
    $zip.Dispose()
}

$size = [math]::Round((Get-Item $zipPath).Length / 1MB)
Write-Host "Made $zipPath ($size MB)"
Write-Host "Version $version, server $Address"
