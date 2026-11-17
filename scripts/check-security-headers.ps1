<#
.SYNOPSIS
  Confere os cabeçalhos de segurança HTTP da API e do frontend em execução.

.DESCRIPTION
  Requer a API (https://localhost:7109) e o frontend (ng serve, http://localhost:4200) rodando.
  Verifica: Content-Security-Policy, X-Content-Type-Options, X-Frame-Options/frame-ancestors,
  Referrer-Policy, Permissions-Policy, ausência de Server/X-Powered-By e Cache-Control no-store na API.
  Código de saída 0 = tudo certo; 1 = algum cabeçalho ausente ou incorreto.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File scripts/check-security-headers.ps1
#>
[CmdletBinding()]
param(
    [string]$ApiBase = 'https://localhost:7109',
    [string]$WebBase = 'http://localhost:4200'
)

$ErrorActionPreference = 'Stop'
# HttpClient devolve os cabeçalhos de qualquer status (inclusive 401). O certificado de desenvolvimento
# pode não estar confiável nesta máquina: a validação é ignorada só nesta verificação local.
Add-Type -AssemblyName System.Net.Http
$handler = New-Object System.Net.Http.HttpClientHandler
$handler.ServerCertificateCustomValidationCallback = [System.Net.Http.HttpClientHandler]::DangerousAcceptAnyServerCertificateValidator
$handler.AllowAutoRedirect = $false
$client = New-Object System.Net.Http.HttpClient($handler)

$failures = 0

function Get-Headers([string]$Url) {
    $response = $client.GetAsync($Url).GetAwaiter().GetResult()
    $headers = @{}
    foreach ($pair in @($response.Headers) + @($response.Content.Headers)) {
        $headers[$pair.Key] = ($pair.Value -join ', ')
    }
    $response.Dispose()
    return $headers
}

function Expect([string]$Label, $Headers, [string]$Name, [string]$Contains) {
    $value = $Headers[$Name]
    if ($value -and ($value -like "*$Contains*")) {
        Write-Host "  OK   $Label $($Name): $value"
    } else {
        Write-Host "  FALHA $Label $($Name): esperado conter '$Contains', obtido '$value'"
        $script:failures++
    }
}

function ExpectAbsent([string]$Label, $Headers, [string]$Name) {
    if ($Headers[$Name]) {
        Write-Host "  FALHA $Label $($Name) não deveria aparecer (valor '$($Headers[$Name])')"
        $script:failures++
    } else {
        Write-Host "  OK   $Label sem $Name"
    }
}

$targets = @(
    @{ Label = 'API /api/health';        Url = "$ApiBase/api/health";   Api = $true },
    @{ Label = 'API /api/patients (401)'; Url = "$ApiBase/api/patients"; Api = $true },
    @{ Label = 'Frontend /';             Url = "$WebBase/";             Api = $false },
    @{ Label = 'Frontend /login';        Url = "$WebBase/login";        Api = $false }
)

foreach ($target in $targets) {
    Write-Host $target.Label
    $h = Get-Headers $target.Url
    Expect $target.Label $h 'X-Content-Type-Options' 'nosniff'
    Expect $target.Label $h 'X-Frame-Options' 'DENY'
    Expect $target.Label $h 'Content-Security-Policy' "frame-ancestors 'none'"
    Expect $target.Label $h 'Referrer-Policy' 'no-referrer'
    Expect $target.Label $h 'Permissions-Policy' 'camera=()'
    ExpectAbsent $target.Label $h 'Server'
    ExpectAbsent $target.Label $h 'X-Powered-By'
    if ($target.Api) {
        Expect $target.Label $h 'Content-Security-Policy' "default-src 'none'"
        Expect $target.Label $h 'Cache-Control' 'no-store'
    } else {
        Expect $target.Label $h 'Content-Security-Policy' "script-src 'self';"
    }
}

if ($failures -gt 0) {
    Write-Host "`n$failures verificação(ões) falharam."
    exit 1
}
Write-Host "`nTodos os cabeçalhos de segurança conferidos."
