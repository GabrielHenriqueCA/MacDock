<#
.SYNOPSIS
  Restaura a barra de tarefas nativa a partir de um backup do Backup-Taskbar.ps1.

.DESCRIPTION
  Importa os .reg (somente HKCU), restaura os atalhos fixados, reinicia o
  explorer.exe de forma segura e confirma que a barra voltou.

.PARAMETER BackupPath
  Pasta do backup (scripts\backup\<data-hora>). Padrão: o backup mais recente.

.PARAMETER SemReiniciar
  Não reinicia o explorer.exe (útil em testes).
#>
[CmdletBinding()]
param(
    [string]$BackupPath,
    [switch]$SemReiniciar
)

$ErrorActionPreference = 'Stop'
$raizBackups = Join-Path $PSScriptRoot 'backup'

# Escolhe o backup mais recente se nenhum foi informado
if (-not $BackupPath) {
    if (-not (Test-Path -LiteralPath $raizBackups)) { throw "Nenhum backup encontrado em $raizBackups. Rode Backup-Taskbar.ps1 antes." }
    $ultimo = Get-ChildItem -LiteralPath $raizBackups -Directory |
        Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName 'manifest.json') } |
        Sort-Object Name -Descending | Select-Object -First 1
    if (-not $ultimo) { throw "Nenhum backup com manifest.json em $raizBackups." }
    $BackupPath = $ultimo.FullName
}
if (-not (Test-Path -LiteralPath (Join-Path $BackupPath 'manifest.json'))) {
    throw "manifest.json não encontrado em $BackupPath"
}
Write-Host "Restaurando de: $BackupPath"
$manifest = Get-Content -LiteralPath (Join-Path $BackupPath 'manifest.json') -Raw -Encoding UTF8 | ConvertFrom-Json

# 1) Importa os .reg (só aceita arquivos do manifesto e recusa qualquer HKLM)
foreach ($item in $manifest.registro) {
    if (-not $item.exportou -or -not $item.arquivo) { Write-Warning "Pulando $($item.nome): não foi exportado no backup."; continue }
    $reg = Join-Path $BackupPath $item.arquivo
    if (-not (Test-Path -LiteralPath $reg)) { Write-Warning "Arquivo ausente: $reg"; continue }
    if (Select-String -LiteralPath $reg -Pattern '^\[HKEY_LOCAL_MACHINE' -Quiet) {
        Write-Warning "Recusado (contém HKLM): $reg"; continue
    }
    $ErrorActionPreference = 'Continue'
    & reg.exe import $reg 2>&1 | Out-Null
    $codigo = $LASTEXITCODE
    $ErrorActionPreference = 'Stop'
    if ($codigo -eq 0) { Write-Host "[ok]    Importado $($item.arquivo)" }
    else { Write-Warning "Importação parcial/falha de $($item.arquivo) (código $codigo). No Windows 11 alguns valores protegidos (ex.: TaskbarDa em Advanced) recusam escrita; o restante é importado." }
}

# 2) Restaura os atalhos fixados
$fx = $manifest.atalhosFixados
if ($fx.copiou -and $fx.pasta) {
    $origem  = Join-Path $BackupPath $fx.pasta
    $destino = $fx.origem
    if (Test-Path -LiteralPath $origem) {
        if (-not (Test-Path -LiteralPath $destino)) { New-Item -ItemType Directory -Path $destino -Force | Out-Null }
        Copy-Item -Path (Join-Path $origem '*') -Destination $destino -Recurse -Force
        Write-Host "[ok]    Atalhos fixados restaurados em $destino"
    }
}

# 3) Reinicia o explorer.exe com segurança
if (-not $SemReiniciar) {
    Write-Host 'Reiniciando o explorer.exe...'
    Stop-Process -Name explorer -Force -ErrorAction SilentlyContinue
    # O Windows costuma relançar o Explorer sozinho; espera até 8 s
    $volta = $false
    for ($i = 0; $i -lt 16; $i++) {
        Start-Sleep -Milliseconds 500
        if (Get-Process -Name explorer -ErrorAction SilentlyContinue) { $volta = $true; break }
    }
    if (-not $volta) {
        Write-Host 'Explorer não voltou sozinho, iniciando manualmente...'
        Start-Process explorer.exe
        for ($i = 0; $i -lt 16 -and -not $volta; $i++) {
            Start-Sleep -Milliseconds 500
            if (Get-Process -Name explorer -ErrorAction SilentlyContinue) { $volta = $true }
        }
    }
    # Confirma a existência da janela da barra (Shell_TrayWnd)
    Start-Sleep -Seconds 2
    $barra = $false
    if (-not ('TaskbarCheck' -as [type])) {
        Add-Type -TypeDefinition @'
using System; using System.Runtime.InteropServices;
public static class TaskbarCheck {
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr FindWindow(string c, string t);
}
'@
    }
    $barra = ([TaskbarCheck]::FindWindow('Shell_TrayWnd', $null) -ne [IntPtr]::Zero)
    if ($volta -and $barra) { Write-Host 'Confirmado: explorer.exe rodando e barra de tarefas presente.' }
    else { Write-Warning "Verifique: explorer rodando=$volta, barra presente=$barra. Se a barra não aparecer, rode 'explorer.exe' pelo Executar nova tarefa." }
} else {
    Write-Host 'Explorer não reiniciado (-SemReiniciar). Algumas mudanças só aparecem após reiniciar.'
}
Write-Host 'Restauração concluída.'
