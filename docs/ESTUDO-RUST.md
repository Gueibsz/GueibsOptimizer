# Estudo: migrar o Gueibs Optimizer para Rust (Fase 14)

Estudo e prova de conceito. **Nada do código C# do app mudou.** A prova de conceito está em [`rust-poc/`](../rust-poc/).
Todos os números abaixo foram medidos num PC de testes com Windows 11 23H2, salvo onde está escrito "não medido".
Medições de um único PC: servem para comparar as opções entre si, não como promessa de desempenho.

## 14.1 Ponto de partida (o app hoje)

| Item | Valor |
|---|---|
| Tecnologia | .NET 8, WPF, CommunityToolkit.Mvvm, LibreHardwareMonitorLib, System.Management |
| Código C# (sem testes) | 27.781 linhas: Services 11.053 (+ Tweaks 2.068, Games, SelfTest), ViewModels 6.065, Core 2.123, Views 1.248, Models 669 |
| XAML | 29 arquivos, 4.164 linhas |
| Testes xUnit | 132 arquivos, 14.137 linhas, 1888 testes |
| Dados | 10 catálogos JSON + 76 arquivos de tradução (en/es) |
| Chamadas diretas ao Windows (P/Invoke) | 44 declarações: user32 12, kernel32 12, advapi32 12, psapi 3, shell32 2, wintrust 1, ntdll 1, dwmapi 1 |
| WMI | 16 arquivos |
| PowerShell (-EncodedCommand) | 10 arquivos |
| Sensores (LibreHardwareMonitor + driver PawnIO) | 5 arquivos |
| Rastreamento do kernel (ETW) | DpcIsrMonitor |
| Agendador de Tarefas (COM) | TaskSchedulerCom e quem o usa |
| Processos externos | winget, PresentMon, DISM, SFC, CHKDSK, powercfg, nvidia-smi, MRT |
| Distribuição | um .exe self-contained single-file (66,4 MB na 2.7) dentro do instalador Inno Setup (61,5 MB na 2.8) |

## 14.2 Métricas e como foram medidas

Script: [`rust-poc/bench/medir.ps1`](../rust-poc/bench/medir.ps1). Para cada janela, 5 execuções seguidas:

- **Abertura:** do `Start-Process` até existir uma janela **visível** do processo com pelo menos 200×200 px.
  O `MainWindowHandle` não serve: no egui e no Slint ele aponta para uma janela auxiliar escondida do winit
  (descoberto nas primeiras capturas, que saíram com 16 px).
- **Memória:** conjunto de trabalho e bytes privados 3 s depois da janela aparecer, parada.
- **Tamanho:** o executável que a pessoa recebe.
- **Encerramento:** só o processo que o script abriu, pelo PID.

Todas as quatro janelas mostram o mesmo medidor (arco de 270°, valor de demonstração 72, botão Sair), em 420×400.

| Janela | Abertura (mediana / mínimo) | Conjunto de trabalho | Privado | Executável | Precisa de runtime |
|---|---|---|---|---|---|
| App atual completo (`--dry-run`) | 1.490 / 1.417 ms | 178,6 MB | 114,9 MB | 66,4 MB (single-file, 2.7) | não (embutido) |
| WPF mínima (mesma tecnologia do app) | 927 / 871 ms | 99,5 MB | 65,7 MB | 0,2 MB | sim: .NET Desktop 8 (159,6 MB em disco) |
| **egui** (eframe 0.38, OpenGL/glow) | 600 / 576 ms | 159,1 MB | 381,4 MB | 9,9 MB | não |
| **Slint** 1.19 (renderizador padrão) | 573 / 555 ms | 65,4 MB | 62,2 MB | 9,4 MB | não |

Compilação (release; o perfil Rust usa LTO e `codegen-units = 1`, igual nas duas interfaces):

| | Do zero | Depois de mudar só o `main.rs` |
|---|---|---|
| App C# (Release) | 28 s | não medido |
| WPF mínima | 5 s | não medido |
| egui | 348 s | 177 s |
| Slint | 392 s | 136 s |

Dependências (crates de terceiros na árvore normal, alvo Windows): núcleo 16, egui 175, Slint 242.

Leitura dos números:
- A comparação justa de interface é **WPF mínima × egui × Slint**. O app completo está na tabela só como referência:
  ele carrega 29 telas, traduções, catálogos e WMI na abertura.
- Slint e egui abriram cerca de 0,35 s antes da WPF mínima. O Slint usou a memória mais baixa; o egui, a mais alta em
  bytes privados (o driver de vídeo reserva memória para o contexto OpenGL; outro back-end do egui pode mudar isso,
  não medido).
- O ganho de tamanho real é o runtime: hoje o .exe carrega o .NET dentro (66 MB). Um .exe Rust fica perto de 10 MB.

## 14.3 Alternativas

| Opção | O que é | Medido aqui | Pontos a favor | Pontos contra |
|---|---|---|---|---|
| **C# reduzido** | Manter WPF; atacar abertura e tamanho (ReadyToRun, menos trabalho na abertura, instalador que usa o .NET Desktop já instalado) | Só o app atual | Zero reescrita; 1888 testes continuam valendo | Ganho de abertura com ReadyToRun não medido; o single-file self-contained continua grande |
| **egui** | Interface imediata, desenhada a cada quadro | Sim | Simples de escrever, licença MIT/Apache, bom para overlay | Visual e layout bem diferentes do app atual; sem tradução embutida; mais memória privada medida |
| **Slint** | Linguagem declarativa `.slint`, parecida com XAML | Sim | Melhor abertura e memória medidas; `@tr` para tradução; separação tela/lógica parecida com MVVM | Licença: GPL-3.0, Royalty-free 2.0 ou comercial (ver 14.6); 242 crates na árvore; compilação lenta |
| **Tauri** | Tela em HTML/CSS/JS no WebView2 | Não | Interface web flexível | Exige uma segunda pilha (JS/TS); WebView2 é multiprocesso; ponte IPC é superfície de ataque num app que roda como administrador |
| **iced** | Interface no estilo Elm | Não | Licença MIT, Rust puro | Menos maduro em acessibilidade e componentes; mesma reescrita total da interface |
| **Híbrido** | Interface fica em WPF; partes do núcleo em Rust (DLL com ABI C ou processo auxiliar) | Núcleo sim (14.5) | Reescreve só onde ganha algo; dá para fazer módulo a módulo | Duas linguagens, duas cadeias de build e de testes; a interop vira ponto de falha; o ganho de abertura e de tamanho não aparece, porque o .NET continua |

As duas opções de interface escolhidas para a prova de conceito foram **Slint** e **egui**: são nativas (sem navegador),
geram um único .exe sem runtime e cobrem os dois estilos possíveis (declarativo e imediato). Tauri e iced ficaram
só no papel pelos motivos da tabela.

## 14.4 Viabilidade por módulo

"unsafe" = quantas vezes o código do app precisaria de blocos `unsafe` próprios (fora das crates).

| Módulo | Hoje (C#) | Em Rust | Viabilidade | unsafe no app |
|---|---|---|---|---|
| Registro com backup/desfazer | RegistryTweak, BackupStore | `windows-registry` (Microsoft). **Feito na PoC**, com teste no registro real | Alta | Nenhum (a crate tem 41 blocos internos) |
| Parsers (powercfg, DISM, PresentMon CSV, WHEA, catálogos JSON) | Regex + System.Text.Json | `serde` com `deny_unknown_fields` (schema fechado nativo). **powercfg feito na PoC** | Alta | Nenhum |
| Processos externos e PowerShell `-EncodedCommand` | Shell + ArgumentList | `std::process::Command` (argumentos separados, sem shell) | Alta | Nenhum |
| WMI (16 arquivos) | System.Management | crate `wmi` (terceiros) ou COM pela crate `windows` | Média | Nenhum com `wmi`; vários com COM direto |
| P/Invoke (44 declarações) | DllImport | crate `windows` (Microsoft) | Média | Um por chamada: ~44 pontos, a encapsular |
| Agendador de Tarefas | COM ITaskService | crate `windows` (COM) | Média | Sim (COM) |
| Pontos de restauração | SRSetRestorePoint / WMI | crate `windows` | Média | Sim |
| Medidor DPC/ISR | ETW kernel logger | crate `windows` (StartTrace/ProcessTrace com callbacks) ou `ferrisetw` (terceiros) | Média | Sim, com callbacks; é o trecho mais delicado |
| Teste de polling do mouse | Raw Input numa janela WPF | crate `windows` + janela própria | Média | Sim |
| Overlay de FPS | Janela WPF transparente + PresentMon | janela transparente sempre no topo (egui ou Slint) + PresentMon como hoje | Média | Talvez (estilos da janela) |
| Autenticode do atualizador | wintrust | crate `windows` | Média | Sim |
| **Sensores** | LibreHardwareMonitorLib + PawnIO | **Não há equivalente em Rust.** Opções: processo auxiliar .NET só para sensores, ou reescrever leitura de MSR/SMBus/EC por fabricante | **Baixa** | Muito, e com driver de kernel |
| Interface (29 telas, 40 ViewModels, tradução Tr, temas, InfoButton) | WPF/XAML | Reescrita total em `.slint` ou egui | Baixa (custo) | Nenhum |
| Testes (1888) | xUnit + fakes | `cargo test`; os fakes viram traits (a PoC mostra o padrão) | Média (custo) | Nenhum |
| Instalador | Inno Setup | Igual (aceita qualquer .exe) | Alta | Nenhum |

## 14.5 Prova de conceito

Detalhes e como rodar: [`rust-poc/README.md`](../rust-poc/README.md).

- **Registro** (`core/src/registry.rs`): porte do RegistryTweak. Guarda tipo e bytes exatos, se o valor existia e a
  primeira chave criada; o primeiro original nunca é trocado; desfazer devolve o valor com o mesmo tipo e apaga só as
  chaves vazias criadas do zero; simulação só registra "[SIMULAÇÃO]"; backup em JSON com schema fechado.
  Testes: 5 em memória e 2 no registro real, numa subchave de teste em HKCU apagada no fim (conferido que não sobrou).
- **powercfg** (`core/src/powercfg.rs`): porte do `ParseQuery` e do `ParseList`, sem regex, independente de idioma.
  4 testes com fixtures en-US e pt-BR **montadas** (o `powercfg` não pôde rodar na ferramenta deste estudo; dito no LEIAME das fixtures).
- **Janelas** com o medidor em egui e Slint, e a mesma janela em WPF para comparar. Medidas na tabela do 14.2.
- `cargo test -p gueibs_core`: 11 testes passando. Nenhum `unsafe` no código da PoC.

O que a PoC mostrou além dos números:
- O backup do registro ficou mais simples que em C#: tipo + bytes crus devolvem até tipos raros sem conversão.
- O schema fechado (BUG-038) é uma linha (`#[serde(deny_unknown_fields)]`).
- A crate `windows-registry` só oferece apagar chave de forma recursiva; a PoC confere que a chave está vazia antes.
  Num porte real isso pediria a função não recursiva pela crate `windows` (com `unsafe`).
- O Slint ignorou `preferred-width` na primeira versão (a janela abriu estreita); precisou de `min-width`.
- O teste no registro real falhou uma vez por corrida entre testes paralelos (BUG-056): a limpeza de um apagava a
  chave-mãe de forma recursiva. Em Rust os testes rodam em paralelo por padrão, como no xUnit entre classes; cada
  teste agora tem a sua chave. Depois da correção, 8 rodadas seguidas sem falha.

## 14.6 Custo e risco

**Custo (pelo tamanho, não por estimativa de horas):**
- Reescrita de ~46 mil linhas: 27,8 mil de C#, 4,2 mil de XAML e 14,1 mil de testes. Nada da interface é reaproveitado.
- As 76 traduções em JSON passam para o formato do Slint (gettext) ou para um sistema próprio no egui.
- Sensores exigem um processo auxiliar .NET (e aí o runtime continua sendo distribuído) ou uma reimplementação de alto risco.

**Riscos:**
- **Regressão nas regras de segurança.** Cada ajuste tem backup, desfazer exato, simulação e testes de contrato. Reescrever
  tudo reabre os 55 bugs já corrigidos (BUG-001 a BUG-055) até que cada teste de regressão seja portado.
- **`unsafe`.** P/Invoke, COM, ETW e Raw Input viram blocos `unsafe` no próprio app. Em C# esse risco já existe nas 44
  declarações, mas o runtime protege mais (GC, exceções em vez de comportamento indefinido).
- **Licença do Slint.** O app é MIT. O Slint vem como GPL-3.0, Royalty-free 2.0 ou comercial. A Royalty-free permite
  apps de desktop, mas exige atribuição: mostrar o widget `AboutSlint` numa tela "Sobre" acessível pelo menu principal
  (ou na tela de abertura) **e** o selo "Made with Slint" na página pública de download. O app continuaria MIT, mas
  distribuído com um componente de outra licença.
- **Cadeia de dependências.** 175 a 242 crates de terceiros só na interface, contra 3 pacotes NuGet hoje. Cada
  atualização precisa de revisão (cargo-audit/cargo-deny), num app que roda como administrador.
- **Compilação.** 2 a 6,5 minutos por build release da interface, contra 28 s do app inteiro hoje.
- **Acessibilidade.** WPF tem UI Automation completo; egui e Slint usam AccessKit, mais novo (não medido aqui).

## 14.7 Decisão

Pesos: segurança das regras do app 3, custo 3, ganho para quem usa 2, manutenção 2. Nota de 1 (pior) a 5 (melhor).

| Opção | Segurança (×3) | Custo (×3) | Ganho medido (×2) | Manutenção (×2) | Total |
|---|---|---|---|---|---|
| **C# atual, reduzido** | 5 | 5 | 2 | 4 | **42** |
| Híbrido (núcleo Rust, WPF fica) | 4 | 3 | 1 | 2 | 27 |
| Rust + Slint | 2 | 1 | 4 | 3 | 23 |
| Rust + egui | 2 | 1 | 3 | 3 | 21 |
| Tauri | 2 | 1 | não medido | 2 | não pontuado |
| iced | 2 | 1 | não medido | 2 | não pontuado |

As notas são julgamento deste estudo, baseado nas medições e nas tabelas acima, não medições.

**Recomendação: não migrar agora.** Ficar em C#/WPF e, se a abertura ou o tamanho incomodarem, medir primeiro
ReadyToRun e um instalador que use o .NET Desktop já instalado. Se um dia a migração for necessária, o caminho é
Slint, começando pelo núcleo (registro, parsers, processos), e só depois de resolver os sensores sem LibreHardwareMonitor.
