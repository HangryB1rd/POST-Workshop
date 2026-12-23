param([string]$Dotnet = 'dotnet')
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path $PSScriptRoot -Parent
Push-Location $projectRoot
try {
    if (-not $env:TEST_DATABASE) {
        if (-not (Test-Path -LiteralPath '.env')) { throw 'Set TEST_DATABASE or create .env and start the database.' }
        $line = Get-Content -LiteralPath '.env' | Where-Object { $_ -like 'POSTGRES_PASSWORD=*' }
        $databasePassword = $line.Substring('POSTGRES_PASSWORD='.Length)
        $env:TEST_DATABASE = "Host=localhost;Port=54329;Database=workshop;Username=workshop;Password=$databasePassword"
    }
    & $Dotnet test Workshop.slnx --verbosity minimal
    if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
} finally { Pop-Location }
