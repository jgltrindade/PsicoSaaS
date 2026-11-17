<#
.SYNOPSIS
  Backup completo dos dados locais do PsicoSaaS: banco MySQL + key ring do Data Protection + áudios.

.DESCRIPTION
  Os três itens precisam ser guardados JUNTOS: os registros clínicos (no banco) e os áudios só
  podem ser abertos com as chaves do key ring do mesmo backup.

  Gera <Destino>\psicosaas-AAAAMMDD-HHMMSS\ com:
    database.sql            dump do banco (mysqldump, transação única)
    DataProtection-Keys\    chaves (XML cifrado por DPAPI do usuário Windows atual)
    EncryptedAudio\         áudios criptografados
    manifest.json           data, origem e SHA-256 de cada arquivo

  O backup contém dados pessoais de pacientes: a pasta fica acessível só para o usuário atual.
  Por causa da DPAPI, só é restaurável pelo MESMO usuário Windows (ver docs/seguranca-local.md).
  A caixa de saída (DevOutbox) não entra: contém apenas links temporários.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File scripts/backup-local-data.ps1
.EXAMPLE
  powershell -ExecutionPolicy Bypass -File scripts/backup-local-data.ps1 -Destination D:\Backups\PsicoSaaS
#>
[CmdletBinding()]
param(
    [string]$Destination = (Join-Path $env:USERPROFILE 'PsicoSaaS-Backups'),
    [string]$DataRoot,
    [string]$ConnectionStringName = 'DefaultConnection',
    [string]$MySqlBin = 'C:\Program Files\MySQL\MySQL Server 8.4\bin'
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '_local-data-common.ps1')

if (-not $DataRoot) { $DataRoot = Get-DefaultDataRoot }
$keysDir = Join-Path $DataRoot 'DataProtection-Keys'
$audioDir = Join-Path $DataRoot 'EncryptedAudio'

if (-not (Get-ChildItem $keysDir -Filter 'key-*.xml' -ErrorAction SilentlyContinue)) {
    throw "Nenhuma chave em $keysDir. Inicie a API ao menos uma vez (ela migra/cria o key ring) antes do backup."
}

$connection = Get-PsicoConnection -Name $ConnectionStringName
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$target = Join-Path $Destination "psicosaas-$stamp"
New-Item -ItemType Directory -Force $target | Out-Null
Protect-Folder $target

Write-Host "Backup em $target"
$optionFile = New-MySqlOptionFile -Connection $connection
try {
    Write-Host "  - banco '$($connection.Database)' (mysqldump)..."
    Invoke-MySqlTool -Executable (Join-Path $MySqlBin 'mysqldump.exe') -Arguments @(
        "--defaults-extra-file=$optionFile",
        '--single-transaction', '--no-tablespaces', '--routines', '--triggers',
        '--set-gtid-purged=OFF', '--default-character-set=utf8mb4',
        "--result-file=$(Join-Path $target 'database.sql')",
        $connection.Database)
}
finally {
    Remove-Item $optionFile -Force -ErrorAction SilentlyContinue
}

Write-Host '  - key ring e áudios...'
Copy-Item $keysDir (Join-Path $target 'DataProtection-Keys') -Recurse
if (Test-Path $audioDir) {
    Copy-Item $audioDir (Join-Path $target 'EncryptedAudio') -Recurse
} else {
    New-Item -ItemType Directory (Join-Path $target 'EncryptedAudio') | Out-Null
}

$files = Get-RelativeFiles $target | ForEach-Object {
    [ordered]@{
        path   = $_.Relative
        size   = (Get-Item $_.Full).Length
        sha256 = (Get-FileHash $_.Full -Algorithm SHA256).Hash
    }
}
$manifest = [ordered]@{
    format         = 'psicosaas-local-backup/1'
    createdAtUtc   = (Get-Date).ToUniversalTime().ToString('o')
    machine        = $env:COMPUTERNAME
    windowsUser    = "$env:USERDOMAIN\$env:USERNAME"
    database       = $connection.Database
    keyCount       = @(Get-ChildItem (Join-Path $target 'DataProtection-Keys') -Filter 'key-*.xml').Count
    audioFileCount = @(Get-ChildItem (Join-Path $target 'EncryptedAudio') -Filter '*.bin').Count
    files          = @($files)
}
$manifest | ConvertTo-Json -Depth 4 | Set-Content (Join-Path $target 'manifest.json') -Encoding UTF8

Write-Host ''
Write-Host "Backup concluído: $($manifest.keyCount) chave(s), $($manifest.audioFileCount) áudio(s), banco '$($connection.Database)'."
Write-Host "Restaurável apenas pelo usuário Windows $($manifest.windowsUser) (chaves protegidas por DPAPI)."
Write-Host 'Para conferir: scripts/restore-local-data.ps1 -BackupPath <pasta> -ConnectionStringName TestConnection -DataRoot <pasta temporária>'
