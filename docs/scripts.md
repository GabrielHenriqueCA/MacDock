# Scripts da barra de tarefas nativa

Todos ficam em `scripts\`, rodam no PowerShell 5.1 e mexem **só em HKCU** (nunca HKLM).

Rode os comandos abaixo a partir da raiz do repositório (a pasta onde você clonou o MacDock):

```powershell
cd <pasta-do-repositorio>
```

Os scripts acham as próprias pastas por `$PSScriptRoot`, então funcionam em qualquer caminho.
Os backups ficam em `scripts\backup\`, que está no `.gitignore`: eles têm o seu registro (HKCU) e os
seus atalhos fixados. Não publique essa pasta.

## Backup-Taskbar.ps1

Salva o estado atual da barra em `scripts\backup\<aaaa-MM-dd_HH-mm-ss>\`:

- `Advanced.reg`, `StuckRects3.reg`, `Taskband.reg`, `Search.reg` (chaves em `HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\...` e `...\Search`)
- `TaskBar\` (cópia dos atalhos fixados de `%APPDATA%\Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar`)
- `manifest.json` (o que foi salvo e de onde)

```powershell
powershell -File scripts\Backup-Taskbar.ps1
```

Não altera nada no sistema.

## Restore-Taskbar.ps1

Importa os `.reg` (só os quatro nomes conhecidos e só chaves da barra em HKCU; qualquer outra chave faz o arquivo ser recusado), restaura os atalhos fixados, reinicia o `explorer.exe` (Stop-Process e, se não voltar sozinho em ~8 s, Start-Process) e confirma que a barra existe.

```powershell
powershell -File scripts\Restore-Taskbar.ps1                       # usa o backup mais recente
powershell -File scripts\Restore-Taskbar.ps1 -BackupPath scripts\backup\<aaaa-MM-dd_HH-mm-ss>
powershell -File scripts\Restore-Taskbar.ps1 -SemReiniciar        # não reinicia o Explorer
```

Observação: no Windows 11 o valor `TaskbarDa` (widgets) em `Advanced` é protegido. O `reg import` pode avisar "importação parcial"; o resto é importado normalmente.

## Set-NativeTaskbar.ps1

Liga/desliga o **ocultar automaticamente** da barra nativa com `SHAppBarMessage` (`ABM_SETSTATE`), sem reiniciar o Explorer. Imprime `ABM_GETSTATE` antes e depois (bit 1 = autohide, bit 2 = sempre no topo).

```powershell
powershell -File scripts\Set-NativeTaskbar.ps1 -Mode Hide
powershell -File scripts\Set-NativeTaskbar.ps1 -Mode Hide -HideWidgets -HideSearch
powershell -File scripts\Set-NativeTaskbar.ps1 -Mode Show
powershell -File scripts\Set-NativeTaskbar.ps1 -Mode Status       # só mostra o estado
```

- `Hide` roda o backup sozinho se ainda não existir nenhum e guarda em `scripts\backup\native-state.json` os valores originais de widget e busca.
- `-HideWidgets` / `-HideSearch` são opcionais; `Show` devolve esses valores ao que estava salvo.
- `Show` desliga o autohide e deixa a barra sempre visível.

## Emergência: a barra sumiu

1. Aperte **Ctrl+Shift+Esc** (Gerenciador de Tarefas).
2. **Executar nova tarefa** (menu superior).
3. Digite: `powershell -ExecutionPolicy Bypass -File "<pasta-do-repositorio>\scripts\Restore-Taskbar.ps1"` (troque `<pasta-do-repositorio>` pelo caminho onde você clonou). Não precisa de administrador: tudo é em HKCU.
4. Se só a barra estiver escondida (autohide), basta: `powershell -ExecutionPolicy Bypass -File "<pasta-do-repositorio>\scripts\Set-NativeTaskbar.ps1" -Mode Show`.
5. Se nem a área de trabalho aparecer, rode `explorer.exe` na mesma janela de Executar nova tarefa.
