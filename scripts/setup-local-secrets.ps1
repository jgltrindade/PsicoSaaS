<#
.SYNOPSIS
  Prepara segredos locais do PsicoSaaS (Windows PowerShell 5.1+).

.DESCRIPTION
  - Gera uma senha aleatória para o usuário MySQL da aplicação (psicosaas_app).
  - Gera a chave de assinatura JWT (512 bits, Base64).
  - Grava ConnectionStrings:DefaultConnection, ConnectionStrings:TestConnection e Jwt:SigningKey
    nos User Secrets do projeto src/PsicoSaaS.Api.
  - Gera .local/mysql-setup.sql (ignorado pelo Git) para criar os bancos e o usuário.

  Nenhum segredo é exibido no console. Rodar novamente gera NOVOS segredos; nesse caso,
  execute o .local/mysql-setup.sql de novo para atualizar a senha do usuário no MySQL.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File scripts/setup-local-secrets.ps1
#>
[CmdletBinding()]
param(
    [string]$MySqlHost = 'localhost',
    [int]$MySqlPort = 3306
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$apiProject = Join-Path $root 'src/PsicoSaaS.Api'

$rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
function New-RandomBytes([int]$count) {
    $buffer = New-Object byte[] $count
    $rng.GetBytes($buffer)
    return , $buffer
}

$alphabet = 'ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789'
$password = -join ((New-RandomBytes 28) | ForEach-Object { $alphabet[$_ % $alphabet.Length] })
$jwtKey = [Convert]::ToBase64String((New-RandomBytes 64))

$localDir = Join-Path $root '.local'
New-Item -ItemType Directory -Force $localDir | Out-Null

$sql = @"
-- PsicoSaaS: criação dos bancos e do usuário local da aplicação.
-- Gerado por scripts/setup-local-secrets.ps1; contém senha. NÃO versionar.
-- Execute (PowerShell):  & "C:\Program Files\MySQL\MySQL Server 8.4\bin\mysql.exe" -u root -p -e "source .local/mysql-setup.sql"

CREATE DATABASE IF NOT EXISTS psicosaas      CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci;
CREATE DATABASE IF NOT EXISTS psicosaas_test CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci;

CREATE USER IF NOT EXISTS 'psicosaas_app'@'localhost' IDENTIFIED BY '$password';
ALTER USER 'psicosaas_app'@'localhost' IDENTIFIED BY '$password';

-- Permissões restritas aos dois bancos do projeto (DDL necessário para migrations).
GRANT ALL PRIVILEGES ON psicosaas.*      TO 'psicosaas_app'@'localhost';
GRANT ALL PRIVILEGES ON psicosaas_test.* TO 'psicosaas_app'@'localhost';
FLUSH PRIVILEGES;
"@
[IO.File]::WriteAllText((Join-Path $localDir 'mysql-setup.sql'), $sql, (New-Object Text.UTF8Encoding $false))

$baseConnection = "Server=$MySqlHost;Port=$MySqlPort;User ID=psicosaas_app;Password=$password;"
dotnet user-secrets set 'ConnectionStrings:DefaultConnection' "${baseConnection}Database=psicosaas;" --project $apiProject | Out-Null
dotnet user-secrets set 'ConnectionStrings:TestConnection' "${baseConnection}Database=psicosaas_test;" --project $apiProject | Out-Null
dotnet user-secrets set 'Jwt:SigningKey' $jwtKey --project $apiProject | Out-Null

Write-Host 'User Secrets configurados: ConnectionStrings:DefaultConnection, ConnectionStrings:TestConnection, Jwt:SigningKey.'
Write-Host 'Próximo passo (pede a senha do root do MySQL):'
Write-Host '  & "C:\Program Files\MySQL\MySQL Server 8.4\bin\mysql.exe" -u root -p -e "source .local/mysql-setup.sql"'
