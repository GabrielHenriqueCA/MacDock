<#
.SYNOPSIS
  Remove o MacDock e devolve a barra de tarefas do Windows.
.PARAMETER RemoverDados
  Também apaga %APPDATA%\MacDock (configurações) e %LOCALAPPDATA%\MacDock (cache de ícones, log).
  Sem o parâmetro, o script pergunta.
#>
[CmdletBinding()]
param([switch]$RemoverDados)

$ErrorActionPreference = 'Stop'

if (-not ('MacDockTaskbar' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;

public static class MacDockTaskbar {
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int left, top, right, bottom; }
    [StructLayout(LayoutKind.Sequential)]
    public struct APPBARDATA {
        public int cbSize; public IntPtr hWnd; public uint uCallbackMessage; public uint uEdge; public RECT rc; public IntPtr lParam;
    }
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("shell32.dll")] static extern UIntPtr SHAppBarMessage(uint msg, ref APPBARDATA d);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string c, string t);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder sb, int n);

    static APPBARDATA Novo() {
        APPBARDATA d = new APPBARDATA();
        d.cbSize = Marshal.SizeOf(typeof(APPBARDATA));
        d.hWnd = FindWindow("Shell_TrayWnd", null);
        return d;
    }
    public static int GetState() { APPBARDATA d = Novo(); return (int)SHAppBarMessage(4, ref d).ToUInt32(); }
    public static void SetState(int s) { APPBARDATA d = Novo(); d.lParam = (IntPtr)s; SHAppBarMessage(10, ref d); }

    // Mostra Shell_TrayWnd e Shell_SecondaryTrayWnd (SW_SHOW = 5).
    public static void ShowTrays() {
        EnumProc p = delegate(IntPtr h, IntPtr l) {
            StringBuilder sb = new StringBuilder(64);
            GetClassName(h, sb, 64);
            string c = sb.ToString();
            if (c == "Shell_TrayWnd" || c == "Shell_SecondaryTrayWnd") ShowWindow(h, 5);
            return true;
        };
        EnumWindows(p, IntPtr.Zero);
        GC.KeepAlive(p);
    }
}
'@
}

$pasta      = Join-Path $env:LOCALAPPDATA 'Programs\MacDock'
$atalho     = Join-Path ([Environment]::GetFolderPath('Programs')) 'MacDock.lnk'
$dadosRoam  = Join-Path $env:APPDATA 'MacDock'
$dadosLocal = Join-Path $env:LOCALAPPDATA 'MacDock'

# 1. Fecha o MacDock de forma limpa (ele devolve a barra ao sair); força só se não responder.
$rodando = Get-Process -Name MacDock -ErrorAction SilentlyContinue
if ($rodando) {
    Write-Host 'Fechando o MacDock...'
    foreach ($p in $rodando) { [void]$p.CloseMainWindow() }
    $rodando | Wait-Process -Timeout 5 -ErrorAction SilentlyContinue
    $resto = Get-Process -Name MacDock -ErrorAction SilentlyContinue
    if ($resto) { $resto | Stop-Process -Force; Start-Sleep -Milliseconds 500 }
}

# 2. Garante a barra do Windows: desliga o autohide (mantém sempre visível) e mostra as janelas.
$estado = [MacDockTaskbar]::GetState()
[MacDockTaskbar]::SetState(($estado -band (-bnot 1)) -bor 2)
[MacDockTaskbar]::ShowTrays()
Start-Sleep -Milliseconds 400
$depois = [MacDockTaskbar]::GetState()
Write-Host ("Barra do Windows: ABM_GETSTATE = {0} (autohide={1})" -f $depois, (($depois -band 1) -ne 0))
$arqEstado = Join-Path $dadosRoam 'native-taskbar.json'
if (Test-Path -LiteralPath $arqEstado) { Remove-Item -LiteralPath $arqEstado -Force -ErrorAction SilentlyContinue }

# 3. Iniciar com o Windows
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
if (Get-ItemProperty -LiteralPath $run -Name MacDock -ErrorAction SilentlyContinue) {
    Remove-ItemProperty -LiteralPath $run -Name MacDock -ErrorAction SilentlyContinue
    Write-Host 'Removido do Iniciar com o Windows.'
}

# Entrada em Configurações > Apps (criada pelo MacDock-Setup.exe)
$chaveApps = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\MacDock'
if (Test-Path -LiteralPath $chaveApps) { Remove-Item -LiteralPath $chaveApps -Recurse -Force }

# 4. Atalho e pasta do programa
if (Test-Path -LiteralPath $atalho) { Remove-Item -LiteralPath $atalho -Force }
if (Test-Path -LiteralPath $pasta) {
    # O script pode estar rodando de dentro da pasta; sai dela antes de apagar.
    Set-Location -LiteralPath $env:TEMP
    Remove-Item -LiteralPath $pasta -Recurse -Force -ErrorAction SilentlyContinue
}

# 5. Dados do usuário
$apagar = $RemoverDados.IsPresent
if (-not $apagar -and ((Test-Path -LiteralPath $dadosRoam) -or (Test-Path -LiteralPath $dadosLocal))) {
    if ([Environment]::UserInteractive -and -not [Console]::IsInputRedirected) {
        $r = Read-Host 'Apagar também as configurações e o cache do MacDock? (s/N)'
        $apagar = ($r -match '^(s|sim|y|yes)$')
    }
}
if ($apagar) {
    foreach ($d in @($dadosRoam, $dadosLocal)) {
        if (Test-Path -LiteralPath $d) { Remove-Item -LiteralPath $d -Recurse -Force -ErrorAction SilentlyContinue }
    }
    Write-Host 'Configurações e cache removidos.'
} else {
    Write-Host 'Configurações mantidas (use -RemoverDados para apagar).'
}

Write-Host 'MacDock desinstalado.'
