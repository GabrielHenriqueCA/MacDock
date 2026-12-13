<#
.SYNOPSIS
  Faz backup das configurações da barra de tarefas nativa do Windows (somente HKCU).

.DESCRIPTION
  Cria scripts\backup\<data-hora>\ com:
    - Advanced.reg, StuckRects3.reg, Taskband.reg, Search.reg (reg export)
    - pasta TaskBar\ (atalhos fixados em Quick Launch\User Pinned\TaskBar)
    - manifest.json descrevendo o que foi salvo
  Nunca toca em HKLM. Não altera nada no sistema, só lê e copia.

.PARAMETER BackupRoot
  Pasta onde os backups ficam (padrão: scripts\backup ao lado deste script).

.OUTPUTS
  Escreve o caminho do backup criado no pipeline.
#>
[CmdletBinding()]
param(
    [string]$BackupRoot = (Join-Path $PSScriptRoot 'backup')
)

$ErrorActionPreference = 'Stop'

# Chaves do registro (apenas HKCU) que definem o comportamento da barra
$chaves = @(
    @{ Nome = 'Advanced';    Caminho = 'HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced' },
    @{ Nome = 'StuckRects3'; Caminho = 'HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\StuckRects3' },
    @{ Nome = 'Taskband';    Caminho = 'HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Taskband' },
    @{ Nome = 'Search';      Caminho = 'HKCU\Software\Microsoft\Windows\CurrentVersion\Search' }
)

# Pasta com os atalhos fixados na barra
$pastaFixados = Join-Path $env:APPDATA 'Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar'

# Cria a pasta do backup: scripts\backup\yyyy-MM-dd_HH-mm-ss
$stamp   = Get-Date -Format 'yyyy-MM-dd_HH-mm-ss'
$destino = Join-Path $BackupRoot $stamp
New-Item -ItemType Directory -Path $destino -Force | Out-Null

$itensReg = @()
foreach ($c in $chaves) {
    $arquivo = Join-Path $destino ($c.Nome + '.reg')
    # Garantia: só HKCU
    if ($c.Caminho -notlike 'HKCU\*') { throw "Chave fora do HKCU recusada: $($c.Caminho)" }
    # reg.exe escreve em stderr quando a chave não existe; evita que isso vire erro fatal
    $ErrorActionPreference = 'Continue'
    & reg.exe export $c.Caminho $arquivo /y 2>&1 | Out-Null
    $ErrorActionPreference = 'Stop'
    $ok = ($LASTEXITCODE -eq 0) -and (Test-Path -LiteralPath $arquivo)
    if ($ok) {
        Write-Host "[ok]    $($c.Nome) -> $arquivo"
    } else {
        # A chave pode não existir neste Windows (ex.: StuckRects3 em alguns estados)
        Write-Warning "Não foi possível exportar $($c.Caminho) (a chave pode não existir)."
    }
    $itensReg += [ordered]@{
        nome     = $c.Nome
        chave    = $c.Caminho
        arquivo  = if ($ok) { $c.Nome + '.reg' } else { $null }
        exportou = $ok
    }
}

# Copia os atalhos fixados
$fixados = [ordered]@{
    origem   = '%APPDATA%\Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar'
    pasta    = $null
    arquivos = @()
    copiou   = $false
}
if (Test-Path -LiteralPath $pastaFixados) {
    $copia = Join-Path $destino 'TaskBar'
    Copy-Item -LiteralPath $pastaFixados -Destination $copia -Recurse -Force
    $fixados.pasta    = 'TaskBar'
    $fixados.arquivos = @(Get-ChildItem -LiteralPath $copia -Recurse -File | ForEach-Object { $_.Name })
    $fixados.copiou   = $true
    Write-Host "[ok]    Atalhos fixados ($($fixados.arquivos.Count)) -> $copia"
} else {
    Write-Warning "Pasta de atalhos fixados não existe: $pastaFixados"
}

# Manifesto
$manifest = [ordered]@{
    # Sem nome do computador nem do usuário: o backup pode acabar copiado ou compartilhado.
    criadoEm   = (Get-Date).ToString('o')
    versaoOS   = [Environment]::OSVersion.Version.ToString()
    somenteHKCU = $true
    registro   = $itensReg
    atalhosFixados = $fixados
}
$manifest | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $destino 'manifest.json') -Encoding UTF8

Write-Host "Backup concluído: $destino"
$destino
