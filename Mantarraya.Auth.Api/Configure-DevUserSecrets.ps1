Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repositoryRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$secretsPath = Join-Path $repositoryRoot '.secrets\Credenciales.env'
$projectPath = Join-Path $PSScriptRoot 'Mantarraya.Auth.Api.csproj'

if (-not (Test-Path -LiteralPath $secretsPath -PathType Leaf)) {
    throw 'No se encontró .secrets/Credenciales.env en la raíz del proyecto.'
}

$secretValues = @{}
foreach ($line in Get-Content -LiteralPath $secretsPath) {
    if ($line -match '^\s*([^#\s=]+)\s*=\s*(.*?)\s*$') {
        $secretValues[$Matches[1]] = $Matches[2].Trim().Trim('"').Trim("'")
    }
}

foreach ($key in @('DB_HOST', 'DB_NAME', 'userName', 'password')) {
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

try {
    [xml]$project = Get-Content -LiteralPath $projectPath -Raw
    $userSecretsId = [string]$project.Project.PropertyGroup.UserSecretsId
    if ([string]::IsNullOrWhiteSpace($userSecretsId)) {
        throw 'El proyecto no define UserSecretsId.'
    }

    $userSecretsDirectory = Join-Path $env:APPDATA "Microsoft\UserSecrets\$userSecretsId"
    $userSecretsFile = Join-Path $userSecretsDirectory 'secrets.json'
    $userSecrets = [pscustomobject]@{}
    if (Test-Path -LiteralPath $userSecretsFile -PathType Leaf) {
        $userSecrets = Get-Content -LiteralPath $userSecretsFile -Raw | ConvertFrom-Json
    }
    # User Secrets convierte el JSON anidado Auth.Google.ClientId en la clave
    # Auth:Google:ClientId. Quita cualquier forma plana antigua para evitar
    # que el proveedor de configuración detecte la misma clave dos veces.
    foreach ($legacyKey in @('Auth:Google:ClientId', 'ConnectionStrings:DefaultConnection')) {
        if ($userSecrets.PSObject.Properties[$legacyKey]) {
            $userSecrets.PSObject.Properties.Remove($legacyKey)
        }
    }
    if (-not $userSecrets.PSObject.Properties['ConnectionStrings']) {
        Add-Member -InputObject $userSecrets -MemberType NoteProperty -Name 'ConnectionStrings' -Value ([pscustomobject]@{})
    }
    if (-not $userSecrets.PSObject.Properties['Auth']) {
        Add-Member -InputObject $userSecrets -MemberType NoteProperty -Name 'Auth' -Value ([pscustomobject]@{})
    }
    if (-not $userSecrets.Auth.PSObject.Properties['Google']) {
        Add-Member -InputObject $userSecrets.Auth -MemberType NoteProperty -Name 'Google' -Value ([pscustomobject]@{})
    }

    Add-Member -InputObject $userSecrets.ConnectionStrings -MemberType NoteProperty -Name 'DefaultConnection' -Value $connectionBuilder.ConnectionString -Force
    Add-Member -InputObject $userSecrets.Auth.Google -MemberType NoteProperty -Name 'ClientId' -Value $googleClientId -Force
    [System.IO.Directory]::CreateDirectory($userSecretsDirectory) | Out-Null
    $json = ConvertTo-Json -InputObject $userSecrets -Depth 10
    [System.IO.File]::WriteAllText($userSecretsFile, $json, [System.Text.UTF8Encoding]::new($false))

    Write-Host 'Configuración DEV local guardada para el perfil HTTPS de Visual Studio. Secretos omitidos.'
}
finally {
    $connectionBuilder.Clear()
    $secretValues.Clear()
    $googleClientId = $null
}
