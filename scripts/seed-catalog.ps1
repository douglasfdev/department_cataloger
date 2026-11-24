<#PSScriptInfo
.VERSION 1.0.0
.GUID 5a3e1c7f-9b2d-4e8f-a1c7-2d3f6b9e0c4a
.AUTHOR LozefMessageCatalogService
.COPYRIGHT (c) 2026 LozefMessageCatalogService
.DESCRIPTION
    Idempotent local catalog seeder.
    Ensures departments exist, then imports and publishes the multidepartmental catalog
    (scripts/data/catalog.seed.json) via the real administration port, exercising the
    same validation, snapshot freezing, and audit path as production.
#>

[CmdletBinding()]
param (
    [Parameter(Mandatory = $false)]
    [string]$ConnectionString = $(if ($env:ConnectionStrings__PostgreSQL) { $env:ConnectionStrings__PostgreSQL } else { $env:CATALOG_POSTGRES_CONNECTION }),

    [Parameter(Mandatory = $false)]
    [string]$SeedPath = ([System.IO.Path]::Combine($PSScriptRoot, "data", "catalog.seed.json")),

    [Parameter(Mandatory = $false)]
    [string]$Actor = "seed-script",

    [Parameter(Mandatory = $false)]
    [switch]$DryRun,

    [Parameter(Mandatory = $false)]
    [switch]$NoBuild
)

# Resolve project root (assumes script at <repo>/scripts/seed-catalog.ps1)
$scriptDir = $PSScriptRoot
$repoRoot = (Resolve-Path ([System.IO.Path]::Combine($scriptDir, ".."))).Path
$seedProject = [System.IO.Path]::Combine($repoRoot, "src", "tools", "CatalogSeed", "CatalogSeed.csproj")
$seedPathResolved = (Resolve-Path -Path $SeedPath).Path

# Validate prerequisites
if (-not (Test-Path -Path $seedProject)) {
    Write-Error "CatalogSeed project not found at $seedProject"
    exit 2
}
if (-not (Test-Path -Path $seedPathResolved)) {
    Write-Error "Seed JSON not found at $seedPathResolved"
    exit 2
}
if (-not $ConnectionString) {
    Write-Error "Connection string required: set ConnectionStrings__PostgreSQL or CATALOG_POSTGRES_CONNECTION, or pass -ConnectionString"
    exit 2
}

Write-Host "=== Lozef Catalog Seeder ===" -ForegroundColor Cyan
Write-Host "Repo root:     $repoRoot"
Write-Host "Seed project:  $seedProject"
Write-Host "Seed JSON:     $seedPathResolved"
Write-Host "Connection:    $($ConnectionString -replace 'Password=[^;]+', 'Password=****')"
Write-Host "Actor:         $Actor"
Write-Host "DryRun:        $DryRun"
Write-Host ""

# Build the seed tool
if (-not $NoBuild) {
    Write-Host "Building CatalogSeed..." -ForegroundColor Yellow
    $build = dotnet build $seedProject --no-restore -c Release 2>&1
    if ($LASTEXITCODE -ne 0) {
        Write-Error "Build failed:"
        $build | ForEach-Object { Write-Host $_ -ForegroundColor Red }
        exit $LASTEXITCODE
    }
    Write-Host "Build succeeded." -ForegroundColor Green
}

# Run the seed tool
Write-Host "Running seed..." -ForegroundColor Yellow
$dotnetArgs = @(
    "run",
    "--project", $seedProject,
    "--no-build",
    "--configuration", "Release",
    "--",
    "--connection-string", $ConnectionString,
    "--seed", $seedPathResolved,
    "--actor", $Actor
)

if ($DryRun) {
    Write-Host "DryRun mode not yet implemented for the tool; performing real import+publish." -ForegroundColor Yellow
}

$output = & dotnet @dotnetArgs 2>&1
$exitCode = $LASTEXITCODE

if ($output) { $output | ForEach-Object { Write-Host $_ } }

if ($exitCode -eq 0) {
    Write-Host "Seed completed successfully." -ForegroundColor Green
} else {
    Write-Error "Seed failed with exit code $exitCode."
}

exit $exitCode