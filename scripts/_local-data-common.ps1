# Funções compartilhadas por backup-local-data.ps1 e restore-local-data.ps1 (Windows PowerShell 5.1+).
# Nenhuma função imprime senhas: a credencial do MySQL vai para um arquivo de opções temporário,
# legível só pelo usuário atual, apagado ao final.

$script:RepoRoot = Split-Path -Parent $PSScriptRoot
$script:UserSecretsId = 'psicosaas-api-6f0d2b1e-4c1a-4a53-9a77-2f6d6b8e0c11'

function Get-DefaultDataRoot {
    return (Join-Path $env:LOCALAPPDATA 'PsicoSaaS')
}

function Get-PsicoConnection {
    param([Parameter(Mandatory)] [string]$Name)

    $secretsPath = Join-Path $env:APPDATA "Microsoft\UserSecrets\$script:UserSecretsId\secrets.json"
    if (-not (Test-Path $secretsPath)) {
        throw "User Secrets não encontrados. Rode scripts/setup-local-secrets.ps1 (ver README)."
    }

    $secrets = Get-Content $secretsPath -Raw -Encoding UTF8 | ConvertFrom-Json
    $raw = $secrets."ConnectionStrings:$Name"
    if ([string]::IsNullOrWhiteSpace($raw)) {
        throw "ConnectionStrings:$Name não está configurada nos User Secrets."
    }

    $parts = @{}
    foreach ($pair in $raw.Split(';')) {
        if ($pair -match '^\s*([^=]+?)\s*=\s*(.*)$') {
            $parts[$Matches[1].ToLowerInvariant()] = $Matches[2]
        }
    }

    $connection = [ordered]@{
        Server   = if ($parts['server']) { $parts['server'] } else { 'localhost' }
        Port     = if ($parts['port']) { $parts['port'] } else { '3306' }
        Database = $parts['database']
        User     = if ($parts['user id']) { $parts['user id'] } elseif ($parts['uid']) { $parts['uid'] } else { $parts['user'] }
        Password = if ($parts['password']) { $parts['password'] } else { $parts['pwd'] }
        Raw      = $raw
    }
    if (-not $connection.Database -or -not $connection.User) {
        throw "ConnectionStrings:$Name incompleta (Database/User)."
    }

    return $connection
}

function New-MySqlOptionFile {
    param([Parameter(Mandatory)] $Connection)

    $path = Join-Path ([System.IO.Path]::GetTempPath()) ("psicosaas-mysql-{0}.cnf" -f [guid]::NewGuid().ToString('N'))
    New-Item -ItemType File -Path $path -Force | Out-Null
    # Só o usuário atual lê o arquivo (herança removida antes de gravar a senha).
    & icacls $path /inheritance:r /grant:r "$($env:USERNAME):(R,W)" | Out-Null

    $escape = { param($v) '"' + $v.Replace('\', '\\').Replace('"', '\"') + '"' }
    $content = @(
        '[client]'
        "host=$($Connection.Server)"
        "port=$($Connection.Port)"
        "user=$(& $escape $Connection.User)"
        "password=$(& $escape $Connection.Password)"
    ) -join "`n"
    [System.IO.File]::WriteAllText($path, $content + "`n", (New-Object System.Text.UTF8Encoding($false)))
    return $path
}

function Invoke-MySqlTool {
    param(
        [Parameter(Mandatory)] [string]$Executable,
        [Parameter(Mandatory)] [string[]]$Arguments,
        [string]$StandardInput
    )

    $errorFile = [System.IO.Path]::GetTempFileName()
    try {
        $quoted = $Arguments | ForEach-Object { if ($_ -match '\s') { '"' + $_ + '"' } else { $_ } }
        $start = @{
            FilePath               = $Executable
            ArgumentList           = ($quoted -join ' ')
            NoNewWindow            = $true
            Wait                   = $true
            PassThru               = $true
            RedirectStandardError  = $errorFile
        }
        if ($StandardInput) { $start.RedirectStandardInput = $StandardInput }

        $process = Start-Process @start
        if ($process.ExitCode -ne 0) {
            $details = (Get-Content $errorFile -Raw)
            throw "$(Split-Path -Leaf $Executable) terminou com código $($process.ExitCode): $details"
        }
    }
    finally {
        Remove-Item $errorFile -Force -ErrorAction SilentlyContinue
    }
}

function Get-MySqlScalar {
    param([string]$MySqlBin, [string]$OptionFile, [string]$Sql)

    $out = [System.IO.Path]::GetTempFileName()
    $err = [System.IO.Path]::GetTempFileName()
    try {
        $process = Start-Process -FilePath (Join-Path $MySqlBin 'mysql.exe') -NoNewWindow -Wait -PassThru `
            -ArgumentList "--defaults-extra-file=`"$OptionFile`" --batch --skip-column-names -e `"$Sql`"" `
            -RedirectStandardOutput $out -RedirectStandardError $err
        if ($process.ExitCode -ne 0) { throw "mysql.exe falhou: $(Get-Content $err -Raw)" }
        $text = Get-Content $out -Raw
        if ($null -eq $text) { return '' }  # consulta sem linhas
        return $text.Trim()
    }
    finally {
        Remove-Item $out, $err -Force -ErrorAction SilentlyContinue
    }
}

function Protect-Folder {
    param([Parameter(Mandatory)] [string]$Path)
    # Backup contém dados pessoais de pacientes: acesso só para o usuário atual.
    & icacls $Path /inheritance:r /grant:r "$($env:USERNAME):(OI)(CI)F" | Out-Null
}

function Get-RelativeFiles {
    param([Parameter(Mandatory)] [string]$Root)
    if (-not (Test-Path $Root)) { return @() }
    $rootFull = (Resolve-Path $Root).Path.TrimEnd('\')
    return Get-ChildItem $Root -Recurse -File | ForEach-Object {
        [pscustomobject]@{ Full = $_.FullName; Relative = $_.FullName.Substring($rootFull.Length + 1) }
    }
}
