[CmdletBinding()]
param(
    [ValidateSet("release", "local")]
    [string] $Mode = "release",

    [string] $ProjectPath,
    [string] $BaseUrl,
    [string] $ApiUserName,
    [string] $ApiKey,
    [string] $CredentialsFile
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$scriptRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$sdkRoot = Resolve-Path (Join-Path $scriptRoot "..")

if ([string]::IsNullOrWhiteSpace($ProjectPath)) {
    $candidate = Join-Path $sdkRoot "..\mediasfu-unity-validation"
    if (Test-Path -LiteralPath $candidate) {
        $ProjectPath = (Resolve-Path $candidate).Path
    } else {
        throw "ProjectPath was not supplied and the sibling mediasfu-unity-validation project was not found."
    }
} else {
    $ProjectPath = (Resolve-Path $ProjectPath).Path
}

function Read-KeyValueFile {
    param([string] $Path)

    $values = @{}
    if ([string]::IsNullOrWhiteSpace($Path) -or -not (Test-Path -LiteralPath $Path)) {
        return $values
    }

    foreach ($line in Get-Content -LiteralPath $Path) {
        $trimmed = $line.Trim()
        if ([string]::IsNullOrWhiteSpace($trimmed) -or $trimmed.StartsWith("#")) {
            continue
        }

        $separator = $trimmed.IndexOf("=")
        if ($separator -le 0) {
            continue
        }

        $key = $trimmed.Substring(0, $separator).Trim()
        $value = $trimmed.Substring($separator + 1).Trim().Trim('"')
        $values[$key] = $value
    }

    return $values
}

function First-Value {
    param(
        [hashtable] $FileValues,
        [string[]] $Names
    )

    foreach ($name in $Names) {
        $direct = Get-Variable -Name $name -Scope Script -ErrorAction SilentlyContinue
        if ($direct -and -not [string]::IsNullOrWhiteSpace([string] $direct.Value)) {
            return [string] $direct.Value
        }

        $envValue = [Environment]::GetEnvironmentVariable($name)
        if (-not [string]::IsNullOrWhiteSpace($envValue)) {
            return $envValue
        }

        if ($FileValues.ContainsKey($name) -and -not [string]::IsNullOrWhiteSpace([string] $FileValues[$name])) {
            return [string] $FileValues[$name]
        }
    }

    return ""
}

function Escape-CSharpString {
    param([string] $Value)
    return ($Value -replace "\\", "\\") -replace '"', '\"'
}

function Normalize-BaseUrl {
    param([string] $Value)

    if ($null -eq $Value) {
        $Value = ""
    }

    $trimmed = $Value.Trim().TrimEnd("/")
    if ($trimmed.EndsWith("/v1/rooms", [StringComparison]::OrdinalIgnoreCase)) {
        return $trimmed.Substring(0, $trimmed.Length - "/v1/rooms".Length).TrimEnd("/")
    }

    return $trimmed
}

function Update-TextFile {
    param(
        [string] $Path,
        [hashtable] $Replacements
    )

    if (-not (Test-Path -LiteralPath $Path)) {
        Write-Host "Skipping missing file: $Path"
        return
    }

    $content = Get-Content -LiteralPath $Path -Raw
    foreach ($pattern in $Replacements.Keys) {
        $content = [regex]::Replace($content, $pattern, [string] $Replacements[$pattern])
    }

    Set-Content -LiteralPath $Path -Value $content -Encoding UTF8
    Write-Host "Updated $Path"
}

$credentialCandidates = @()
if (-not [string]::IsNullOrWhiteSpace($CredentialsFile)) {
    $credentialCandidates += $CredentialsFile
}
if (-not [string]::IsNullOrWhiteSpace($env:MEDIASFU_UNITY_CREDS_FILE)) {
    $credentialCandidates += $env:MEDIASFU_UNITY_CREDS_FILE
}
if (-not [string]::IsNullOrWhiteSpace($env:MEDIASFU_CREDS_FILE)) {
    $credentialCandidates += $env:MEDIASFU_CREDS_FILE
}
$credentialCandidates += (Join-Path ([IO.Path]::GetTempPath()) "mediasfu_unity_creds.txt")
$credentialCandidates += (Join-Path ([IO.Path]::GetTempPath()) "mediasfu_creds.txt")
$credentialCandidates += "C:\tmp\mediasfu_unity_creds.txt"
$credentialCandidates += "C:\tmp\mediasfu_creds.txt"

$fileValues = @{}
foreach ($candidate in $credentialCandidates) {
    if (Test-Path -LiteralPath $candidate) {
        $fileValues = Read-KeyValueFile -Path $candidate
        Write-Host "Loaded Unity validation values from $candidate"
        break
    }
}

if ($Mode -eq "release") {
    $resolvedBaseUrl = "https://mediasfu.com"
    $resolvedApiUserName = "your-api-username"
    $resolvedApiKey = "your-64-character-api-key"
} else {
    $resolvedBaseUrl = Normalize-BaseUrl (First-Value -FileValues $fileValues -Names @("BaseUrl", "MEDIASFU_UNITY_BASE_URL", "MEDIASFU_BASE_URL"))
    $resolvedApiUserName = First-Value -FileValues $fileValues -Names @("ApiUserName", "MEDIASFU_UNITY_API_USERNAME", "MEDIASFU_API_USERNAME")
    $resolvedApiKey = First-Value -FileValues $fileValues -Names @("ApiKey", "MEDIASFU_UNITY_API_KEY", "MEDIASFU_API_KEY")

    if ([string]::IsNullOrWhiteSpace($resolvedBaseUrl) -or
        [string]::IsNullOrWhiteSpace($resolvedApiUserName) -or
        [string]::IsNullOrWhiteSpace($resolvedApiKey)) {
        throw "Local mode requires BaseUrl, MEDIASFU_UNITY_API_USERNAME, and MEDIASFU_UNITY_API_KEY via parameters, environment, or a creds file."
    }
}

$baseUrlCs = Escape-CSharpString $resolvedBaseUrl
$apiUserCs = Escape-CSharpString $resolvedApiUserName
$apiKeyCs = Escape-CSharpString $resolvedApiKey

$bootstrapPath = Join-Path $ProjectPath "Assets\MediaSFU\ValidationBootstrap.cs"
$sceneBuilderPath = Join-Path $ProjectPath "Assets\MediaSFU\Editor\ValidationSceneBuilder.cs"
$scenePath = Join-Path $ProjectPath "Assets\MediaSFU\Scenes\MediaSFUValidation.unity"

Update-TextFile -Path $bootstrapPath -Replacements @{
    'public string validationBaseUrl = ".*?";' = "public string validationBaseUrl = `"$baseUrlCs`";"
    'public string validationApiUserName = ".*?";' = "public string validationApiUserName = `"$apiUserCs`";"
    'public string validationApiKey = ".*?";' = "public string validationApiKey = `"$apiKeyCs`";"
    'public string stagingBaseUrl = ".*?";' = "public string stagingBaseUrl = `"$baseUrlCs`";"
    'public string stagingApiUserName = ".*?";' = "public string stagingApiUserName = `"$apiUserCs`";"
    'public string stagingApiKey = ".*?";' = "public string stagingApiKey = `"$apiKeyCs`";"
}

Update-TextFile -Path $sceneBuilderPath -Replacements @{
    'SetPrivateField\(roomFlow, "baseUrl", ".*?"\);' = "SetPrivateField(roomFlow, `"baseUrl`", `"$baseUrlCs`");"
    'SetPrivateField\(roomFlow, "apiUserName", ".*?"\);' = "SetPrivateField(roomFlow, `"apiUserName`", `"$apiUserCs`");"
    'SetPrivateField\(roomFlow, "apiKey", ".*?"\);' = "SetPrivateField(roomFlow, `"apiKey`", `"$apiKeyCs`");"
    'bootstrap\.validationBaseUrl = ".*?";' = "bootstrap.validationBaseUrl = `"$baseUrlCs`";"
    'bootstrap\.validationApiUserName = ".*?";' = "bootstrap.validationApiUserName = `"$apiUserCs`";"
    'bootstrap\.validationApiKey = ".*?";' = "bootstrap.validationApiKey = `"$apiKeyCs`";"
    'bootstrap\.stagingBaseUrl = ".*?";' = "bootstrap.stagingBaseUrl = `"$baseUrlCs`";"
    'bootstrap\.stagingApiUserName = ".*?";' = "bootstrap.stagingApiUserName = `"$apiUserCs`";"
    'bootstrap\.stagingApiKey = ".*?";' = "bootstrap.stagingApiKey = `"$apiKeyCs`";"
}

Update-TextFile -Path $scenePath -Replacements @{
    '(?m)^  baseUrl: .*$' = "  baseUrl: $resolvedBaseUrl"
    '(?m)^  apiUserName: .*$' = "  apiUserName: $resolvedApiUserName"
    '(?m)^  apiKey: .*$' = "  apiKey: $resolvedApiKey"
    '(?m)^  validationBaseUrl: .*$' = "  validationBaseUrl: $resolvedBaseUrl"
    '(?m)^  validationApiUserName: .*$' = "  validationApiUserName: $resolvedApiUserName"
    '(?m)^  validationApiKey: .*$' = "  validationApiKey: $resolvedApiKey"
    '(?m)^  stagingBaseUrl: .*$' = "  stagingBaseUrl: $resolvedBaseUrl"
    '(?m)^  stagingApiUserName: .*$' = "  stagingApiUserName: $resolvedApiUserName"
    '(?m)^  stagingApiKey: .*$' = "  stagingApiKey: $resolvedApiKey"
}

$redactedKey = if ($Mode -eq "release") { $resolvedApiKey } else { "<redacted>" }
Write-Host "Unity validation config set to '$Mode'."
Write-Host "BaseUrl=$resolvedBaseUrl"
Write-Host "ApiUserName=$resolvedApiUserName"
Write-Host "ApiKey=$redactedKey"
