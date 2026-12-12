param(
    [switch]$NoBuild
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repositoryRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$secretsPath = Join-Path $repositoryRoot '.secrets\Credenciales.env'
$projectPath = Join-Path $PSScriptRoot 'Mantarraya.Auth.Api.csproj'

if (-not (Test-Path -LiteralPath $secretsPath -PathType Leaf)) {
    throw 'No se encontró .secrets/Credenciales.env en la raíz del proyecto.'
}

# El archivo contiene pares de credenciales para distintos servicios. Para SQL
# se usan las últimas entradas userName/password, sin imprimir sus valores.
$secretValues = @{}
foreach ($line in Get-Content -LiteralPath $secretsPath) {
    if ($line -match '^\s*([^#\s=]+)\s*=\s*(.*?)\s*$') {
        $key = $Matches[1]
        $value = $Matches[2].Trim().Trim('"').Trim("'")
        $secretValues[$key] = $value
    }
}

$requiredKeys = @('DB_HOST', 'DB_NAME', 'userName', 'password')
foreach ($key in $requiredKeys) {
    if (-not $secretValues.ContainsKey($key) -or [string]::IsNullOrWhiteSpace($secretValues[$key])) {
        throw "Falta la configuración requerida '$key' en .secrets/Credenciales.env."
    }
}

if ($secretValues['DB_HOST'] -ne '127.0.0.1,11433' -or $secretValues['DB_NAME'] -ne 'MarVirtualDb_Dev') {
    throw 'La configuración no apunta a la instancia DEV confirmada (127.0.0.1,11433 / MarVirtualDb_Dev).'
}

$googleClientFiles = @(Get-ChildItem -LiteralPath (Join-Path $repositoryRoot '.secrets') -Filter 'client_secret_*.json' -File)
if ($googleClientFiles.Count -ne 1) {
    throw 'Se requiere exactamente un archivo OAuth web de Google en .secrets para DEV.'
}
$googleOAuth = Get-Content -LiteralPath $googleClientFiles[0].FullName -Raw | ConvertFrom-Json
$googleClientId = [string]$googleOAuth.web.client_id
$googleOAuth = $null
if ($googleClientId -notmatch '^[0-9]+-[A-Za-z0-9_-]+\.apps\.googleusercontent\.com$') {
    throw 'El archivo OAuth de .secrets no contiene un Client ID web válido.'
}

$connectionBuilder = [System.Data.Common.DbConnectionStringBuilder]::new()
$connectionBuilder['Data Source'] = $secretValues['DB_HOST']
$connectionBuilder['Initial Catalog'] = $secretValues['DB_NAME']
$connectionBuilder['User ID'] = $secretValues['userName']
$connectionBuilder['Password'] = $secretValues['password']
$connectionBuilder['Encrypt'] = $true
$connectionBuilder['TrustServerCertificate'] = $true
$connectionBuilder['Connect Timeout'] = 8

$environmentNames = @(
    'ConnectionStrings__DefaultConnection',
    'Auth__Google__ClientId',
    'ASPNETCORE_ENVIRONMENT',
    'DOTNET_ENVIRONMENT',
    'ASPNETCORE_URLS'
)
$previousEnvironment = @{}
foreach ($name in $environmentNames) {
    $previousEnvironment[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
}

try {
    [Environment]::SetEnvironmentVariable('ConnectionStrings__DefaultConnection', $connectionBuilder.ConnectionString, 'Process')
    [Environment]::SetEnvironmentVariable('Auth__Google__ClientId', $googleClientId, 'Process')
    [Environment]::SetEnvironmentVariable('ASPNETCORE_ENVIRONMENT', 'Development', 'Process')
    [Environment]::SetEnvironmentVariable('DOTNET_ENVIRONMENT', 'Development', 'Process')
    # Angular DEV consumes Auth over HTTPS at localhost:7126. Keep the HTTP
    # endpoint available only for local diagnostics on 5008.
    [Environment]::SetEnvironmentVariable('ASPNETCORE_URLS', 'https://localhost:7126;http://localhost:5008', 'Process')

    Write-Host 'Iniciando Mantarraya Auth en Development con MarVirtualDb_Dev (credenciales ocultas).'
    if ($NoBuild) {
        Write-Host 'Usando el ensamblado DEV existente sin recompilar.'
        dotnet run --no-build --project $projectPath --no-launch-profile
    }
    else {
        dotnet run --project $projectPath --no-launch-profile
    }
    if ($LASTEXITCODE -ne 0) {
        throw "La API terminó con código $LASTEXITCODE."
    }
}
finally {
    foreach ($name in $environmentNames) {
        [Environment]::SetEnvironmentVariable($name, $previousEnvironment[$name], 'Process')
    }
    $connectionBuilder.Clear()
    $secretValues.Clear()
    $googleClientId = $null
}
