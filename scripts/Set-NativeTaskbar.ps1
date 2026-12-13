<#
.SYNOPSIS
  Oculta ou mostra a barra de tarefas nativa (ocultar automaticamente) via SHAppBarMessage.

.DESCRIPTION
  -Mode Hide : liga "Ocultar automaticamente a barra de tarefas" (ABM_SETSTATE, sem reiniciar o Explorer).
  -Mode Show : desliga o ocultar automaticamente e devolve widget/busca ao estado salvo.
  -Mode Status : só mostra o estado atual (ABM_GETSTATE).
  Antes do primeiro Hide, se não existir nenhum backup, roda Backup-Taskbar.ps1.

.PARAMETER HideWidgets
  No Hide, também esconde o botão de Widgets (HKCU ...\Explorer\Advanced\TaskbarDa = 0).

.PARAMETER HideSearch
  No Hide, também esconde a caixa de busca (HKCU ...\Search\SearchboxTaskbarMode = 0).
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Hide', 'Show', 'Status')][string]$Mode,
    [switch]$HideWidgets,
    [switch]$HideSearch
)

$ErrorActionPreference = 'Stop'

if (-not ('NativeTaskbar' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;

public static class NativeTaskbar {
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int left, top, right, bottom; }

    [StructLayout(LayoutKind.Sequential)]
    public struct APPBARDATA {
        public int cbSize;
        public IntPtr hWnd;
        public uint uCallbackMessage;
        public uint uEdge;
        public RECT rc;
        public IntPtr lParam;
    }

    const uint ABM_GETSTATE = 4;
    const uint ABM_SETSTATE = 10;
    public const int ABS_AUTOHIDE = 1;
    public const int ABS_ALWAYSONTOP = 2;

    [DllImport("shell32.dll")] static extern UIntPtr SHAppBarMessage(uint msg, ref APPBARDATA data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);

    static APPBARDATA Novo() {
        APPBARDATA d = new APPBARDATA();
        d.cbSize = Marshal.SizeOf(typeof(APPBARDATA));
        d.hWnd = FindWindow("Shell_TrayWnd", null);
        return d;
    }

    // Retorna o bitmask: 1 = ocultar automaticamente, 2 = sempre visível (always on top)
    public static int GetState() {
        APPBARDATA d = Novo();
        return (int)SHAppBarMessage(ABM_GETSTATE, ref d).ToUInt32();
    }

    public static void SetState(int state) {
        APPBARDATA d = Novo();
        d.lParam = (IntPtr)state;
        SHAppBarMessage(ABM_SETSTATE, ref d);
    }
}
'@
}

function Write-Estado([string]$rotulo) {
    $s = [NativeTaskbar]::GetState()
    $auto = (($s -band 1) -ne 0)
    Write-Host ("{0}: ABM_GETSTATE = {1} (autohide={2}, alwaysOnTop={3})" -f $rotulo, $s, $auto, (($s -band 2) -ne 0))
    return $s
}

$raizBackup  = Join-Path $PSScriptRoot 'backup'
$arqEstado   = Join-Path $raizBackup 'native-state.json'
$chaveAdv    = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced'
$chaveSearch = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Search'

function Get-ValorReg($caminho, $nome) {
    $p = Get-ItemProperty -LiteralPath $caminho -Name $nome -ErrorAction SilentlyContinue
    if ($p) { return $p.$nome } else { return $null }
}

if ($Mode -eq 'Status') { [void](Write-Estado 'Estado atual'); return }

$antes = Write-Estado 'Antes'

if ($Mode -eq 'Hide') {
    # Garante um backup antes do primeiro Hide
    $temBackup = (Test-Path -LiteralPath $raizBackup) -and
        (Get-ChildItem -LiteralPath $raizBackup -Directory -ErrorAction SilentlyContinue |
         Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName 'manifest.json') })
    if (-not $temBackup) {
        Write-Host 'Nenhum backup encontrado. Rodando Backup-Taskbar.ps1 primeiro...'
        & (Join-Path $PSScriptRoot 'Backup-Taskbar.ps1') | Out-Null
    }

    # Guarda o estado original uma vez só (não sobrescreve se já houver)
    if (-not (Test-Path -LiteralPath $arqEstado)) {
        [ordered]@{
            TaskbarDa           = Get-ValorReg $chaveAdv 'TaskbarDa'
            SearchboxTaskbarMode = Get-ValorReg $chaveSearch 'SearchboxTaskbarMode'
        } | ConvertTo-Json | Set-Content -LiteralPath $arqEstado -Encoding UTF8
    }

    # Liga o autohide preservando o bit always-on-top
    [NativeTaskbar]::SetState($antes -bor [NativeTaskbar]::ABS_AUTOHIDE)

    if ($HideWidgets) {
        try { Set-ItemProperty -LiteralPath $chaveAdv -Name TaskbarDa -Value 0 -Type DWord; Write-Host 'Widgets ocultos.' }
        catch { Write-Warning "Não foi possível ocultar o widget: $($_.Exception.Message)" }
    }
    if ($HideSearch) {
        try { Set-ItemProperty -LiteralPath $chaveSearch -Name SearchboxTaskbarMode -Value 0 -Type DWord; Write-Host 'Busca oculta.' }
        catch { Write-Warning "Não foi possível ocultar a busca: $($_.Exception.Message)" }
    }
}
else {
    # Show: desliga o autohide e devolve ao estado salvo
    $orig = $null
    if (Test-Path -LiteralPath $arqEstado) { $orig = Get-Content -LiteralPath $arqEstado -Raw | ConvertFrom-Json }
    # Show sempre desliga o autohide e deixa a barra sempre visível
    $alvo = ($antes -band (-bnot [NativeTaskbar]::ABS_AUTOHIDE)) -bor [NativeTaskbar]::ABS_ALWAYSONTOP
    [NativeTaskbar]::SetState($alvo)

    if ($orig) {
        try { if ($null -ne $orig.TaskbarDa) { Set-ItemProperty -LiteralPath $chaveAdv -Name TaskbarDa -Value ([int]$orig.TaskbarDa) -Type DWord } } catch { Write-Warning $_.Exception.Message }
        try { if ($null -ne $orig.SearchboxTaskbarMode) { Set-ItemProperty -LiteralPath $chaveSearch -Name SearchboxTaskbarMode -Value ([int]$orig.SearchboxTaskbarMode) -Type DWord } } catch { Write-Warning $_.Exception.Message }
    }
}

Start-Sleep -Milliseconds 400
[void](Write-Estado 'Depois')
