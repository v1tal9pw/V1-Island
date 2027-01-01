[CmdletBinding()]
param(
    [string] $DotNet,
    [string] $Wix,
    [ValidateSet('all','x64','x86','arm64')]
    [string] $Architecture = 'all',
    [switch] $SkipInstaller
)

$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot

function Find-Executable([string] $explicit, [string] $command, [string] $local) {
    if ($explicit) { return (Resolve-Path -LiteralPath $explicit).Path }
    if (Test-Path -LiteralPath $local) { return $local }
    $resolved = Get-Command $command -ErrorAction SilentlyContinue
    if ($resolved) { return $resolved.Source }
    throw "$command was not found. See README.md."
}

$toolRoot = Join-Path $env:LOCALAPPDATA 'V1IslandBuildTools'
$dotnetExe = Find-Executable $DotNet 'dotnet.exe' (Join-Path $toolRoot 'dotnet/dotnet.exe')
$artifacts = Join-Path $PSScriptRoot 'artifacts'

$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_ROOT = Split-Path -Parent $dotnetExe

$targets = if ($Architecture -eq 'all') { 'x64','x86','arm64' } else { $Architecture.ToLowerInvariant() }
foreach ($arch in $targets) {
    $directory = if ($arch -eq 'x64') { 'portable' } else { "portable-$arch" }
    $portable = Join-Path $artifacts $directory
    Write-Host "Publishing win-$arch"
    $publish = @('publish', 'src/V1Island/V1Island.csproj', '-c', 'Release', '-r', "win-$arch",
        '--self-contained', '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true',
        '-p:DebugType=none', '-o', $portable)
    & $dotnetExe @publish
    if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }

    $appExe = Join-Path $portable 'V1Island.exe'
    $marker = Join-Path $portable 'portable.flag'
    [IO.File]::WriteAllText($marker, '')
    $notices = Join-Path $portable 'THIRD-PARTY-NOTICES.txt'
    $separator = [Environment]::NewLine + ('-' * 72) + [Environment]::NewLine
    $labels = @([IO.File]::ReadAllText((Join-Path $PSScriptRoot 'licenses/ThirdParty.txt')),
        [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'licenses/Apache-2.0.txt')))
    $assets = Get-Content -Raw 'src/V1Island/obj/project.assets.json' | ConvertFrom-Json
    $packages = @($assets.libraries.PSObject.Properties.Name)
    foreach ($framework in $assets.project.frameworks.PSObject.Properties.Value) {
        foreach ($dependency in $framework.downloadDependencies) {
            $packages += $dependency.name + '/' + $dependency.version.Trim('[',']').Split(',')[0].Trim()
        }
    }
    foreach ($package in ($packages | Sort-Object -Unique)) {
        foreach ($folder in $assets.packageFolders.PSObject.Properties.Name) {
            $packagePath = Join-Path $folder $package.ToLowerInvariant()
            if (!(Test-Path -LiteralPath $packagePath)) { continue }
            foreach ($notice in (Get-ChildItem -LiteralPath $packagePath -File | Where-Object Name -Match '^(license|third.?party.?notices?)($|\.)')) {
                $labels += $package + ' / ' + $notice.Name + [Environment]::NewLine + [IO.File]::ReadAllText($notice.FullName)
            }
            break
        }
    }
    [IO.File]::WriteAllText($notices, ($labels -join $separator))
    $zip = Join-Path $artifacts "V1Island-portable-win-$arch.zip"
    Compress-Archive -LiteralPath @($appExe, $marker, $notices) -DestinationPath $zip -CompressionLevel Optimal -Force

    if (!$SkipInstaller) {
        $wixExe = Find-Executable $Wix 'wix.exe' (Join-Path $toolRoot 'wix/wix.exe')
        $msi = Join-Path $artifacts "V1Island-Setup-win-$arch.msi"
        & $wixExe build -arch $arch -pdbtype none -d "AppExe=$appExe" -d "Notices=$notices" -out $msi 'installer/Package.wxs'
        if ($LASTEXITCODE -ne 0) { throw 'MSI build failed.' }
    }
}

Get-ChildItem -LiteralPath $artifacts -File | Select-Object Name, Length
