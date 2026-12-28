# Windows x64, PowerShell 7. Uses the same Avalonia packages as the upstream build.
[CmdletBinding()]
param([string] $DotNetPath)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location -LiteralPath $root
try {
    $dotnet = $null
    $candidates = if ($DotNetPath) {
        $DotNetPath
    } else {
        Get-Command dotnet.exe -CommandType Application -All -ErrorAction SilentlyContinue |
            Select-Object -ExpandProperty Source
    }
    foreach ($candidate in $candidates) {
        if ((Test-Path -LiteralPath $candidate -PathType Leaf) -and
            (& $candidate --list-sdks | Select-String '^11\.' -Quiet)) {
            $dotnet = $candidate
            break
        }
    }
    if (-not $dotnet) { throw 'Se requiere el SDK de .NET 11 x64. Usa -DotNetPath si tienes un SDK local.' }

    $feed = [IO.Path]::GetFullPath((Join-Path $root '..\Avalonia\artifacts\nuget'))
    $package = Join-Path $feed 'Avalonia.12.2.1-sharex.1.nupkg'
    if (-not (Test-Path -LiteralPath $package)) {
        if (-not (Get-Command gh -ErrorAction SilentlyContinue)) {
            throw 'Hace falta GitHub CLI autenticada para descargar los paquetes de Avalonia.'
        }
        gh run download 52207824980 --repo ShareX/ShareX --name avalonia-nuget --dir $feed
        if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $package)) {
            throw 'No se pudo obtener Avalonia. Consulta la alternativa en docs/workspace-gallery.md.'
        }
    }

    & $dotnet test .\ShareX.HistoryLib.Tests\ShareX.HistoryLib.Tests.csproj -c Release -p:Platform=x64 --filter FullyQualifiedName~WorkspaceCatalogTests
    if ($LASTEXITCODE -ne 0) { throw 'Han fallado las pruebas de la galería.' }

    $out = Join-Path $root 'ShareX\bin\Gallery\win-x64'
    & $dotnet publish .\ShareX\ShareX.csproj -c Release -p:Platform=x64 -r win-x64 --self-contained true -o $out
    if ($LASTEXITCODE -ne 0) { throw 'No se pudo compilar ShareX.' }
    $exe = Join-Path $out 'ShareX.exe'
    if (-not (Test-Path -LiteralPath $exe)) { throw 'No se encontró el ejecutable.' }

    # Reuse the installed ShareX encoder for recording on systems without native capture.
    $encoder = Join-Path $env:ProgramFiles 'ShareX\ffmpeg.exe'
    $portableEncoder = Join-Path $out 'ffmpeg.exe'
    if ((Test-Path -LiteralPath $encoder -PathType Leaf) -and -not (Test-Path -LiteralPath $portableEncoder)) {
        Copy-Item -LiteralPath $encoder -Destination $portableEncoder
    }
    if (-not (Test-Path -LiteralPath $portableEncoder)) {
        Write-Warning 'Si no dispones de grabación nativa, configura la ruta de FFmpeg en ShareX.'
    }

    # ShareX recognizes this marker on startup without any command line arguments.
    $marker = Join-Path $out 'Portable'
    if (-not (Test-Path -LiteralPath $marker)) {
        New-Item -ItemType File -Path $marker | Out-Null
    }
    $profileDir = Join-Path $out 'ShareX'
    [void][IO.Directory]::CreateDirectory($profileDir)
    $config = Join-Path $profileDir 'ApplicationConfig.json'
    if (-not (Test-Path -LiteralPath $config)) {
        [ordered]@{
            Language = 'Spanish'
            AutoCheckUpdate = $false
            ShowStartScreen = $false
            ShowIconPackPrompt = $false
            ShowTray = $true
            OpenWorkspaceGalleryOnClick = $true
        } | ConvertTo-Json | Set-Content -LiteralPath $config -Encoding utf8
    }
    Copy-Item -LiteralPath (Join-Path $root 'LICENSE.txt') -Destination $out
    Copy-Item -LiteralPath (Join-Path $root 'Licenses') -Destination $out -Recurse -Force

    Write-Output 'Cierra las otras instancias de ShareX y abre este ejecutable con su carpeta completa.'
    Write-Output $exe
}
finally {
    Pop-Location
}
