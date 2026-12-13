<#
.SYNOPSIS
  Gera dist\MacDock-Setup-<versao>-win-x64.exe (instalador de dois cliques: o próprio exe único, que
  se instala sozinho) e dist\MacDock-<versao>-win-x64.zip (exe + scripts de instalação + LEIAME).
#>
[CmdletBinding()]
param([string]$Configuration = 'Release')

$ErrorActionPreference = 'Stop'
$raiz = Split-Path -Parent $PSScriptRoot
$csproj = Join-Path $raiz 'src\MacDock.App\MacDock.App.csproj'

[xml]$xml = Get-Content -LiteralPath $csproj -Raw
$versao = ($xml.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ } | Select-Object -First 1)
if (-not $versao) { throw 'Version não encontrada no csproj.' }

$dist  = Join-Path $raiz 'dist'
$stage = Join-Path $dist 'pacote'
$zip   = Join-Path $dist "MacDock-$versao-win-x64.zip"
$setup = Join-Path $dist "MacDock-Setup-$versao-win-x64.exe"
if (Test-Path -LiteralPath $dist) { Remove-Item -LiteralPath $dist -Recurse -Force }
New-Item -ItemType Directory -Force -Path $stage | Out-Null

$pub = Join-Path $dist 'publish'
dotnet publish $csproj -c $Configuration -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o $pub
if ($LASTEXITCODE -ne 0) { throw "dotnet publish falhou ($LASTEXITCODE)." }

Copy-Item -LiteralPath (Join-Path $pub 'MacDock.exe') -Destination $stage
# Instalador de dois cliques: o mesmo exe; fora de %LOCALAPPDATA%\Programs\MacDock ele oferece instalar.
Copy-Item -LiteralPath (Join-Path $pub 'MacDock.exe') -Destination $setup
Copy-Item -LiteralPath (Join-Path $raiz 'installer\Install-MacDock.ps1') -Destination $stage
Copy-Item -LiteralPath (Join-Path $raiz 'installer\Uninstall-MacDock.ps1') -Destination $stage

@"
MacDock $versao (Windows 11 x64)

INSTALAR
Mais simples: de dois cliques no MacDock.exe e clique em Instalar.
Alternativa avancada (PowerShell):
1. Extraia TODO o zip numa pasta.
2. Botao direito em Install-MacDock.ps1 > Executar com PowerShell.
   (ou: powershell -ExecutionPolicy Bypass -File Install-MacDock.ps1)
Instala em %LOCALAPPDATA%\Programs\MacDock, sem administrador.

AVISO DO SMARTSCREEN
O MacDock.exe nao e assinado. Se o Windows mostrar "O Windows protegeu o seu PC",
clique em "Mais informacoes" > "Executar assim mesmo". Voce tambem pode clicar com o
botao direito no zip > Propriedades > marcar "Desbloquear" antes de extrair.

DESINSTALAR
Configuracoes > Apps > MacDock > Desinstalar, ou bandeja > Desinstalar o MacDock.
Pelo PowerShell:
powershell -ExecutionPolicy Bypass -File Uninstall-MacDock.ps1
(acrescente -RemoverDados para apagar tambem configuracoes e cache)

SE A BARRA DO WINDOWS NAO VOLTAR
Ctrl+Shift+Esc > Executar nova tarefa > explorer.exe, ou rode o Uninstall-MacDock.ps1.

Licenca MIT. Codigo e documentacao: ver o README do repositorio.
"@ | Set-Content -LiteralPath (Join-Path $stage 'LEIAME.txt') -Encoding UTF8

Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip -Force
Remove-Item -LiteralPath $stage, $pub -Recurse -Force
foreach ($f in @($setup, $zip)) {
    Write-Host "Gerado: $f ($([math]::Round((Get-Item -LiteralPath $f).Length / 1MB, 1)) MB)"
}
