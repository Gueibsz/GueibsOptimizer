# Estudo da Fase 13: ajustes inspirados em vídeos curtos

Os itens vêm de vídeos de redes sociais. Os números desses vídeos ("+5% de FPS", "1 ms", "312 FPS") são material de marketing. Aqui cada afirmação é tratada como hipótese, e o app **nunca** mostra esses números como promessa. Princípio: diagnosticar primeiro e aplicar só o que o PC precisa, sempre mostrando o que muda.

Vereditos:
- **IMPLEMENTAR:** entra como está.
- **ADAPTAR:** entra numa versão mais segura.
- **NÃO IMPLEMENTAR:** fica de fora.
- **Já existia** ou **complementado:** compara com o que o app já tinha.

Fontes consultadas em 2026-12-15. As que não foram confirmadas estão listadas no fim.

---

## 13.1 Atraso dos menus (MenuShowDelay)

- **O que faz:** é o tempo, em milissegundos, que o Windows espera antes de abrir um submenu quando o mouse para sobre o item. A documentação da Microsoft é a de `SystemParametersInfo`, em SPI_GETMENUSHOWDELAY e SPI_SETMENUSHOWDELAY [F1].
- **Chave:** `HKCU\Control Panel\Desktop\MenuShowDelay`, REG_SZ. O padrão do Windows 10 e 11 é "400". A página do SPI não diz qual é o padrão; o valor 400 vem da instalação padrão observada.
- **Efeito real:** só nos menus. **Não muda FPS nem desempenho.**
- **Riscos:** com 0, qualquer passagem do mouse abre submenus sem querer.
- **Quando vale:** o Windows lê o valor ao entrar na conta. Gravar pelo registro vale no próximo logon. Pelo SPI com SPIF_UPDATEINIFILE valeria na hora, mas aí o próprio Windows grava o registro, fora do backup do app.
- **Como reverter:** o valor anterior é guardado com o tipo.
- **Veredito: IMPLEMENTAR.** Um nível só, de 200 ms (a metade do padrão), com o aviso de logoff. Ajuste `windows.menu-show-delay`, nível Máximo (preferência), fora do Boost, 0 ponto.

## 13.2 Serviços pouco usados (Data/services-useless.json)

Fonte principal: o guia da Microsoft sobre serviços [F2]. Ele vale para o Windows Server 2016 com Experiência Desktop e **não** traz os padrões do Windows 10 e 11 cliente. Por isso o app **lê o tipo real** de cada serviço, inclusive o início atrasado, e o guarda antes de mudar. O campo "default" da lista só é usado se não houver backup.

| Serviço | Padrão observado no Windows 10/11 | O que quebra | Ganho mensurável | Decisão |
|---|---|---|---|---|
| Fax | Manual (nem sempre instalado) | Enviar e receber fax pelo PC | Não: o serviço já fica parado até ser usado | **IMPLEMENTAR**, Desativado, risco Baixo |
| RetailDemo | Manual | Modo de demonstração de loja | Não | **IMPLEMENTAR**, Desativado, risco Baixo |
| MapsBroker | Automático (atrasado) | Mapas offline [F2: "Disabling this service stops apps from accessing maps"] | Não comprovado | **Já existia**: fica em Manual no ajuste `services.safe-manual` (Fase 9.2); só foi ligado à lista |
| RemoteRegistry | Desativado em muitas instalações; o app lê o real | Administração remota do registro [F2, que diz "Do not disable" para o Server] | Não; o ganho é de segurança | **NÃO IMPLEMENTAR**: já vem Desativado no Windows 10/11, então o ajuste não mudaria nada (BUG-054) |
| DiagTrack | Automático | Envio de diagnóstico | Não comprovado | **Já existia**: ligado ao `privacy.telemetry-services` |
| SysMain | Automático | Pré-carregamento de apps | Pequeno em SSD | **Já existia**: `extreme.sysmain-off` (nível Extremo); ligado |
| Spooler | Automático | Toda impressão, inclusive "Imprimir em PDF" [F2: "you can't print or see your printers"] | Não comprovado para jogos | **ADAPTAR**: Manual (não Desativado), risco Alto com confirmação dupla e aviso. É a única exceção à lista de serviços protegidos |
| lfsvc | Manual (por gatilho) | Localização para apps [F2] | Não | **Já existia**: `privacy.location-off`; ligado |
| SCardSvr | Manual (por gatilho) | Leitores de cartão e tokens de certificado digital (e-CPF, e-CNPJ) [F2] | Não | **IMPLEMENTAR**, Desativado, risco Médio, com aviso sobre certificado digital |
| XblAuthManager, XblGameSave, XboxGipSvc, XboxNetApiSvc | Manual | Game Pass, app Xbox, conquistas, salvamento na nuvem, configuração de controles Xbox [F2 lista os dois primeiros como "Should be disabled" só no Server] | Não: os quatro ficam parados sem jogo da Microsoft | **ADAPTAR**: um ajuste só, Desativado, risco Alto com confirmação dupla e aviso |
| WSearch | Automático (atrasado) | Busca do Windows | — | **NÃO entra** nesta lista, por regra. O nível Extremo já tinha o próprio ajuste, que não mudou |

- **Regras implementadas:**
  - Lista fechada com schema fechado: campo desconhecido recusa o arquivo.
  - Os serviços de acesso remoto e rede proibidos pelo dono do PC entram numa lista `ForbiddenServices` que nenhuma lista do app pode conter, nem com exceção.
  - Serviço inexistente aparece como "não aplicável".
  - O Desfazer devolve o Start e o DelayedAutostart exatos.
  - Botão novo **"Restaurar serviços originais"** na aba Restauração.

## 13.3 Disco em 100%: diagnóstico somente leitura

- **Medição:** contadores de desempenho por alguns segundos.
  - `\PhysicalDisk(_Total)\% Disk Time` e `% Idle Time`, além de `Avg. Disk Queue Length`.
  - Bytes de E/S por processo: `GetProcessIoCounters`, a diferença entre duas leituras.
  - Tipo do disco: `MSFT_PhysicalDisk.MediaType`, 3 = HDD e 4 = SSD.
- **Culpados reconhecidos pelo processo:**
  - SysMain: svchost do serviço SysMain.
  - Indexador: SearchIndexer.exe e SearchProtocolHost.exe.
  - Antimalware: MsMpEng.exe e MpDefenderCoreService.exe.
  - Windows Update / Otimização de Entrega: svchost com wuauserv ou DoSvc.
- **Busca "Clássico" x "Avançado":** **não há chave nem política documentada** para trocar o modo [F3]. A única política oficial é Search/AllowFindMyFiles, que desliga o recurso de vez e trava a tela. O app **só orienta** e abre `ms-settings:cortana-windowssearch`.
- **SSD x HDD:** o texto diz "SSD: o ganho costuma ser pequeno; HDD: costuma ajudar mais", conforme o tipo detectado. É texto de orientação, sem número.
- **Veredito: IMPLEMENTAR** (só leitura).

## 13.4 Modo de Jogo e gráficos do Windows

- **Modo de Jogo:** **já existia**, `gaming.game-mode`, com leitura do estado real em `HKCU\Software\Microsoft\GameBar\AutoGameModeEnabled`.
- **HAGS:** **já existia**, `gpu.hags`.
- **Otimizações para jogos em janela:** **já existia** desde a 3.1 (`gpu.windowed-games`). O valor foi conferido observando o Windows gravar `SwapEffectUpgradeEnable=1;` dentro de `DirectXUserGlobalSettings`. A Microsoft documenta o recurso, não o valor.
- **GPU por aplicativo:** **já existia**, nos perfis por jogo (Fase 7.8, `UserGpuPreferences\<exe>`).
- **Teste A/B com PresentMon:** **já existia**, "Comparar FPS antes e depois" (3.1), com FPS médio e 1% low medidos e o ruído calculado.
- **Complemento:** atalho para abrir Configurações > Sistema > Tela > Elementos gráficos (`ms-settings:display-advancedgraphics`).
- **Veredito:** já existia; complementado com o atalho.

## 13.5 App da NVIDIA e guia de configurações globais

- **G-Assist existe:** é o assistente de IA do app da NVIDIA [F4].
  - Instala-se pela aba Descobrir.
  - Liga-se pelo overlay ou com Alt+G.
  - Roda no próprio PC, depois de baixar o modelo: cerca de 7 GB, mais 3 GB para comandos de voz.
  - **A NVIDIA não publica um passo a passo oficial para desinstalar ou desligar.** Só uma análise de terceiros descreve o menu "⋮ > Uninstall". O app mostra a orientação marcada como "não oficial" e aponta para a página da NVIDIA.
- **Nomes dos processos:** não há fonte oficial. O app detecta, sem nome fixo, os processos cujo executável fica em `%ProgramFiles%\NVIDIA Corporation\NVIDIA app\`. Ele mede CPU (diferença de tempo de processador) e memória (working set privado). O uso de GPU por processo **não** é medido: não há fonte confiável sem contadores do driver, e a tela diz isso.
- **Aplicar configurações globais:** existe API oficial, a NVAPI DRS (`NvAPI_DRS_*`) [F5]. Escrever no perfil global do driver é arriscado, porque um erro afeta todos os jogos. O backup tipado também exigiria a SDK, e o NVIDIA Profile Inspector é de terceiros.
- **Veredito: ADAPTAR.** Detecção e medição só de leitura, mais o **guia em texto** baseado na ajuda oficial do Painel de Controle NVIDIA [F6]:
  - Modo de baixa latência: Off, On e Ultra. O Reflex no jogo tem prioridade [F7].
  - Modo de gerenciamento de energia.
  - Sincronização vertical.
  - Taxa de quadros máxima.
  - Filtragem de textura - Qualidade.
  - G-SYNC.
  - Substituição do DLSS por programa.

  O app não mata processos, não desinstala nada e não mexe em arquivos do driver.

## 13.6 Rede: propriedades do adaptador

- **Palavras-chave padronizadas** [F8, F9]:
  - `*LsoV2IPv4` e `*LsoV2IPv6`: 0 desliga, 1 liga (padrão 1).
  - `*EEE` (Energy-Efficient Ethernet): 0 desliga, 1 liga (padrão 1).
  - "Green Ethernet" e "Power Saving Mode" **não** são padronizados. São do fabricante (ex.: Realtek `EnableGreenEthernet`, `PowerSavingMode`), então o app só oferece o que o driver expõe.
- **Cmdlets:** `Get-NetAdapterAdvancedProperty`, `Set-NetAdapterAdvancedProperty -RegistryKeyword -RegistryValue`, `Disable-NetAdapterLso` e `Disable-NetAdapterPowerManagement`, que reiniciam o adaptador por padrão [F10].
  - "Permitir que o computador desligue este dispositivo" **não** está entre as opções do `Disable-NetAdapterPowerManagement` [F10].
  - O app lê a propriedade `AllowComputerToTurnOffDevice` do `Get-NetAdapterPowerManagement` e altera pelo `Set-NetAdapterPowerManagement`.
- **Efeito real:** **não comprovado** para latência de jogos. Desligar LSO pode **aumentar** o uso de CPU em transferências grandes. EEE e economia de energia podem causar picos quando o link "acorda". O efeito depende do driver.
- **Riscos:** trocar propriedades derruba a conexão por segundos. Em sessão remota isso corta o acesso.
- **Veredito: ADAPTAR.**
  - Só o adaptador escolhido, só as palavras-chave que existem nele, e velocidade/duplex só mostrados.
  - Valores originais guardados antes de mudar.
  - **Reversão automática em 60 s** sem confirmação.
  - Recusa em sessão remota (`GetSystemMetrics(SM_REMOTESESSION)` [F11]).
  - Confirmação dupla se for o único adaptador com rota padrão.
  - Ping, jitter e perda medidos antes e depois.
  - PowerShell só com `-EncodedCommand`.

## 13.7 Temperaturas de referência

Valores dos fabricantes, por modelo ou família. Quando não há fonte, o campo fica nulo e a tela mostra "sem referência".

| Componente | Limite do fabricante | Fonte |
|---|---|---|
| Ryzen 7000/9000 (exceto 7000 X3D) | Tjmax 95 °C | AMD, páginas do 7950X e 9950X [F12] |
| Ryzen 7000 X3D | Tjmax 89 °C | AMD, página do 7800X3D [F12] |
| Intel Core 13ª/14ª geração | 100 °C (TJunction) | Intel ARK, 14900K e 13600K [F13] |
| GeForce RTX 40 | 90 °C (temperatura máxima da GPU) | NVIDIA, especificações [F14] |
| Radeon RX 7000 (junção) | 110 °C só em cópias da imprensa | **Não confirmado** numa página viva da AMD: fica nulo |
| SSD NVMe (Samsung 990 PRO) | Operação 0 a 70 °C | Folha de dados Samsung [F15] |
| HDD (WD Blue, Seagate BarraCuda) | Operação 0 a 60 °C | Folhas de dados WD e Seagate [F16] |
| DDR4/DDR5 | Faixa normal até 85 °C; comercial até 95 °C, com refresh dobrado acima de 85 °C | Folhas de dados Micron, que citam o JEDEC [F17] |
| VRM (estágio de potência Infineon TDA21490) | Junção em operação até 125 °C | Folha de dados Infineon [F18]. É a junção do componente; o sensor da placa-mãe mede outra coisa, então o app **não** usa esse número para o sensor "VRM" e fica "sem referência" |

- **Faixas:**
  - Ideal: até o limite menos 15 °C.
  - Atenção: até o limite menos 5 °C.
  - Perigo: acima disso.
  - Para SSD, HDD e RAM, o limite é o teto de operação. A margem é uma escolha do app, documentada, e não do fabricante.
- **Os números dos vídeos** (CPU 75/95, GPU 75/85, RAM 55/75, SSD 55/70, HDD 40/50) **não** foram usados.
- **Alertas:** só sob carga (CPU acima de 50% por 10 s, ou GPU acima de 50%), nunca em repouso, e sempre mostrando qual sensor foi usado.
- **Veredito: IMPLEMENTAR.**

## 13.8 Kit de reparo

- **Já existiam:**
  - SFC, DISM /RestoreHealth e CHKDSK /scan com reparo agendado na próxima inicialização (Manutenção 8.5).
  - Limpar o cache de DNS e renovar o IP (Correções 9.6). O IP foi complementado com a recusa em sessão remota.
  - Limpeza de Disco (cleanmgr).
  - Todos mostram o comando antes de rodar.
- **Faltava:** a Ferramenta de Remoção de Software Mal-Intencionado (`%windir%\System32\MRT.exe`), uma ferramenta oficial que já vem no Windows. O app só a abre e mostra o comando. Se o arquivo não existir, avisa.
- **Veredito:** complementado.

## 13.9 Limpeza do repositório de componentes (WinSxS)

- **Comandos** [F19]:
  - `Dism.exe /Online /Cleanup-Image /AnalyzeComponentStore` mostra os campos "Windows Explorer Reported Size of Component Store", "Actual Size of Component Store", "Shared with Windows", "Backups and Disabled Features", "Cache and Temporary Data", "Date of Last Cleanup", "Number of Reclaimable Packages" e "Component Store Cleanup Recommended". A tela do app mostra os nomes em português.
  - `/StartComponentCleanup` apaga na hora as versões antigas substituídas [F20].
  - `/ResetBase` impede desinstalar as atualizações atuais [F20]. **O app nunca usa.**
- **O que a Microsoft avisa:** apagar arquivos do WinSxS à mão pode impedir o Windows de iniciar [F20].
- **Veredito: IMPLEMENTAR.**
  - Parser tolerante a pt-BR e en-US, com fixtures.
  - Ponto de restauração antes.
  - stdin fechado, nunca responde a pedido de reinício e timeout de 30 min.
  - Espaço livre medido antes e depois.
  - A limpeza de `SoftwareDistribution\Download` da Fase 9.6 é reaproveitada.

## 13.10 Temporários

- **Já existia:**
  - %TEMP% e C:\Windows\Temp, ignorando arquivos em uso sem travar.
  - Sem seguir junções.
  - Nunca apaga temporário com menos de 24 h (BUG-039).
  - Pede confirmação com a estimativa de tamanho.
- **Veredito:** já existia.

## 13.11 BIOS: Check-up e guia

- **XMP/EXPO:** **já existia** (`CheckupRules.Xmp`). Compara a velocidade nominal com a configurada e é rotulado como estimativa.
- **Resizable BAR:** não há forma documentada pelo Windows para apps lerem o tamanho do BAR [F21].
  - A NVIDIA manda conferir no Painel de Controle > Informações do Sistema [F22].
  - O `nvidia-smi` mostra "BAR1 Memory Usage Total". "BAR1 maior que 256 MiB" é um critério usado pela imprensa, não pela NVIDIA, e o BAR1 nem sempre é igual à VRAM.
  - O app usa o nvidia-smi quando existe, rotulado "estimativa (nvidia-smi BAR1)". Sem ele, mostra "não foi possível determinar".
- **Above 4G Decoding:** não é detectável pelo Windows. Fica só no guia. A ordem (CSM desligado, Above 4G ligado, depois Re-Size BAR) segue a Intel [F23].
- **Turbo Boost / Precision Boost:** o app não lê a BIOS. Detecta o que é detectável: se o plano de energia ativo desliga o "Modo de aumento de desempenho do processador" (powercfg, `PERFBOOSTMODE` = 0), mostra Atenção.
- **Guia genérico para entrar na BIOS:**
  - Configurações > Recuperação > Inicialização avançada > Configurações de firmware UEFI.
  - Ou a tecla Del/F2 na inicialização.
  - Avisa que os nomes variam por fabricante.
- O app **nunca** altera a BIOS. O ganho do ReBAR varia por jogo.
- **Veredito: ADAPTAR.**

## 13.12 Interface e privacidade

- **(a) Transparência:**
  - `HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize\EnableTransparency` não está na documentação. A Microsoft documenta só a leitura (`UISettings.AdvancedEffectsEnabled`).
  - **ADAPTAR:** o ajuste é oferecido com a observação de que o valor não é documentado, como nos jogos em janela.
  - **Efeitos de animação:** o `windows.visual-effects-performance` **já existia** e cobre as animações das janelas e da barra de tarefas. O SPI_SETCLIENTAREAANIMATION é documentado, mas não foi confirmado que ele é a opção "Efeitos de animação". **NÃO IMPLEMENTAR** separado.
- **(b) Programas de inicialização:** a tela **já existia** (e ganhou serviços na 3.1). O "impacto de inicialização" do Gerenciador de Tarefas não tem API documentada. **NÃO IMPLEMENTAR**; o app não inventa o número.
- **(c) Recomendações e ofertas:**
  - ID de publicidade: **já existia** (`privacy.ads-suggestions-off`).
  - Lista de idiomas para sites: documentada, `HKCU\Control Panel\International\User Profile\HttpAcceptLanguageOptOut = 1` [F24]. **IMPLEMENTAR.**
  - Recomendações do Iniciar: `Start_IrisRecommendations` não é documentado. As políticas documentadas (`HideRecommendedSection`) escondem a seção inteira e têm restrições de edição. **NÃO IMPLEMENTAR** além do que já existia.

## 13.13 Prioridade multimídia (MMCSS)

- **O que a Microsoft documenta** [F25]:
  - SystemResponsiveness é a porcentagem de CPU garantida para tarefas de baixa prioridade.
  - Valores que não são múltiplos de 10 são arredondados para baixo.
  - **Valores abaixo de 10 ou acima de 100 viram 20**. Os guias que mandam usar 0, na prática, ficam com o padrão.
- **NetworkThrottlingIndex:** **não aparece** na página da Microsoft. Efeito não comprovado.
- **Já existia:** `extreme.mmcss-games` usa SystemResponsiveness = 10 (o menor valor que vale) e NetworkThrottlingIndex = FFFFFFFF, no nível Extremo, com risco Alto e fora do Boost.
- **Complemento:** o texto passa a citar o "abaixo de 10 vira 20" e a dizer que o NetworkThrottlingIndex não é documentado.
- **Veredito:** já existia (ADAPTAR); complementado no texto.

## 13.14 Lista de memória em espera

- **O que é:** a lista de espera é o cache de arquivos. Esvaziar libera memória "disponível", mas os arquivos voltam a ser lidos do disco, mais devagar.
- **Como o app limpa:** a API usada pelo RAMMap (`NtSetSystemInformation`, classe 80, comando 4, com o privilégio SeProfileSingleProcessPrivilege) **não é documentada** pela Microsoft.
- **Já existia (3.1):** limpeza automática só no Modo Jogo, quando falta memória livre, no máximo uma vez por minuto.
- **Complemento:** botão manual "Limpar lista de espera", nunca em loop, com a memória disponível medida antes e depois e o custo explicado.
- **Veredito: ADAPTAR.**

## 13.15 Diagnóstico rápido

- **CPU:** carga e temperatura (sensores já existentes). O throttling vem do contador `\Processor Information(_Total)\% Performance Limit`, quando existe.
- **Memória:**
  - Uso.
  - Erros de hardware registrados (Log do sistema, provedor `Microsoft-Windows-WHEA-Logger`).
  - O Diagnóstico de Memória do Windows exige reiniciar, então o app só orienta.
- **Armazenamento:**
  - `MSFT_PhysicalDisk.HealthStatus` (0 saudável, 1 aviso, 2 não saudável).
  - `MSFT_StorageReliabilityCounter` quando disponível (temperatura, desgaste).
  - Espaço livre.
- **Resultado:** OK, Atenção ou Erro. O Painel mostra **"O que seu PC precisa"** com base nessas medições, sem aplicar nada.
- **Veredito: IMPLEMENTAR** (só leitura).

## 13.16 Mouse: ferramentas oficiais e OpenMouse

- **Detecção:** VID/PID pelo `PNPDeviceID` dos dispositivos HID de mouse (`Win32_PointingDevice`). O fabricante vem de uma lista fechada, `Data/peripheral-sources.json`, com o link **oficial** do software.
- **OpenMouse:** **existe** [F26].
  - Repositório OpenMouse-Project/openmouse.
  - Licença AGPL-3.0.
  - Funciona no navegador por WebHID (Chrome e Edge).
  - Ativo em 2026, com cerca de 3,6 mil estrelas.
  - Ainda em fase inicial: DPI e polling rate confirmados; RGB confirmado só para teclados.
- **Veredito: IMPLEMENTAR** o botão, com aviso antes de abrir:
  - É uma ferramenta de terceiros.
  - Roda no navegador.
  - Grava no mouse.
  - Exige Chrome ou Edge.
  - Não tem relação com este app.

  O app não escreve no mouse e não usa WebHID. O teste de polling rate (Raw Input) **já existia** e serve para conferir depois.

---

## Fontes

- F1 SystemParametersInfoW: https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-systemparametersinfow
- F2 Serviços (Windows Server 2016): https://learn.microsoft.com/en-us/windows-server/security/windows-services/security-guidelines-for-disabling-system-services-in-windows-server
- F3 Policy CSP Search (AllowFindMyFiles): https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-search
- F4 NVIDIA G-Assist: https://www.nvidia.com/en-us/software/nvidia-app/g-assist/
- F5 NVAPI DRS: https://docs.nvidia.com/nvapi/group__drsapi.html
- F6 Ajuda do Painel NVIDIA, Manage 3D Settings: https://www.nvidia.com/content/Control-Panel-Help/vLatest/en-us/mergedProjects/nv3d/Manage_3D_Settings_(reference).htm
- F7 Guia de latência da NVIDIA: https://www.nvidia.com/en-us/geforce/guides/system-latency-optimization-guide
- F8 Palavras-chave de energia (EEE): https://learn.microsoft.com/en-us/windows-hardware/drivers/network/standardized-inf-keywords-for-power-management
- F9 Palavras-chave de offload (LSOv2): https://learn.microsoft.com/en-us/windows-hardware/drivers/network/using-registry-values-to-enable-and-disable-task-offloading
- F10 Cmdlets NetAdapter: https://learn.microsoft.com/en-us/powershell/module/netadapter/disable-netadapterlso , .../set-netadapteradvancedproperty , .../disable-netadapterpowermanagement
- F11 GetSystemMetrics (SM_REMOTESESSION): https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-getsystemmetrics
- F12 AMD: https://www.amd.com/en/products/processors/desktops/ryzen/7000-series/amd-ryzen-9-7950x.html , .../9000-series/amd-ryzen-9-9950x.html , .../7000-series/amd-ryzen-7-7800x3d.html
- F13 Intel: https://www.intel.com/content/www/us/en/products/sku/236773/intel-core-i9-processor-14900k-36m-cache-up-to-6-00-ghz/specifications.html
- F14 NVIDIA RTX 40: https://www.nvidia.com/en-us/geforce/graphics-cards/40-series/rtx-4090/
- F15 Samsung 990 PRO (folha de dados): https://download.semiconductor.samsung.com/resources/data-sheet/Samsung_NVMe_SSD_990_PRO_Datasheet_Rev.1.0_10129514072296.pdf
- F16 WD Blue: https://documents.westerndigital.com/content/dam/doc-library/en_us/assets/public/western-digital/product/internal-drives/wd-blue-hdd/product-brief-western-digital-wd-blue-pc-hdd.pdf ; Seagate BarraCuda: https://www.seagate.com/content/dam/seagate/en/content-fragments/products/datasheets/barracuda-3-5-hdd/barracuda-3-5-hdd-DS17-2-2603US-en_US.pdf
- F17 Micron DDR4 8Gb e DDR5 16Gb (folhas de dados, hospedadas em espelho e em distribuidor)
- F18 Infineon TDA21490: https://www.infineon.com/assets/row/public/documents/24/49/infineon-tda21490-datasheet-cn.pdf
- F19 Tamanho do WinSxS: https://learn.microsoft.com/en-us/windows-hardware/manufacture/desktop/determine-the-actual-size-of-the-winsxs-folder
- F20 Limpeza do WinSxS: https://learn.microsoft.com/en-us/windows-hardware/manufacture/desktop/clean-up-the-winsxs-folder
- F21 Resizable BAR (driver): https://learn.microsoft.com/en-us/windows-hardware/drivers/display/resizable-bar-support
- F22 NVIDIA ReBAR: https://www.nvidia.com/en-gb/geforce/news/geforce-rtx-30-series-resizable-bar-support
- F23 Intel ReBAR: https://www.intel.com/content/www/us/en/support/articles/000090831/graphics.html
- F24 Conexões do Windows com serviços da Microsoft: https://learn.microsoft.com/en-us/windows/privacy/manage-connections-from-windows-operating-system-components-to-microsoft-services
- F25 MMCSS: https://learn.microsoft.com/en-us/windows/win32/procthread/multimedia-class-scheduler-service
- F26 OpenMouse: https://github.com/OpenMouse-Project/openmouse

## Sem confirmação

- Os padrões dos serviços no Windows 10 e 11 cliente: a fonte da Microsoft cobre o Server 2016. O app lê o tipo real e não depende disso.
- O efeito do NetworkThrottlingIndex: não documentado.
- O modo Clássico/Avançado da busca: sem chave nem política documentada.
- O valor EnableTransparency: observado, não documentado.
- Os nomes dos processos do app da NVIDIA e o passo a passo oficial para remover o G-Assist.
- Um detector oficial de Resizable BAR para apps no Windows, e o Above 4G Decoding.
- O limite de junção de 110 °C das Radeon RX 7000 (só em cópias da imprensa).
- A faixa de 0 a 85 °C do WD SN850X (só em lojas).
- Se o SPI_SETCLIENTAREAANIMATION é a opção "Efeitos de animação" das Configurações.
- O "impacto de inicialização" do Gerenciador de Tarefas: sem API documentada.
- O ganho de desempenho de qualquer item desta fase em jogos: nenhum vídeo trouxe medição verificável. O app só mostra o que ele mesmo mede.
