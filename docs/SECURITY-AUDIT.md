# Auditoria de segurança e privacidade do MacDock

Data: 2026-12-13. Objetivo: deixar o repositório pronto para ser público no GitHub (sem segredos, sem
dados pessoais, sem riscos óbvios para quem roda o app). Nenhum commit, push ou reescrita de histórico
foi feito nesta rodada.

## Resumo

| Área | Resultado |
|---|---|
| Segredos nos arquivos atuais | Nenhum encontrado |
| Segredos no histórico (7 commits, todos os branches) | Nenhum encontrado |
| Identidade dos commits | Todos com e-mail noreply do GitHub |
| Dados pessoais nos arquivos rastreados | Encontrados e removidos (nome do dono, vault pessoal, caminho absoluto) |
| Dados pessoais no histórico | Só o apelido do dono em textos de doc/comentário; nada sensível (detalhes abaixo) |
| `scripts/backup/` (registro, atalhos, manifest com usuário e PC) | Agora no `.gitignore`; nunca esteve no histórico |
| Código | 2 correções pequenas (estado salvo da barra, restauração de backup); demais pontos listados |

## O que foi verificado e como

Sem instalar ferramentas novas (sem gitleaks): só `git`, `grep` e o parser do PowerShell.

Nos comandos abaixo, `<nome>`, `<sobrenome>` e `<apelido>` são os do dono e `<pasta-de-perfis>` é o
caminho da pasta de perfis do Windows (com `\\` e com `/`). Ficam como marcadores para que este próprio
arquivo não case com o grep.

```bash
# Segredos no histórico inteiro (todos os branches)
git log -p --all | grep -n -E "gho_|ghp_|github_pat_|sk-|AKIA|PRIVATE KEY|BEGIN CERT"
git log -p --all | grep -n -i -E "password|senha|token|secret|apikey|api_key|connectionstring"
git log -p --all | grep -c -i -E "DESKTOP-|gmail|@hotmail|@outlook|ConnectionString|Bearer "

# Arquivos sensíveis que já tenham sido commitados alguma vez
git log --all --name-only --format= | sort -u | grep -i -E "\.(pfx|snk|pem|key|p12|env|cer)$|backup|\.reg$|\.log$"
git rev-list --all --objects | grep -i -E "\.(reg|lnk|pfx|snk|pem|log)$|backup|settings\.json"

# Identidade dos commits
git log --all --format="%an <%ae> | %cn <%ce>" | sort | uniq -c

# Dados pessoais no histórico e nos arquivos atuais
git log -p --all | grep -n -i -E "<nome>|<sobrenome>|<apelido>|gmail|<pasta-de-perfis>"
git grep -n -i -E "<nome>|<sobrenome>|<apelido>|<pasta-de-perfis>|micélio|micelio|peba"

# .gitignore
git check-ignore -v --no-index scripts/backup/<pasta>/Advanced.reg scripts/backup/native-state.json macdock.log apps.txt settings.json cert.pfx

# Build e testes
dotnet build MacDock.sln -c Release
dotnet test MacDock.sln -c Release --no-build
```

Os `.ps1` foram conferidos com `System.Management.Automation.Language.Parser.ParseFile` (0 erros) e o
filtro novo do `Restore-Taskbar.ps1` foi testado com um `.reg` falso (chave fora do escopo é recusada,
`..\..\x.reg` e `C:\x\Advanced.reg` são recusados) e com os 4 `.reg` reais do backup local, só lendo
(todos aceitos). Nenhum `reg import` nem `Stop-Process` foi executado.

Resultados:

- Padrões de token (gho_, ghp_, sk-, AKIA, PRIVATE KEY, certificado): **0 ocorrências** no histórico.
- `password/senha/token/secret`: só falsos positivos (a palavra "desenha" em comentários).
- Nenhum `.pfx`, `.snk`, `.pem`, `.env`, `.reg`, `.lnk`, `.log` ou `settings.json` jamais foi commitado.
- Os 7 commits usam `<nome do dono> <id+usuario@users.noreply.github.com>` (noreply do GitHub) como autor
  e committer. O e-mail real não aparece em nenhum arquivo nem no histórico.
- O `git grep` do critério de pronto volta vazio (este arquivo usa marcadores no lugar dos padrões);
  a única ocorrência permitida é a URL do repositório no GitHub.

## Achados

Gravidade: **Alta** (expõe dado pessoal ou permite ação fora do esperado), **Média**, **Baixa**, **Info**.

### Privacidade

| # | Gravidade | Onde | Achado | O que foi feito |
|---|---|---|---|---|
| P1 | Alta | `scripts/backup/` (não rastreado) | `.reg` com chaves HKCU do dono, cópia dos atalhos fixados e `manifest.json` com nome do usuário e do computador | Adicionado ao `.gitignore` (`scripts/backup/`). Verificado com `git check-ignore`. Nunca esteve no histórico |
| P2 | Alta | `scripts/Backup-Taskbar.ps1:84-92` | O manifest gravava `$env:USERNAME`, `$env:COMPUTERNAME` e o caminho absoluto da pasta de fixados | Removidos usuário e computador; caminho de origem gravado como `%APPDATA%\...` (só informativo) |
| P3 | Média | `docs/scripts.md:6, 29, 54-55` (não rastreado) | Caminho fixo `%USERPROFILE%\Desktop\...` escrito por extenso e nome de pasta de backup real | Trocado por `<pasta-do-repositorio>` e `<aaaa-MM-dd_HH-mm-ss>`, com nota de que os scripts usam `$PSScriptRoot` e de que `scripts\backup\` não deve ser publicado |
| P4 | Média | `docs/ai/STATE.md` (linhas 45, 75, 77, 81, 88, 94, 95) | Apelido do dono, nota do vault pessoal (Micélio) e nome de app pessoal | Generalizado ("máquina de desenvolvimento", "monitor de teste"); linha do vault removida |
| P5 | Baixa | `src/MacDock.Core/Settings/DockSettings.cs:95` | Comentário "pedido do Gabs" | Generalizado; comportamento igual |
| P6 | Baixa | `tests/MacDock.Core.Tests/Round2Tests.cs:226, 230, 298` | Dados de exemplo `%USERPROFILE%\...` com usuário `x` (genéricos, mas casam com o grep do critério) | Trocado por `C:\Perfil\AppData\...`; os testes continuam cobrindo o mesmo caso (117/117 passam) |
| P7 | Info | `src/MacDock.App/Dock/LaunchpadWindow.cs`, `src/MacDock.App/Tray/TrayIcon.cs`, `src/MacDock.Core/Icons/IconExtractor.cs` | Revisados: sem nome do dono nem caminho absoluto | Nada a fazer |
| P8 | Info | `README.md:65` | Cita "Peba" como exemplo de ícone quadrado. Não é dado sensível | Não editado (README fica com o outro agente). Sugestão: trocar por "ícone quadrado" |
| P9 | Baixa | `.gitignore` | Faltavam padrões para artefatos pessoais | Adicionados: `scripts/backup/`, `*.log`, `apps.txt`, `macdock-bench.json`, `native-taskbar.json`, `/settings.json`, `**/MacDock/settings.json`, `.peba-worktrees/`, `*.pfx`, `*.snk`, `*.pem`, `*.p12`, `*.key`, `.env*` |

### Segurança do código e dos scripts

| # | Gravidade | Onde | Achado | O que foi feito |
|---|---|---|---|---|
| S1 | Média | `scripts/Restore-Taskbar.ps1` (passo 2, atalhos fixados) | O destino da cópia vinha de `manifest.atalhosFixados.origem`. Quem editasse o manifest de um backup baixado ou compartilhado fazia o script copiar arquivos para qualquer pasta (ex.: `Startup`) | Origem e destino agora fixos: `<backup>\TaskBar` → `%APPDATA%\...\User Pinned\TaskBar`. O manifest não decide mais caminhos |
| S2 | Média | `scripts/Restore-Taskbar.ps1` (passo 1, `reg import`) | `item.arquivo` do manifest aceitava `..\` ou caminho absoluto. O filtro só recusava `[HKEY_LOCAL_MACHINE`; um `.reg` com `HKEY_CURRENT_USER\Software\Classes\...` ou `HKEY_CLASSES_ROOT` (sequestro de associação de arquivo) passava | Só aceita os 4 nomes conhecidos (sem caminho) e recusa o arquivo inteiro se **qualquer** chave estiver fora de `HKCU\...\Explorer\{Advanced,StuckRects3,Taskband}` e `HKCU\...\Search` |
| S3 | Baixa | `src/MacDock.Core/Shell/NativeTaskbar.cs:115-127` | `native-taskbar.json` (em `%APPDATA%`, editável) ia direto para `ABM_SETSTATE` com qualquer inteiro | Agora só os bits válidos (`ABS_AUTOHIDE | ABS_ALWAYSONTOP`) passam |
| S4 | Média | `src/MacDock.App/App.xaml.cs:106-110` + `NativeTaskbar` | Com "esconder barra nativa" ligado, desligar/reiniciar o Windows deixa a barra em ocultar automático de propósito (para o login abrir sem a barra). Se a pessoa **apagar** o MacDock sem sair pela bandeja, a barra fica em ocultar automático e a entrada `HKCU\...\Run\MacDock` fica apontando para um exe que não existe | **Não alterado** (comportamento pedido na rodada 2e). Recomendação para o instalador/desinstalador (outro agente): no desinstalar, ler `%APPDATA%\MacDock\native-taskbar.json`, chamar `ABM_SETSTATE` com o valor salvo, mostrar `Shell_TrayWnd` e apagar `HKCU\...\Run\MacDock`. Documentar no README o `Set-NativeTaskbar.ps1 -Mode Show` como emergência |
| S5 | Baixa | `src/MacDock.Core/Shell/StartupRegistration.cs:16-22` | `IsInstalledPath` só recusa `\bin\` e `\obj\`; se a pessoa rodar o exe de `Downloads` ou de uma pasta temporária de extração, essa pasta vai para o Run | Não alterado. Sugestão: registrar só quando o exe estiver em `InstallFolder` (`%LOCALAPPDATA%\Programs\MacDock`) |
| S6 | Info | `src/MacDock.Core/Shell/StartupRegistration.cs:24` | Comando do Run sempre entre aspas: sem o problema de caminho com espaço (unquoted path) | Nada a fazer |
| S7 | Info (aceito) | `src/MacDock.Core/Shell/ShellServices.cs:68-123` | `AppLauncher.Start` executa `LaunchPath` + `Arguments` vindos de `settings.json` com `UseShellExecute=true`; `StartShell` passa o texto como argumento do `explorer.exe`. É a função do Dock (abrir o que está fixado). O arquivo fica em `%APPDATA%` do próprio usuário: quem consegue editá-lo já roda código como esse usuário, então não há ganho de privilégio | Nada a fazer. Se um dia houver importação de configurações de terceiros (arquivo baixado), validar que `LaunchPath` é `.lnk`/`.exe` existente ou `shell:AppsFolder\...` e mostrar confirmação |
| S8 | Info | `src/MacDock.Core/Shell/ShellServices.cs:117` | `ShowInExplorer` monta `/select,"<path>"`. Caminho do Windows não pode conter `"`, então não dá para quebrar o argumento | Nada a fazer |
| S9 | Info | `src/MacDock.Core/Settings/SettingsStore.cs`, `NativeTaskbar.ReadSaved` | `System.Text.Json` com tipos fixos (`DockSettings`, `SavedState`), sem polimorfismo nem `TypeNameHandling`: não há desserialização insegura. JSON corrompido cai nos padrões. Gravação atômica (`.tmp` + `File.Move`) | Nada a fazer |
| S10 | Info | `src/MacDock.App/Dock/IconCache.cs:165-190` | Nome do PNG do cache é SHA-1 do identificador: sem injeção de caminho. A limpeza só apaga `*.png` dentro de `%LOCALAPPDATA%\MacDock\icones\launchpad` | Nada a fazer |
| S11 | Info | `src/MacDock.Core/Pinned/PinnedTaskbarReader.cs` | `.lnk` lidos com a API do shell (IShellLink/IPropertyStore), não com parser próprio; só da pasta de fixados do próprio usuário | Nada a fazer |
| S12 | Info | `src/MacDock.App/App.xaml.cs:99-104`, `NativeTaskbar.RecoverIfNeeded` | A barra volta ao sair, em exceção não tratada e na próxima abertura (se a anterior travou) | Nada a fazer |
| S13 | Baixa | `scripts/Restore-Taskbar.ps1` (passo 3) | `Stop-Process -Name explorer -Force` fecha todas as janelas do Explorador abertas | Não alterado: o script avisa, tenta relançar e confirma a barra; existe `-SemReiniciar`. Já documentado em `docs/scripts.md` |
| S14 | Info | `src/MacDock.App/Log.cs`, `App.xaml.cs:24-33` | Log (`%APPDATA%\MacDock\macdock.log`, até 1 MB) e `apps.txt` (`--listar-apps`) ficam só na máquina e podem conter nomes e caminhos de apps instalados | Nada a fazer no app; os dois nomes estão no `.gitignore` para não irem parar no repositório |

## Histórico do git

O histórico **não tem segredo nenhum** (token, chave, senha, certificado) e **nunca teve** `.reg`, `.lnk`,
backup, log ou settings de usuário.

O que aparece em commits antigos, só como texto:

- o apelido do dono em `docs/ai/STATE.md` e num comentário de `DockSettings.cs` ("máquina do Gabs",
  "pedido do Gabs");
- caminhos de exemplo dentro da pasta de perfis (`%USERPROFILE%` com usuário `x`) nos testes;
- nome e e-mail **noreply** do GitHub como autor dos commits (esperado em qualquer repositório público).

Isso não é sensível e já está corrigido nos arquivos atuais. **Recomendação: não reescrever o histórico.**
Se o dono preferir que nem o apelido apareça nos commits antigos, a alternativa mais simples é publicar
com um único commit inicial (squash) em vez de reescrever com `filter-repo`.

## Observações para quem for juntar este trabalho

- `scripts/*.ps1` e `docs/scripts.md` estavam **não rastreados** na pasta principal. As versões limpas
  e corrigidas estão neste branch (`peba/auditoria-de-seguranca-e-privaci-91eae4b9`). As cópias antigas
  na pasta principal continuam com o caminho pessoal e sem as correções S1/S2: apague-as (ou substitua
  pelas deste branch) antes do merge, senão o git recusa sobrescrever arquivos não rastreados.
- `scripts/backup/` continua na pasta principal, intocado, agora ignorado pelo git.
- Antes do push, rodar de novo:
  `git status --ignored`, `git grep -n -i -E "<nome>|<sobrenome>|<pasta-de-perfis>"` e
  `git log -p --all | grep -E "gho_|ghp_|sk-|AKIA|PRIVATE KEY"`.
