# MacDock

Dock estilo macOS que substitui a barra de tarefas do Windows 11, em C# WPF (.NET 8), só com APIs
públicas do Win32/DWM (sem serviço, driver ou injeção de DLL no Explorer). A barra de menu ainda não
foi feita (pasta `src/MacDock.App/MenuBar/` reservada).

## Requisitos

- Windows 11 (testado na build Insider 26300)
- .NET 8 SDK (para compilar) ou .NET 8 Desktop Runtime (para rodar)

Nada é instalado globalmente. O único pacote NuGet é o xUnit, no projeto de testes.
O App usa o TFM `net8.0-windows10.0.22621.0` para ter acesso à Windows.UI.Composition
(a projeção do Windows SDK vem junto com o .NET SDK).

## Compilar, testar e rodar

```powershell
dotnet build MacDock.sln -c Release
dotnet test MacDock.sln -c Release
dotnet run --project src/MacDock.App -c Release
```

## Instalar (iniciar com o Windows)

```powershell
dotnet publish src/MacDock.App -c Release -r win-x64 --self-contained false -p:PublishReadyToRun=true -o "$env:LOCALAPPDATA\Programs\MacDock"
& "$env:LOCALAPPDATA\Programs\MacDock\MacDock.exe"
```

Quando roda fora de `bin\`/`obj\`, o MacDock se registra em
`HKCU\Software\Microsoft\Windows\CurrentVersion\Run` (valor `MacDock`). Desligue pela bandeja em
**Iniciar com o Windows**. Antes de publicar de novo, feche o MacDock (arquivo em uso).

Para sair: ícone do MacDock na bandeja > **Sair do MacDock** (a barra do Windows volta).
Ao desligar ou reiniciar o PC, a barra do Windows continua oculta para o próximo login já abrir só
com o Dock.

## Estrutura

```
MacDock.sln
src/MacDock.Core/          biblioteca (net8.0-windows)
  Native/                  P/Invoke: user32, gdi32, kernel32, dwmapi, shell32, interfaces COM
  Windows/                 janelas, AUMID, grupos, eventos, ações, detecção de tela cheia
  Icons/                   extração 256 px e normalização (recorte de margem, detecção de bloco)
  Pinned/                  fixados da barra (.lnk em ...\User Pinned\TaskBar)
  Shell/                   Lixeira, abrir apps, barra nativa, AppBar, Executar ao iniciar, catálogo de apps
  Dock/                    lógica pura: curva de ampliação, layout, ordenação
  Settings/                settings.json
src/MacDock.App/           app WPF (ponto de entrada)
  Dock/                    Dock, vidro, ícones uniformes, Launchpad, seletor de janelas, menus
  Tray/                    ícone na bandeja
  MenuBar/                 reservado
tests/MacDock.Core.Tests/  xUnit da lógica pura
docs/ai/STATE.md           estado atual e pendências
```

`scripts/` é mantido por outro agente; ver `docs/scripts.md`.

## Como funciona

- **Ordem:** fixados (com o Launchpad em 2º) | separador | abertos não fixados | separador | Lixeira.
- **Ícones uniformes:** todo ícone vira um squircle do mesmo tamanho. Ícones que já são um bloco
  quadrado (ex.: Peba) são recortados no formato; os demais são desenhados sobre uma placa
  arredondada, com sombra leve.
- **Launchpad:** grade em tela cheia sobre o papel de parede desfocado, só com apps instalados
  (Store, programas e jogos; sem desinstaladores, consoles, .msc, ferramentas da pasta do Windows
  nem atalhos órfãos), recarregada a cada abertura, páginas de 7x5, busca
  digitando, roda do mouse ou setas para trocar de página, Enter abre o primeiro resultado, Esc ou
  clique no fundo fecha. Botão direito: Manter no Dock.
- **Várias janelas:** clicar num app com 2 ou mais janelas abre um seletor com miniaturas ao vivo
  (DwmRegisterThumbnail) acima do ícone; clique escolhe, Esc fecha. Com 1 janela: foca, ou minimiza
  se já estava ativa. App fechado abre (o ícone pula).
- **Menu (botão direito, visual escuro do macOS):** janelas do app (✓ na da frente), Opções ›
  (Manter no Dock, Mostrar no Explorador), Nova Janela, Mostrar Todas as Janelas, Ocultar, Encerrar.
- **Fixar pelo menu Iniciar:** o MacDock observa `User Pinned\TaskBar`; fixar na barra pelo Iniciar
  adiciona ao Dock e desafixar remove.
- **Barra do Windows desativada:** o MacDock põe a barra nativa em ocultar automaticamente e a
  esconde (SW_HIDE). O estado original fica em `%APPDATA%\MacDock\native-taskbar.json` e é
  restaurado ao sair, ao desligar a opção na bandeja ou na próxima abertura, se o app tiver caído.
- **Dock flutuante:** não há faixa reservada; janelas maximizadas ocupam a tela inteira e o Dock
  fica por cima, sempre visível. Ele só some em **tela cheia** (vídeo, F11, jogo), que se distingue
  de janela maximizada por não ter barra de título. Opcional: **Ocultar o Dock automaticamente** na
  bandeja faz ele descer quando uma janela o cobre (volta pela borda de baixo).
- **Tela cheia:** vídeo ou jogo em tela cheia no monitor principal esconde o Dock; ele volta ao sair.
- **Arrastar:** reordena os fixados; arrastar para fora do Dock remove.
- **Vidro:** Windows.UI.Composition com recorte arredondado. O blur exige **Efeitos de
  transparência** ligado; desligado, o Dock usa vidro translúcido sem blur.
- **Desempenho (medido num monitor de 360 Hz):** ocioso usa cerca de 0,5% de um núcleo e 68 MB de
  memória privada. A ampliação roda a ~183 fps sem travadas acima de 25 ms; o Launchpad troca de
  página a ~300 fps (janela opaca na GPU, papel de parede desfocado uma vez só). Ícones de apps novos são extraídos em outra thread, então abrir um app não trava o pulo.
  Ícones do Launchpad ficam em cache em `%LOCALAPPDATA%\MacDock\icones` e são carregados logo depois
  de o Dock abrir (111 ícones em ~37 ms). Ao sair da tela cheia o Dock volta na hora.
  Para gastar menos CPU durante animações, use `MaxFps` (ex.: 120).

## Configurações

`%APPDATA%\MacDock\settings.json`:

| Campo | Padrão | O que faz |
|---|---|---|
| `IconSize` | 42 | tamanho base do ícone (24 a 128) |
| `Magnification` | true | ampliação ao passar o mouse (também na bandeja) |
| `MaxScale` | 1.8 | escala máxima da ampliação (1 a 3) |
| `MaxFps` | 0 | limite de quadros das animações (0 = o máximo da tela; 30 a 1000) |
| `HideNativeTaskbar` | true | esconde a barra do Windows (também na bandeja) |
| `ReserveScreenSpace` | false | reserva a faixa do Dock (AppBar), janelas maximizadas param acima dele |
| `StartWithWindows` | true | registra no Executar ao iniciar (também na bandeja) |
| `ShowLaunchpad` | true | mostra o ícone do Launchpad |
| `SyncTaskbarPins` | true | sincroniza com os fixados pelo menu Iniciar |
| `AutoHide` | false | desce quando uma janela cobre o Dock e volta pela borda (também na bandeja) |
| `Pinned` | | lista de fixados |

Log: `%APPDATA%\MacDock\macdock.log`. Diagnóstico: `MACDOCK_DEBUG=1` (contadores e tempos),
`MACDOCK_BACKDROP=swca`, `MacDock.exe --listar-apps` (lista o catálogo no log) e
`MacDock.exe --teste-seletor` (mostra o seletor do app com mais janelas por 5 s) e
`MacDock.exe --teste-launchpad` (abre o Launchpad por 6 s), `--teste-fluidez` (Dock de teste com
cursor simulado; grava fps, travadas e CPU no log) e `--teste-fluidez-launchpad` (troca páginas e mede). `--listar-apps` grava a lista em
`%APPDATA%\MacDock\apps.txt`.

## Se a barra do Windows não voltar

Abra e feche o MacDock pela bandeja, ou desligue **Esconder a barra do Windows** na bandeja.
