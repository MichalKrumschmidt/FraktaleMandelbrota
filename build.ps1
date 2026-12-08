$ErrorActionPreference = 'Stop'

$repoRoot = $PSScriptRoot
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if (-not (Test-Path -LiteralPath $vswhere)) {
    throw 'Nie znaleziono vswhere.exe. Zainstaluj Visual Studio 2022 z narzędziami C++ (x64) i MASM.'
}

$vsInstall = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (-not $vsInstall) {
    throw 'Brak kompilatora MSVC x64. W Visual Studio Installer dodaj komponent MSVC C++ x64/x86.'
}

$toolDirectory = Get-ChildItem -LiteralPath (Join-Path $vsInstall 'VC\Tools\MSVC') -Directory |
    Sort-Object Name -Descending |
    ForEach-Object { Join-Path $_.FullName 'bin\Hostx64\x64' } |
    Where-Object { (Test-Path -LiteralPath (Join-Path $_ 'ml64.exe')) -and (Test-Path -LiteralPath (Join-Path $_ 'link.exe')) } |
    Select-Object -First 1
if (-not $toolDirectory) {
    throw 'Nie znaleziono ml64.exe i link.exe dla x64. Napraw instalację narzędzi C++ w Visual Studio Installer.'
}

$project = Join-Path $repoRoot 'src\Mandelbrot.App\Mandelbrot.App.csproj'
$ml64 = Join-Path $toolDirectory 'ml64.exe'
$linker = Join-Path $toolDirectory 'link.exe'
dotnet build $project --configuration Release "--property:MasmAssembler=$ml64" "--property:MasmLinker=$linker"
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

Write-Host ''
Write-Host 'Gotowe x64: src\Mandelbrot.App\bin\Release\net8.0-windows\win-x64\Mandelbrot.App.exe'
