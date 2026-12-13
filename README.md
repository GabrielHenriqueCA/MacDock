# MacDock

**English summary:** MacDock is a macOS-style Dock that replaces the Windows 11 taskbar. It is written in
C# (WPF, .NET 8) and uses only public Win32/DWM APIs (no service, driver or DLL injection). Download the
zip from the Releases page, extract it, and run `Install-MacDock.ps1` (no admin rights needed). Windows 11
x64 only. The exe is unsigned, so SmartScreen may warn you. MIT licensed. The rest of this README is in
Portuguese (Brazil).

## O que é

Um Dock estilo macOS para o Windows 11: ícones ampliados ao passar o mouse, Launchpad em tela cheia,
seletor de janelas com miniaturas ao vivo e vidro desfocado. Ele esconde a barra de tarefas nativa
enquanto roda e a devolve ao sair. Feito só com APIs públicas do Win32/DWM.

![MacDock](docs/img/dock.png)

<!-- Placeholder: coloque um print em docs/img/dock.png -->

## Requisitos

- Windows 11 x64
- Nenhum .NET para instalar: o pacote da Release já traz tudo (autocontido)

## Instalação

1. Baixe `MacDock-<versão>-win-x64.zip` na página de **Releases** do repositório.
2. Extraia o zip inteiro numa pasta.
3. Clique com o botão direito em `Install-MacDock.ps1` > **Executar com o PowerShell**.
   Ou, num terminal dentro da pasta extraída:
   ```powershell
   powershell -ExecutionPolicy Bypass -File Install-MacDock.ps1
   ```

Não precisa de administrador. O script copia o `MacDock.exe` para `%LOCALAPPDATA%\Programs\MacDock`,
cria um atalho no Menu Iniciar e abre o app. Na primeira abertura o MacDock se registra para iniciar com o
Windows (dá para desligar no ícone da bandeja, em **Iniciar com o Windows**).

### Aviso do SmartScreen

O `MacDock.exe` **não é assinado digitalmente**, então o Windows pode mostrar "O Windows protegeu o seu
PC". Para continuar: clique em **Mais informações** > **Executar assim mesmo**. Se o PowerShell reclamar
de bloqueio do arquivo, clique com o botão direito no zip > **Propriedades** > marque **Desbloquear**
antes de extrair. O código é aberto: você pode compilar o seu próprio exe (veja abaixo).

## Desinstalar

Na pasta extraída (ou em `%LOCALAPPDATA%\Programs\MacDock`):

```powershell
powershell -ExecutionPolicy Bypass -File Uninstall-MacDock.ps1
```

Ele fecha o MacDock, devolve a barra do Windows, remove o início automático, o atalho e a pasta do
programa. Com `-RemoverDados` também apaga `%APPDATA%\MacDock` (configurações) e
`%LOCALAPPDATA%\MacDock` (cache de ícones e log); sem o parâmetro, ele pergunta.

## Se a barra do Windows não voltar

Pressione **Ctrl+Shift+Esc** > **Executar nova tarefa** > digite `explorer.exe` > Enter. Se ela continuar
oculta, rode o `Uninstall-MacDock.ps1` (ele desliga o ocultar automático e mostra a barra) ou, com o
MacDock aberto, desligue **Esconder a barra do Windows** na bandeja.

## Compilar do código

Precisa do .NET 8 SDK.

```powershell
dotnet build MacDock.sln -c Release
dotnet test MacDock.sln -c Release
dotnet run --project src/MacDock.App -c Release
```

Gerar o pacote de distribuição (exe único autocontido + instaladores + LEIAME) em
`dist/MacDock-<versão>-win-x64.zip`:

```powershell
powershell -ExecutionPolicy Bypass -File build/Package.ps1
```

Para lançar uma versão no GitHub, ajuste `Version` em `src/MacDock.App/MacDock.App.csproj`, crie e envie
a tag `v<versão>`: o workflow `release.yml` roda os testes e anexa o zip à Release. O App usa o TFM
`net8.0-windows10.0.22621.0` para ter acesso à Windows.UI.Composition. O único pacote NuGet é o xUnit.

Para sair do app: ícone na bandeja > **Sair do MacDock** (a barra do Windows volta). Ao desligar ou
reiniciar o PC, a barra continua oculta para o próximo login já abrir só com o Dock.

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
installer/                 Install-MacDock.ps1 e Uninstall-MacDock.ps1
build/Package.ps1          gera dist/MacDock-<versao>-win-x64.zip
docs/ai/STATE.md           estado atual e pendências
```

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

## Licença

MIT, veja [LICENSE](LICENSE).
