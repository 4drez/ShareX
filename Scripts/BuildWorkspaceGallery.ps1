# Windows x64, PowerShell 7. Uses the same Avalonia packages as the upstream build.
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location -LiteralPath $root
try {
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue) -or
        -not (dotnet --list-sdks | Select-String '^11\.')) {
        throw 'Instala el SDK de .NET 11 x64 antes de compilar.'
    }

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

    dotnet test .\ShareX.HistoryLib.Tests\ShareX.HistoryLib.Tests.csproj -c Release -p:Platform=x64 --filter FullyQualifiedName~WorkspaceCatalogTests
    if ($LASTEXITCODE -ne 0) { throw 'Han fallado las pruebas de la galería.' }

    $out = Join-Path $root 'ShareX\bin\Gallery\win-x64'
    dotnet publish .\ShareX\ShareX.csproj -c Release -p:Platform=x64 -r win-x64 --self-contained true -o $out
    if ($LASTEXITCODE -ne 0) { throw 'No se pudo compilar ShareX.' }
    $exe = Join-Path $out 'ShareX.exe'
    if (-not (Test-Path -LiteralPath $exe)) { throw 'No se encontró el ejecutable.' }

    Write-Output 'Cierra primero otras instancias de ShareX. Para probar con ajustes separados ejecuta'
    Write-Output "& '$exe' -portable"
}
finally {
    Pop-Location
}
