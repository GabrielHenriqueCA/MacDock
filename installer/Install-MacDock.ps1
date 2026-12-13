<#
.SYNOPSIS
  Instala o MacDock para o usuário atual (sem administrador, só HKCU e pastas do próprio usuário).
.DESCRIPTION
  Copia MacDock.exe para %LOCALAPPDATA%\Programs\MacDock, cria o atalho no Menu Iniciar e abre o app.
  O MacDock se registra sozinho em "Iniciar com o Windows" na primeira abertura (dá para desligar na bandeja).
#>
[CmdletBinding()]
param([switch]$NaoAbrir)

$ErrorActionPreference = 'Stop'

$origem = Join-Path $PSScriptRoot 'MacDock.exe'
if (-not (Test-Path -LiteralPath $origem)) {
    throw "MacDock.exe não encontrado ao lado deste script ($PSScriptRoot). Extraia o zip inteiro antes de instalar."
}

$pasta   = Join-Path $env:LOCALAPPDATA 'Programs\MacDock'
$destino = Join-Path $pasta 'MacDock.exe'
$atalho  = Join-Path ([Environment]::GetFolderPath('Programs')) 'MacDock.lnk'

# Fecha uma versão em execução (senão o arquivo fica em uso).
$rodando = Get-Process -Name MacDock -ErrorAction SilentlyContinue
if ($rodando) {
    Write-Host 'Fechando o MacDock em execução...'
    foreach ($p in $rodando) { [void]$p.CloseMainWindow() }
    $rodando | Wait-Process -Timeout 5 -ErrorAction SilentlyContinue
    Get-Process -Name MacDock -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Milliseconds 500
}

New-Item -ItemType Directory -Force -Path $pasta | Out-Null
Copy-Item -LiteralPath $origem -Destination $destino -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Uninstall-MacDock.ps1') -Destination $pasta -Force -ErrorAction SilentlyContinue
Unblock-File -LiteralPath $destino -ErrorAction SilentlyContinue

$sh = New-Object -ComObject WScript.Shell
$lnk = $sh.CreateShortcut($atalho)
$lnk.TargetPath = $destino
$lnk.WorkingDirectory = $pasta
$lnk.Description = 'MacDock, Dock estilo macOS'
$lnk.IconLocation = "$destino,0"
$lnk.Save()

Write-Host "MacDock instalado em $pasta"
Write-Host "Atalho criado no Menu Iniciar."

if (-not $NaoAbrir) {
    Start-Process -FilePath $destino -WorkingDirectory $pasta
    Write-Host 'MacDock aberto. Para sair: ícone na bandeja > Sair do MacDock.'
}
