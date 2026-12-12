param([string]$AssetDirectory = '')
$ErrorActionPreference = 'Stop'
$projectRoot = $PSScriptRoot
$buildOutput = Join-Path $projectRoot 'dist'
New-Item -ItemType Directory -Force $buildOutput,(Join-Path $buildOutput 'engine') | Out-Null
Push-Location (Join-Path $projectRoot 'engine')
try {
    go test -mod=vendor -timeout 120s ./...
    if ($LASTEXITCODE -ne 0) { throw 'Engine tests failed' }
    go build -mod=vendor -buildvcs=false -trimpath -ldflags '-s -w' -o (Join-Path $buildOutput 'engine/wayline-engine.exe') .
    if ($LASTEXITCODE -ne 0) { throw 'Engine build failed' }
} finally { Pop-Location }
dotnet build (Join-Path $projectRoot 'desktop/Wayline.csproj') -c Release --configfile (Join-Path $projectRoot 'desktop/NuGet.Config') -o $buildOutput
if ($LASTEXITCODE -ne 0) { throw 'Desktop build failed' }
$toolCache = Join-Path $buildOutput 'tools'
New-Item -ItemType Directory -Force $toolCache | Out-Null
function Get-PinnedArchive([string]$Name, [string]$Url, [string]$Sha256) {
    $archive = Join-Path $(if ($AssetDirectory) { $AssetDirectory } else { $toolCache }) $Name
    if (-not (Test-Path -LiteralPath $archive)) {
        if ($AssetDirectory) { throw "Missing pinned archive: $archive" }
        Invoke-WebRequest $Url -OutFile $archive
    }
    $hasher = [Security.Cryptography.SHA256]::Create()
    $stream = [IO.File]::OpenRead($archive)
    try { $actual = [BitConverter]::ToString($hasher.ComputeHash($stream)).Replace('-', '').ToLowerInvariant() }
    finally { $stream.Dispose(); $hasher.Dispose() }
    if ($actual -ne $Sha256) { throw "$Name checksum mismatch" }
    return $archive
}
function Expand-PinnedArchive([string]$Archive, [string]$Destination) {
    [Reflection.Assembly]::LoadWithPartialName('System.IO.Compression.FileSystem') | Out-Null
    $destinationRoot = [IO.Path]::GetFullPath($Destination).TrimEnd('\') + '\'
    [IO.Directory]::CreateDirectory($destinationRoot) | Out-Null
    $zip = [IO.Compression.ZipFile]::OpenRead($Archive)
    try {
        foreach ($entry in $zip.Entries) {
            $target = [IO.Path]::GetFullPath([IO.Path]::Combine($destinationRoot, $entry.FullName))
            if (-not $target.StartsWith($destinationRoot, [StringComparison]::OrdinalIgnoreCase)) { throw 'Archive path escapes its destination' }
            if (-not $entry.Name) { [IO.Directory]::CreateDirectory($target) | Out-Null; continue }
            [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target)) | Out-Null
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $target, $true)
        }
    } finally { $zip.Dispose() }
}
$download = Get-PinnedArchive 'sing-box-1.14.4-windows-amd64.zip' 'https://github.com/SagerNet/sing-box/releases/download/v1.14.4/sing-box-1.14.4-windows-amd64.zip' '99185d75d314a07dbba4a130c8ad986cbeb629a07927975636b341ca61f991df'
$unpack = Join-Path $toolCache 'sing-box-runtime'
Expand-PinnedArchive $download $unpack
Copy-Item -LiteralPath (Join-Path $unpack 'sing-box-1.14.4-windows-amd64/sing-box.exe'),(Join-Path $unpack 'sing-box-1.14.4-windows-amd64/libcronet.dll') -Destination (Join-Path $buildOutput 'engine')
$xrayArchive = Get-PinnedArchive 'Xray-windows-64.zip' 'https://github.com/XTLS/Xray-core/releases/download/v26.11.9/Xray-windows-64.zip' '1262522266337b824f07beb8e1375786b437683b3890105469088f8e17e0a69d'
$xrayUnpack = Join-Path $toolCache 'xray-runtime'
Expand-PinnedArchive $xrayArchive $xrayUnpack
Copy-Item -LiteralPath (Join-Path $xrayUnpack 'xray.exe') -Destination (Join-Path $buildOutput 'engine/xray.exe')
Copy-Item -LiteralPath (Join-Path $projectRoot 'README.md'),(Join-Path $projectRoot 'LICENSE'),(Join-Path $projectRoot 'THIRD_PARTY_NOTICES.md'),(Join-Path $projectRoot 'DOMAIN_ROUTING.md') -Destination $buildOutput
Copy-Item -LiteralPath (Join-Path $projectRoot 'licenses') -Destination $buildOutput -Recurse -Force
Write-Host "Built $buildOutput. Requires Go 1.27.3+ and .NET 8 SDK."
