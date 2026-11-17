<#
.SYNOPSIS
  Restaura um backup gerado por backup-local-data.ps1 e verifica se todo o conteúdo protegido abre.

.DESCRIPTION
  1. Confere o SHA-256 de cada arquivo contra o manifest.json (aborta se algo foi alterado).
  2. Recusa sobrescrever dados existentes sem -Force; com -Force, as pastas atuais são MOVIDAS
     para <DataRoot>\_antes-da-restauracao-<data> (nada é apagado).
  3. Importa database.sql no banco da connection string escolhida.
  4. Copia key ring e áudios para <DataRoot>.
  5. Executa a API em modo de verificação (--verify-protected-data) apontando para o banco e a
     pasta restaurados: registros, adendos e áudios precisam abrir com as chaves restauradas.

  Pare a API antes de restaurar sobre os dados em uso.

.EXAMPLE
  # Ensaio seguro: restaura no banco de testes e numa pasta temporária, sem tocar nos dados reais.
  powershell -ExecutionPolicy Bypass -File scripts/restore-local-data.ps1 `
    -BackupPath $env:USERPROFILE\PsicoSaaS-Backups\psicosaas-20261117-120000 `
    -ConnectionStringName TestConnection -DataRoot $env:TEMP\psicosaas-restore -Force
.EXAMPLE
  # Restauração real (API parada):
  powershell -ExecutionPolicy Bypass -File scripts/restore-local-data.ps1 -BackupPath <pasta> -Force
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string]$BackupPath,
    [string]$DataRoot,
    [string]$ConnectionStringName = 'DefaultConnection',
    [switch]$Force,
    [switch]$SkipVerify,
    [string]$MySqlBin = 'C:\Program Files\MySQL\MySQL Server 8.4\bin'
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '_local-data-common.ps1')

if (-not $DataRoot) { $DataRoot = Get-DefaultDataRoot }
if (-not [System.IO.Path]::IsPathRooted($DataRoot)) { throw '-DataRoot deve ser um caminho absoluto.' }

# 1. Integridade do backup
$manifestPath = Join-Path $BackupPath 'manifest.json'
if (-not (Test-Path $manifestPath)) { throw "manifest.json não encontrado em $BackupPath." }
$manifest = Get-Content $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
if ($manifest.format -ne 'psicosaas-local-backup/1') { throw "Formato de backup desconhecido: $($manifest.format)." }

Write-Host "Conferindo $(@($manifest.files).Count) arquivo(s) do backup..."
foreach ($file in $manifest.files) {
    $full = Join-Path $BackupPath $file.path
    if (-not (Test-Path $full)) { throw "Arquivo ausente no backup: $($file.path)" }
    if ((Get-FileHash $full -Algorithm SHA256).Hash -ne $file.sha256) { throw "SHA-256 não confere: $($file.path). Backup corrompido ou alterado." }
}
$currentUser = "$env:USERDOMAIN\$env:USERNAME"
if ($manifest.windowsUser -ne $currentUser) {
    Write-Warning "Backup criado por $($manifest.windowsUser); usuário atual: $currentUser. As chaves DPAPI provavelmente não abrirão."
}

$connection = Get-PsicoConnection -Name $ConnectionStringName
$keysDir = Join-Path $DataRoot 'DataProtection-Keys'
$audioDir = Join-Path $DataRoot 'EncryptedAudio'

# 2. Proteção contra sobrescrita
$optionFile = New-MySqlOptionFile -Connection $connection
try {
    $tables = [int](Get-MySqlScalar -MySqlBin $MySqlBin -OptionFile $optionFile `
        -Sql "SELECT COUNT(*) FROM information_schema.tables WHERE table_schema = '$($connection.Database)'")
    $hasKeys = (Test-Path $keysDir) -and (@(Get-ChildItem $keysDir -File).Count -gt 0)
    $hasAudio = (Test-Path $audioDir) -and (@(Get-ChildItem $audioDir -File).Count -gt 0)
    $hasLocalData = $hasKeys -or $hasAudio
    $apiRunning = [bool](Get-NetTCPConnection -LocalPort 7109 -State Listen -ErrorAction SilentlyContinue)

    if (-not $Force -and ($tables -gt 0 -or $hasLocalData)) {
        throw "O banco '$($connection.Database)' ($tables tabela(s)) ou a pasta $DataRoot já têm dados. Use -Force para substituir (os arquivos atuais serão preservados em _antes-da-restauracao-*)."
    }
    if ($apiRunning -and $DataRoot -eq (Get-DefaultDataRoot) -and $ConnectionStringName -eq 'DefaultConnection') {
        throw 'A API parece estar em execução (porta 7109). Pare-a antes de restaurar os dados em uso.'
    }

    if ($hasLocalData) {
        $aside = Join-Path $DataRoot ("_antes-da-restauracao-{0}" -f (Get-Date -Format 'yyyyMMdd-HHmmss'))
        New-Item -ItemType Directory -Force $aside | Out-Null
        foreach ($dir in @($keysDir, $audioDir)) {
            if (Test-Path $dir) { Move-Item $dir (Join-Path $aside (Split-Path -Leaf $dir)) }
        }
        Write-Host "Dados locais anteriores preservados em $aside"
    }

    # 3. Banco
    Write-Host "Importando o banco em '$($connection.Database)'..."
    Invoke-MySqlTool -Executable (Join-Path $MySqlBin 'mysql.exe') `
        -Arguments @("--defaults-extra-file=$optionFile", '--default-character-set=utf8mb4', $connection.Database) `
        -StandardInput (Join-Path $BackupPath 'database.sql')
}
finally {
    Remove-Item $optionFile -Force -ErrorAction SilentlyContinue
}

# 4. Chaves e áudios
New-Item -ItemType Directory -Force $DataRoot | Out-Null
Copy-Item (Join-Path $BackupPath 'DataProtection-Keys') $keysDir -Recurse
Copy-Item (Join-Path $BackupPath 'EncryptedAudio') $audioDir -Recurse
Write-Host "Key ring e áudios copiados para $DataRoot"

# 5. Verificação com a própria API (somente contagens são exibidas)
if ($SkipVerify) {
    Write-Warning 'Verificação ignorada (-SkipVerify). Rode depois: dotnet run --project src/PsicoSaaS.Api -- --verify-protected-data'
    return
}

Write-Host 'Verificando o conteúdo protegido restaurado...'
$saved = @{}
$overrides = @{
    'ConnectionStrings__DefaultConnection' = $connection.Raw
    'LocalData__RootPath'                  = $DataRoot
    'LocalData__MigrateLegacyData'         = 'false'
    'AudioStorage__RootPath'               = ''
    'ASPNETCORE_ENVIRONMENT'               = 'Development'
}
foreach ($name in $overrides.Keys) {
    $saved[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
    [Environment]::SetEnvironmentVariable($name, $overrides[$name], 'Process')
}
try {
    & dotnet run --project (Join-Path $script:RepoRoot 'src/PsicoSaaS.Api') --no-launch-profile -- --verify-protected-data
    $exitCode = $LASTEXITCODE
}
finally {
    foreach ($name in $saved.Keys) { [Environment]::SetEnvironmentVariable($name, $saved[$name], 'Process') }
}

if ($exitCode -ne 0) {
    throw "Verificação falhou (código $exitCode): parte do conteúdo restaurado não abre com estas chaves."
}
Write-Host 'Restauração concluída e verificada.'
