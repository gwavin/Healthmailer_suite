[CmdletBinding()]
param(
    [switch]$GenerateCatalog
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$sourceRoot = Join-Path $repoRoot 'native\PrintRxer.Driver'
$packageRoot = Join-Path $repoRoot 'assets\print-capture\driver-package\PrintRxer XPS Driver'
$amd64Root = Join-Path $packageRoot 'amd64'

function Get-FirstExistingToolPath {
    param([string[]]$Patterns)
    foreach ($pattern in $Patterns) {
        $match = Get-ChildItem $pattern -File -ErrorAction SilentlyContinue |
            Sort-Object FullName -Descending |
            Select-Object -First 1 -ExpandProperty FullName
        if (-not [string]::IsNullOrWhiteSpace($match)) {
            return $match
        }
    }
    return $null
}

if (-not (Test-Path -LiteralPath $sourceRoot)) {
    throw "Driver source folder not found: $sourceRoot"
}

New-Item -ItemType Directory -Path $amd64Root -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $sourceRoot 'PrintRxerXpsDrv.inf') -Destination (Join-Path $packageRoot 'PrintRxerXpsDrv.inf') -Force
Copy-Item -LiteralPath (Join-Path $sourceRoot 'PrintRxerXpsDrv.gpd') -Destination (Join-Path $amd64Root 'PrintRxerXpsDrv.gpd') -Force
Copy-Item -LiteralPath (Join-Path $sourceRoot 'PrintRxer-pipelineconfig.xml') -Destination (Join-Path $amd64Root 'PrintRxer-pipelineconfig.xml') -Force

Write-Host "Staged PrintRxer XPS driver package at $packageRoot"
Write-Host "PrintConfig.dll is not copied; the package is package-aware and depends on the inbox Microsoft XPS core driver (GUID {D20EA372-DD35-4950-9ED8-A6335AFE79F5})."

if ($GenerateCatalog) {
    $inf2Cat = Get-FirstExistingToolPath -Patterns @(
        'C:\Program Files (x86)\Windows Kits\10\bin\*\x86\Inf2Cat.exe',
        'C:\Program Files (x86)\Windows Kits\10\bin\*\x64\Inf2Cat.exe',
        'C:\Program Files\Windows Kits\10\bin\*\x86\Inf2Cat.exe',
        'C:\Program Files\Windows Kits\10\bin\*\x64\Inf2Cat.exe'
    )
    if (-not $inf2Cat) {
        throw "Inf2Cat.exe was not found. Install the Windows Driver Kit, or sign a catalog later with tools/Sign-PrintRxer.ps1 after generating it on a WDK machine."
    }

    Push-Location $packageRoot
    try {
        & $inf2Cat /driver:. /os:10_X64 /verbose
        if ($LASTEXITCODE -ne 0) {
            throw "Inf2Cat failed with exit code $LASTEXITCODE."
        }
    } finally {
        Pop-Location
    }

    $catalogPath = Join-Path $packageRoot 'printrxerxpsdrv.cat'
    if (-not (Test-Path -LiteralPath $catalogPath)) {
        throw "Inf2Cat completed but $catalogPath was not produced."
    }

    Write-Host "Generated unsigned catalog $catalogPath. Sign it with an IT-provided certificate before installation. The install path will not import a test certificate."
}
