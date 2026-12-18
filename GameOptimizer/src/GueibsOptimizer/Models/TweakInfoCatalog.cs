namespace GueibsOptimizer.Models;

/// <summary>
/// Textos detalhados de cada ajuste. Honestos: quando o ganho é pequeno ou discutível, isso é dito.
/// Para ajustes de registro, a lista exata de valores é gerada a partir do próprio ajuste e somada a
/// <see cref="TweakInfo.WhatItChanges"/> (ver <c>RegistrySettingsTweak.Info</c>).
/// </summary>
public static class TweakInfoCatalog
{
    private static readonly Dictionary<string, TweakInfo> Infos = new(StringComparer.OrdinalIgnoreCase)
    {
        ["power.plan"] = new(
            "Duplica o plano \"Desempenho Máximo\" do Windows (ou \"Alto Desempenho\", se o primeiro não existir), dá a ele o nome \"Gueibs Optimizer Performance\" e o ativa. Nesse plano a CPU não reduz a frequência nem estaciona núcleos, e PCIe/USB não entram em economia de energia.",
            "Comandos powercfg: -duplicatescheme e9a42b02-d5df-448d-aa00-03f14749eb61 (ou 8c5e7fda-…), -changename e -setactive. O GUID do plano que estava ativo é guardado para o desfazer.",
            "Menos variação de clock e menos travadinhas em CPUs que demoram a subir a frequência. Em desktops modernos o ganho médio de FPS costuma ser pequeno (0 a 3%); o benefício maior é a estabilidade.",
            "Mais consumo de energia e calor. Em notebooks a bateria dura bem menos. Não danifica o hardware.",
            "Botão Desfazer: reativa o plano anterior e apaga o plano criado. Também dá para trocar de plano em Painel de Controle > Opções de Energia.",
            "Se o PC já usa Alto Desempenho ou Desempenho Máximo, o ajuste já conta como aplicado e nada é criado."),

        ["gaming.game-mode"] = new(
            "Garante que o Modo de Jogo do Windows esteja ligado e aumenta a prioridade da tarefa \"Games\" do agendador multimídia (MMCSS), usada por jogos e programas que se registram nela.",
            "Valores de registro listados abaixo (GameBar e Multimedia\\SystemProfile\\Tasks\\Games).",
            "O Modo de Jogo evita instalações de drivers e avisos de reinício durante o jogo e prioriza o processo em primeiro plano. O efeito do MMCSS existe só nos jogos que usam a tarefa \"Games\"; em muitos títulos a diferença é pequena.",
            "Baixo. Em casos raros, com software de captura antigo, o Modo de Jogo já foi associado a travadas; se notar algo, desfaça.",
            "Botão Desfazer (volta os valores originais) ou Configurações > Jogos > Modo de Jogo.",
            "O Modo de Jogo já vem ligado por padrão no Windows 10 e 11; aqui ele só é confirmado."),

        ["gpu.hags"] = new(
            "Liga o Agendamento de GPU Acelerado por Hardware: a própria placa de vídeo passa a organizar a fila de trabalho, em vez do Windows.",
            "Valor de registro listado abaixo (GraphicsDrivers\\HwSchMode = 2).",
            "Pode reduzir um pouco a latência e o uso de CPU. É exigido pelo Frame Generation da NVIDIA (DLSS 3). Em muitos sistemas a diferença de FPS é nula.",
            "Médio: com alguns drivers e jogos causa travadas, tela preta momentânea ou problemas em captura e VR. Precisa reiniciar o PC.",
            "Botão Desfazer e reiniciar, ou Configurações > Sistema > Tela > Elementos gráficos > Alterar configurações padrão de elementos gráficos.",
            "Só funciona com GPU e driver compatíveis (WDDM 2.7+: NVIDIA GTX 1000+, AMD RX 5000+, Intel Arc/Xe). Se não houver suporte, o Windows ignora a chave."),

        ["gpu.game-dvr-off"] = new(
            "Desliga a gravação contínua em segundo plano da Xbox Game Bar (\"Gravar o que aconteceu\"), que fica gravando os últimos minutos de jogo.",
            "Valores de registro listados abaixo, incluindo a política AllowGameDVR = 0 para todos os usuários.",
            "Libera um pouco de GPU, codificador de vídeo e disco em segundo plano. A diferença é mais perceptível em PCs fracos.",
            "Baixo. Você perde a gravação retroativa da Game Bar. Gravar com OBS, ShadowPlay ou Radeon ReLive continua funcionando.",
            "Botão Desfazer ou Configurações > Jogos > Capturas.",
            ""),

        ["gpu.windowed-games"] = new(
            "Liga \"Otimizações para jogos em janela\" (Configurações > Sistema > Tela > Elementos gráficos). Jogos DirectX 10 e 11 em janela ou tela cheia sem bordas passam a mostrar os quadros pelo mesmo caminho moderno dos jogos DirectX 12, o que diminui o atraso entre o jogo desenhar o quadro e ele aparecer na tela, e permite Auto HDR e taxa de atualização variável nesses jogos.",
            "Só a parte SwapEffectUpgradeEnable do valor DirectXUserGlobalSettings (texto). O mesmo valor guarda outras opções de elementos gráficos (Auto HDR, taxa de atualização variável), que ficam como estão.",
            "Menos atraso de imagem em jogos DirectX 10 e 11 em janela ou sem bordas. Jogos DirectX 12, Vulkan e em tela cheia exclusiva não mudam.",
            "Baixo. Algumas pessoas relatam engasgo ao arrastar janelas ou queda de FPS em jogos específicos; se acontecer, desfaça. Por isso fica fora do Boost e da pontuação.",
            "Botão Desfazer (volta o texto exato de antes) ou a mesma opção em Configurações. Com o Auto HDR ligado, o Windows mantém esta opção ligada.",
            "A Microsoft documenta o recurso, mas não o valor de registro. O formato foi conferido vendo o próprio Windows gravar ao trocar a opção em Configurações: \"SwapEffectUpgradeEnable=1;\" ligado e \"SwapEffectUpgradeEnable=0;\" desligado. Exige Windows 11 22H2 ou mais novo."),

        ["input.mouse-accel-off"] = new(
            "Desliga \"Aumentar precisão do ponteiro\", a aceleração do mouse do Windows. Com ela desligada, o mesmo movimento físico sempre move o cursor a mesma distância.",
            "Valores de registro listados abaixo (HKCU\\Control Panel\\Mouse).",
            "Movimento previsível, que ajuda a memória muscular. Muitos jogos já usam entrada bruta (raw input) e ignoram essa opção, então o efeito é maior no Windows e em jogos sem raw input.",
            "Baixo. O cursor pode parecer lento no desktop se você estava acostumado com a aceleração; ajuste o DPI ou a velocidade do ponteiro.",
            "Botão Desfazer ou Painel de Controle > Mouse > Opções do ponteiro > Aumentar precisão do ponteiro.",
            "Tem efeito completo depois de sair e entrar de novo na conta (logoff)."),

        ["input.keyboard-repeat"] = new(
            "Deixa o menor atraso antes de uma tecla segurada começar a repetir e a maior velocidade de repetição.",
            "Valores de registro listados abaixo (HKCU\\Control Panel\\Keyboard).",
            "Teclas seguradas repetem mais rápido no Windows, em editores e em chats. Para o tempo de resposta dentro dos jogos o ganho é praticamente nulo: os jogos leem a tecla pressionada, não a repetição.",
            "Baixo. Ao digitar, um caractere pode repetir sem querer se você segurar a tecla um pouco mais.",
            "Botão Desfazer ou Painel de Controle > Teclado.",
            "Tem efeito completo depois de logoff."),

        ["input.accessibility-shortcuts-off"] = new(
            "Desliga os ATALHOS que abrem Teclas de Aderência (Shift 5 vezes), Teclas de Filtragem (segurar Shift direito) e Teclas de Alternância (segurar Num Lock).",
            "Valores de registro listados abaixo (HKCU\\Control Panel\\Accessibility).",
            "Evita que uma janela de acessibilidade apareça no meio da partida e tire o jogo do foco.",
            "Baixo. Os recursos de acessibilidade continuam existindo; quem precisa deles pode ligá-los em Configurações > Acessibilidade > Teclado.",
            "Botão Desfazer ou Configurações > Acessibilidade > Teclado.",
            "Tem efeito completo depois de logoff."),

        ["privacy.telemetry-policy"] = new(
            "Define a política de dados de diagnóstico no nível mínimo e esconde os pedidos de feedback do Windows.",
            "Valores de registro listados abaixo (Policies\\Microsoft\\Windows\\DataCollection).",
            "Menos dados de diagnóstico enviados e nenhum pedido de avaliação. Para desempenho, a diferença é praticamente nula.",
            "Baixo. As Configurações passam a mostrar \"Algumas configurações são gerenciadas pela sua organização\". No Windows Home/Pro o mínimo real é \"Obrigatório\"; o nível \"Segurança\" (0) só vale no Enterprise/Education.",
            "Botão Desfazer (remove as políticas).",
            "O Programa Windows Insider exige dados de diagnóstico opcionais."),

        ["privacy.telemetry-services"] = new(
            "Desativa e para os serviços \"Experiências do Usuário Conectado e Telemetria\" (DiagTrack) e \"Serviço de Roteamento de Mensagens WAP\" (dmwappushservice).",
            "Valor Start = 4 (Desativado) de cada serviço, listado abaixo, e o comando \"sc stop\" para cada um.",
            "Menos atividade em segundo plano e menos envio de diagnósticos. O ganho de desempenho é pequeno.",
            "Médio: algumas ferramentas de diagnóstico e o Windows Insider deixam de funcionar. O dmwappushservice é usado no gerenciamento de dispositivos (MDM) de empresas: não use em PC corporativo.",
            "Botão Desfazer: restaura o tipo de inicialização original e inicia o DiagTrack de novo.",
            "Só serviços que existem no seu Windows são alterados."),

        ["privacy.compat-tasks"] = new(
            "Desativa, sem excluir, tarefas agendadas de telemetria e diagnóstico do Windows: Programa de Aperfeiçoamento da Experiência do Usuário, Application Experience e Diagnosis. Reduz coleta e atividade em segundo plano, mas não zera toda a comunicação com a Microsoft: Windows Update, Defender e a Store continuam funcionando e enviando dados próprios.",
            "Lista fechada em Data/telemetry-tasks.json, só nas pastas Customer Experience Improvement Program, Application Experience e Diagnosis. Só as tarefas que existem neste Windows são alteradas; as outras aparecem como não aplicáveis. O detalhe por tarefa fica na tela Defender e IA.",
            "Menos tarefas acordando em segundo plano; o Compatibility Appraiser costuma usar CPU e disco por alguns minutos. Não espere ganho de FPS: em jogos a diferença costuma ser pequena.",
            "Baixo. Desativar o Application Experience pode atrasar avisos de compatibilidade de programas antigos. Tarefas protegidas pelo Windows ficam como estão: o app não tenta contornar a proteção.",
            "Botão Desfazer: cada tarefa volta ao estado guardado antes (a que já estava desabilitada continua desabilitada). Também dá para reativar uma tarefa por vez.",
            "Atualizações grandes do Windows podem reativar tarefas; nesse caso o cartão mostra \"Desviado\" e o botão Reaplicar. Não exige reiniciar."),

        ["privacy.copilot-off"] = new(
            "Aplica a política que desliga o Copilot integrado ao Windows e esconde o botão dele na barra de tarefas.",
            "Valores de registro listados abaixo (políticas WindowsCopilot e ShowCopilotButton).",
            "Menos integração de IA e um botão a menos na barra. Não muda o desempenho em jogos.",
            "Baixo. Nas versões mais novas o Copilot virou um aplicativo comum e a política pode não ter efeito total; nesse caso, remova o app em Debloat.",
            "Botão Desfazer (remove as políticas).",
            "Só aparece como aplicável no Windows 11 22H2 ou mais novo."),

        ["privacy.recall-policy"] = new(
            "Aplica a política que impede o Recall de salvar capturas periódicas da sua tela.",
            "Valores de registro listados abaixo (políticas WindowsAI\\DisableAIDataAnalysis).",
            "Privacidade, e menos uso de disco e NPU nos PCs Copilot+ que têm o Recall.",
            "Baixo.",
            "Botão Desfazer (remove as políticas).",
            "Só aparece como aplicável no Windows 11 24H2 ou mais novo; na maioria dos PCs o Recall nem existe."),

        ["privacy.recall-feature"] = new(
            "Desativa o recurso opcional \"Recall\" do Windows, quando ele está instalado (alguns PCs Copilot+).",
            "Comando: Disable-WindowsOptionalFeature -Online -FeatureName Recall -NoRestart.",
            "Remove o componente por completo, além da política.",
            "Médio: altera um recurso do sistema e precisa reiniciar para concluir.",
            "Botão Desfazer (Enable-WindowsOptionalFeature) ou Configurações > Sistema > Recursos opcionais > Mais recursos do Windows.",
            "Só aparece como aplicável quando o recurso existe no seu Windows."),

        ["privacy.ads-suggestions-off"] = new(
            "Desliga dicas e sugestões do Windows, apps promovidos no Iniciar, instalação silenciosa de apps patrocinados, anúncios no Explorador de Arquivos e a ID de publicidade.",
            "Valores de registro listados abaixo (ContentDeliveryManager, Explorer\\Advanced e AdvertisingInfo).",
            "Menos anúncios e nenhum app instalado sem você pedir. Não muda o desempenho em jogos.",
            "Baixo.",
            "Botão Desfazer (volta os valores originais).",
            "Apps que já foram instalados automaticamente continuam lá; remova-os em Debloat se quiser."),

        ["privacy.start-lockscreen-ads-off"] = new(
            "Desliga as dicas e propagandas que aparecem sobre a tela de bloqueio (Windows Spotlight) e as recomendações de apps no Menu Iniciar.",
            "Valores de registro listados abaixo (ContentDeliveryManager e Explorer\\Advanced).",
            "Menos anúncios e menos conteúdo baixado em segundo plano. Não muda o desempenho em jogos.",
            "Baixo. A imagem dinâmica do Spotlight com textos promocionais deixa de aparecer.",
            "Botão Desfazer ou Configurações > Personalização > Tela de bloqueio / Iniciar.",
            ""),

        ["windows.widgets-off"] = new(
            "Desliga o painel de Widgets do Windows 11 (notícias, clima e anúncios ao passar o mouse no canto da barra de tarefas).",
            "Valor de registro listado abaixo (política Dsh\\AllowNewsAndInterests = 0).",
            "O painel deixa de carregar notícias em segundo plano (processos Widgets.exe/WebView). Ganho pequeno de memória e rede.",
            "Baixo. O painel e o botão somem; as Configurações mostram que a opção é gerenciada pela organização.",
            "Botão Desfazer (remove a política) e reinicie o Explorador.",
            "Para remover o app de Widgets por completo, use a lista de apps acima (categoria Opcional)."),

        ["windows.bing-search-off"] = new(
            "A pesquisa do Menu Iniciar deixa de enviar o que você digita para o Bing e de mostrar resultados da web.",
            "Valores de registro listados abaixo (política DisableSearchBoxSuggestions e Search\\BingSearchEnabled).",
            "Pesquisa mais rápida e só com itens do PC; o que você digita no Iniciar não vai para a internet.",
            "Baixo. Para pesquisar na web, use o navegador.",
            "Botão Desfazer e reinicie o Explorador.",
            ""),

        ["windows.onedrive-startup-off"] = new(
            "Impede o OneDrive de abrir sozinho quando você entra no Windows, sem desinstalá-lo.",
            "Marca a entrada \"OneDrive\" como desativada em StartupApproved\\Run (o mesmo que o Gerenciador de Tarefas faz); nada é apagado.",
            "Boot um pouco mais rápido e menos uso de disco e rede em segundo plano.",
            "Baixo, mas atenção: enquanto o OneDrive estiver fechado, seus arquivos não sincronizam. Por isso não entra no Boost nem na pontuação.",
            "Botão Desfazer, ou Gerenciador de Tarefas > Aplicativos de inicialização > OneDrive > Habilitar.",
            "Só aparece quando o OneDrive está configurado para iniciar com o Windows."),

        ["risco.windows-update-off"] = new(
            "Desliga as atualizações automáticas do Windows: nada é baixado nem instalado sozinho.",
            "Grava as políticas NoAutoUpdate = 1 e AUOptions = 1 e põe os serviços wuauserv e UsoSvc como Desativados.",
            "O PC não reinicia nem instala nada sem você pedir.",
            "Alto: as correções de segurança param de chegar, e as definições do Defender podem atrasar. O WaaSMedicSvc pode religar o serviço.",
            "Botão Desfazer: volta cada valor ao que era antes, apagando o que não existia.",
            "Escolha do dono do app (página Por sua conta). Para atualizar de vez em quando, desfaça, atualize e aplique de novo."),

        ["risco.svchost-split"] = new(
            "Faz o Windows agrupar vários serviços no mesmo processo svchost, como antes do Windows 10 1703.",
            "Grava SvcHostSplitThresholdInKB com o maior valor possível; o padrão do Windows é 3670016 (3,5 GB).",
            "Menos processos no Gerenciador de Tarefas. Não há ganho de FPS medido.",
            "Alto: se um serviço travar, derruba os outros do mesmo processo.",
            "Botão Desfazer: volta ao valor anterior ou apaga o valor se ele não existia. Requer reinício.",
            "Documentado pela Microsoft (Changes to Service Host grouping in Windows 10)."),

        ["risco.teredo-off"] = new(
            "Desliga o Teredo, o túnel que leva IPv6 por dentro do IPv4 quando a rede não tem IPv6.",
            "Executa netsh interface teredo set state type=disabled.",
            "Tira um adaptador virtual e um serviço de túnel que muita gente não usa.",
            "Alto: o chat de grupo do Xbox e o NAT de alguns jogos dependem do Teredo.",
            "Botão Desfazer: volta ao tipo anterior do Teredo (lido pelo netsh antes de mudar).",
            "Não mexe no IPv6 do adaptador nem no valor DisabledComponents."),

        ["risco.ssh-server"] = new(
            "Liga o servidor OpenSSH do próprio Windows, para entrar neste PC pela rede com ssh.",
            "Instala o recurso opcional OpenSSH.Server, põe o serviço sshd como Automático e o inicia. A instalação cria a regra de firewall da porta 22.",
            "Acesso remoto por terminal sem programas de terceiros.",
            "Alto: abre uma porta para a rede. Use chave em vez de senha (PasswordAuthentication no no sshd_config).",
            "Botão Desfazer: se o recurso não estava instalado, para o serviço, remove o recurso e a regra de firewall; se estava, volta a inicialização e a situação de antes.",
            "Pede administrador e internet para baixar o recurso."),

        ["risco.edge-remove"] = new(
            "Remove o navegador Microsoft Edge com o desinstalador oficial do Edge.",
            "Grava AllowUninstall na chave EdgeUpdateDev e executa setup.exe --uninstall --system-level --force-uninstall. O WebView2 continua instalado.",
            "Tira o Edge de quem não usa o navegador.",
            "Alto: fora da Europa o Windows pode recusar. Links que exigem o Edge podem parar de abrir.",
            "Botão Desfazer: reinstala o Edge pelo winget. Favoritos e senhas só voltam se estiverem sincronizados.",
            "Escolha do dono do app (página Por sua conta)."),

        ["risco.bitlocker-off"] = new(
            "Descriptografa o disco do Windows e impede que ele seja criptografado sozinho de novo.",
            "Executa Disable-BitLocker no disco do Windows e grava PreventDeviceEncryption = 1.",
            "Remove a sobrecarga da criptografia, pequena em SSDs modernos.",
            "Alto: sem criptografia, quem tirar o disco lê todos os arquivos. A descriptografia leva horas.",
            "Botão Desfazer: volta o valor do registro e, se o disco estava criptografado, liga o BitLocker de novo com uma chave de recuperação nova.",
            "Pede administrador. O desfazer não é exato: a chave de recuperação muda."),

        ["windows.boot-menu-f8"] = new(
            "Faz o F8, apertado logo que o PC liga, abrir de novo o menu de opções avançadas de inicialização, como no Windows 7.",
            "Executa bcdedit /set {default} bootmenupolicy legacy na entrada padrão de inicialização. O estado é lido da cópia do BCD que o Windows mantém no registro.",
            "Chega ao Modo de Segurança e às ferramentas de reparo sem precisar do Windows funcionando nem de um pendrive.",
            "Médio: altera a configuração de inicialização e deixa o boot uns instantes mais lento. Fora do Boost e dos níveis.",
            "Botão Desfazer: volta ao valor anterior (standard) ou apaga o valor se ele não existia antes.",
            "Documentado pela Microsoft (BCDEdit /set, opção bootmenupolicy). Pede administrador."),

        ["windows.classic-context-menu"] = new(
            "Faz o botão direito do mouse mostrar direto o menu completo, como no Windows 10, sem a etapa \"Mostrar mais opções\".",
            "Cria a chave listada abaixo com o valor padrão vazio, que desativa o menu novo do Windows 11.",
            "Só conveniência: menos cliques. Não muda o desempenho; por isso não entra no Boost nem na pontuação.",
            "Baixo. Alguns itens novos do menu do Windows 11 (como ícones de copiar/renomear no topo) deixam de aparecer.",
            "Botão Desfazer (apaga a chave criada) e reinicie o Explorador.",
            "Só aparece no Windows 11."),
    };

    public static TweakInfo For(string id) => Infos.GetValueOrDefault(id) ?? TweakInfo.Empty;

    public static IReadOnlyCollection<string> KnownIds => Infos.Keys;
}
