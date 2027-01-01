[CmdletBinding()]
param(
    [string]$DotNet = 'dotnet',
    [string]$Iscc = '',
    [string]$OutputDirectory = (Join-Path (Split-Path $PSScriptRoot -Parent) 'artifacts'),
    [switch]$SkipInstaller
)
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path $PSScriptRoot -Parent
$project = Join-Path $repoRoot 'src/Host2VMRelay.csproj'
[xml]$projectXml = Get-Content -LiteralPath $project
$version = [string]$projectXml.Project.PropertyGroup.Version
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
$publishRoot = Join-Path $OutputDirectory 'publish'
$releaseRoot = Join-Path $OutputDirectory 'release'
if (!$SkipInstaller -and !$Iscc) {
    $command = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($command) { $Iscc = $command.Source }
    else {
        foreach ($parent in @($env:ProgramFiles, ${env:ProgramFiles(x86)}, (Join-Path $env:LOCALAPPDATA 'Programs'))) {
            if (!$parent) { continue }
            $candidate = Join-Path $parent 'Inno Setup 7\ISCC.exe'
            if (Test-Path -LiteralPath $candidate) { $Iscc = $candidate; break }
        }
    }
    if (!$Iscc) { throw 'Inno Setup 7 was not found. Pass -Iscc or use -SkipInstaller for portable packages.' }
}
New-Item -ItemType Directory -Force $publishRoot,$releaseRoot | Out-Null
$releaseFiles = @()
foreach ($rid in @('win-x64','win-x86','win-arm64')) {
    $target = Join-Path $publishRoot $rid
    if (![IO.Path]::GetFullPath($target).StartsWith($publishRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'Unexpected publish target' }
    if (Test-Path -LiteralPath $target) { Remove-Item -LiteralPath $target -Recurse -Force }
    & $DotNet publish $project -c Release -r $rid -p:PublishProfile=Standalone -o $target
    if ($LASTEXITCODE -ne 0) { throw "Publish failed: $rid" }
    if (!(Test-Path -LiteralPath (Join-Path $target 'Host2VMRelay.exe'))) { throw "Missing executable: $rid" }
    $unexpected = Get-ChildItem -LiteralPath $target -File | Where-Object { $_.Extension -in '.dll','.pdb','.json' }
    if ($unexpected) { throw "Loose dependency files found in $target." }
    if (!$SkipInstaller) {
        $installerTarget = Join-Path $publishRoot "installer/$rid"
        New-Item -ItemType Directory -Force $installerTarget | Out-Null
        & $DotNet publish $project -c Release -r $rid -p:PublishProfile=FrameworkDependent -o $installerTarget
        if ($LASTEXITCODE -ne 0) { throw "Framework-dependent publish failed: $rid" }
    }
}
$common = Join-Path $publishRoot 'common'
if (Test-Path -LiteralPath $common) { Remove-Item -LiteralPath $common -Recurse -Force }
New-Item -ItemType Directory -Force $common | Out-Null
Copy-Item -LiteralPath (Join-Path $repoRoot 'licenses') -Destination $common -Recurse -Force
Copy-Item -LiteralPath (Join-Path $repoRoot 'docs') -Destination $common -Recurse -Force
foreach ($doc in @('README.md','README.zh-CN.md','CHANGELOG.md')) { Copy-Item -LiteralPath (Join-Path $repoRoot $doc) -Destination $common -Force }
foreach ($rid in @('win-x64','win-x86','win-arm64')) {
    $archive = Join-Path $releaseRoot "Host2VMRelay-$version-$rid-Portable.zip"
    Compress-Archive -Path (Join-Path $publishRoot "$rid\Host2VMRelay.exe"), (Join-Path $publishRoot "$rid\native"), (Join-Path $common '*') -DestinationPath $archive -Force
    $releaseFiles += $archive
}
if (!$SkipInstaller) {
    foreach ($arch in @('x64','x86','arm64')) {
        & $Iscc "/DAppVersion=$version" "/DAppArch=$arch" "/DPayloadRoot=$publishRoot" "/DOutputRoot=$releaseRoot" (Join-Path $repoRoot 'packaging/Host2VMRelay.iss')
        if ($LASTEXITCODE -ne 0) { throw "Installer compilation failed: $arch" }
        $installer = Join-Path $releaseRoot "Host2VMRelay-$version-win-$arch-Setup.exe"
        & powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File (Join-Path $repoRoot 'scripts\test-installer-icon.ps1') -Executable $installer
        if ($LASTEXITCODE -ne 0) { throw "Installer shell icon validation failed: $arch" }
        $releaseFiles += $installer
    }
}
Get-FileHash -LiteralPath $releaseFiles -Algorithm SHA256 |
    ForEach-Object { "$($_.Hash.ToLowerInvariant())  $([IO.Path]::GetFileName($_.Path))" } |
    Set-Content -LiteralPath (Join-Path $releaseRoot 'SHA256SUMS.txt') -Encoding utf8
Write-Host "Release artifacts: $releaseRoot"
