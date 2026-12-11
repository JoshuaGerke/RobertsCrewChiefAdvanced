# RRCA – Rob's Race Crew Advanced

**A extensão do Crew Chief 4.0 com IA de verdade.**

[![Downloads](https://img.shields.io/github/downloads/JoshuaGerke/RobertsCrewChiefAdvanced/total?label=Downloads&color=b9ef35)](https://github.com/JoshuaGerke/RobertsCrewChiefAdvanced/releases/latest)

[English](README.md) · [Deutsch](README_DE.md) · [Español](README_ES.md) · **Português (Brasil)**

> **Novidades no Alpha 0.53 – Tempo real no rádio: sua disputa primeiro, sem gaps defasados, respostas mais rápidas.**
>
> - **Sua disputa primeiro.** Posição ganha, posição perdida e pressão por trás agora vêm logo após perigos e o aviso de última volta, na frente de tempo restante, notícias do pelotão e análises. Nas corridas de 2 a 7 de dez., esses avisos esperavam em média 5,7 s e às vezes mais de 20 s (AMS2: "Jesus Castro passou" chegou com 26 s de atraso).
> - **Defendendo sem esperar.** O aviso de que alguém está se aproximando por trás não espera mais a "tensão" baixar, porque a tensão é a própria disputa. Lado a lado, a equipe continua em silêncio. Comparações de setor e análises continuam limitadas a uma por volta, para que um duelo longo não vire falação.
> - **Chega de gaps defasados.** Um relato de gap que esperou mais de 8 s é recalculado com números atualizados antes de ser falado. Outros avisos de gap com mais de 12 s são descartados. No LMU em Paul Ricard, "1,3 segundos atrás" ainda era falado 53 s depois de ter sido medido.
> - **Frases mais rápidas.** Para mudanças de posição e pressão por trás, a geração de frase pela IA tem no máximo 1,5 s e não pensa demais. Se não der tempo, sai na hora uma frase pronta dentre várias variantes.
> - **Cache de frases maior.** Frases fixas sem números de até cerca de 110 caracteres, como avisos de limite de pista, ficam armazenadas e só consomem créditos da ElevenLabs na primeira vez. O cache comporta 6000 frases. O alerta abaixo de 10 % dos seus créditos restantes continua ativo.
> - **"Que horas são?"** A equipe agora sabe o horário do seu PC.
>
> Alterações anteriores do Alpha 0.32 ao 0.52 estão listadas em [14. Histórico de versões](#14-histórico-de-versões).
>
> **Comandos de rádio enquanto pilota.** Aperte o push-to-talk e diga:
>
> | Diga | O que acontece |
> |---|---|
> | **"Spotter off"** / **"Spotter on"** | Apenas os avisos laterais da Sara (esquerda, direita, livre). Ela sempre avisa bandeiras amarelas, acidentes, carros lentos e o safety car. |
>
> Isso passa a valer na hora e permanece até você reiniciar o RRCA, inclusive na transição do qualifying para a corrida e no modo spotter realista. Não existe mais nível de rádio: a equipe sempre fala conforme a corrida exige. Eventos chegam na hora, os carros à frente e atrás com mais frequência — ainda mais em uma disputa — e relatórios técnicos quando houver espaço.

O RRCA é uma extensão gratuita e não oficial para o [Crew Chief V4](https://gitlab.com/mr_belowski/CrewChiefV4). Ele oferece uma equipe de box com três vozes com as quais você pode conversar durante a corrida:

- **Ben** acompanha a corrida e cuida da estratégia.
- **Mik** é o seu engenheiro de corrida para o carro, pneus e combustível.
- **Sara** é a sua spotter e avisa sobre carros ao seu lado. Ela roda no seu PC e nunca depende da internet.

Você aperta um botão no volante, faz uma pergunta com suas próprias palavras e a equipe responde usando os dados ao vivo do simulador. Se o simulador não fornecer um valor, a equipe avisa em vez de inventar.

> **Versão de testes.** A equipe fala **inglês, alemão, espanhol ou português do Brasil**, você escolhe, e pode personalizar o nome de cada integrante (Ben, Mik, Sara) em **Equipe e vozes**. A janela do aplicativo está disponível nos mesmos quatro idiomas e acompanha o idioma do seu Windows. Os avisos podem sair errados, atrasados ou faltar. Apenas para simuladores de corrida.

> **Foco em simuladores.** O RRCA é mais bem ajustado para **iRacing**, **Automobilista 2**, **RaceRoom** e **Le Mans Ultimate**. Testamos cada versão em corridas reais nesses simuladores. **Assetto Corsa EVO** é compatível, mas ainda menos testado. Outros simuladores compatíveis com o Crew Chief também funcionam, porém com menos polimento até o momento.

**[Baixar a versão mais recente](https://github.com/JoshuaGerke/RobertsCrewChiefAdvanced/releases/latest)** · O download também inclui um guia ilustrado passo a passo: `GUIDE_RRCA_EN.pdf`.

O RRCA é gratuito. Se ele deixou a sua corrida melhor e puder dar uma força, você pode [nos pagar um café no Ko-fi](https://ko-fi.com/robertscrewchiefadvanced).

---

## Sumário

1. [O que você precisa](#1-o-que-você-precisa)
2. [O que são OpenRouter e ElevenLabs?](#2-o-que-são-openrouter-e-elevenlabs)
3. [Quanto custa?](#3-quanto-custa)
4. [Crie sua chave do OpenRouter](#4-crie-sua-chave-do-openrouter)
5. [Crie sua chave da ElevenLabs](#5-crie-sua-chave-da-elevenlabs)
6. [Instale o RRCA](#6-instale-o-rrca)
7. [Configure o RRCA](#7-configure-o-rrca)
8. [Seu primeiro teste](#8-seu-primeiro-teste)
9. [Problemas e respostas](#9-problemas-e-respostas)
10. [Dados e privacidade](#10-dados-e-privacidade)
11. [Atualizações, desinstalação e relato de bugs](#11-atualizações-desinstalação-e-relato-de-bugs)
12. [Detalhes técnicos](#12-detalhes-técnicos)
13. [Licença e agradecimentos](#13-licença-e-agradecimentos)
14. [Histórico de versões](#14-histórico-de-versões)

---

## 1. O que você precisa

- Um PC com Windows 64 bits (testado no Windows 11). O Windows 10 e o 11 normalmente já trazem os dois componentes da Microsoft de que o RRCA precisa: **.NET Framework 4.8** e **Microsoft Edge WebView2 Runtime**. Se faltar algum, o RRCA avisa; baixe apenas de microsoft.com.
- Um simulador de corrida compatível com o Crew Chief, por exemplo RaceRoom, Automobilista 2, Assetto Corsa Competizione, iRacing, rFactor 2 ou Le Mans Ultimate.
- Um **microfone** (o do headset serve) e um **botão livre no volante** para falar com a equipe.
- **Conexão com a internet** enquanto pilota.
- Duas contas online: **OpenRouter** e **ElevenLabs**. Ambas são explicadas abaixo, passo a passo.

Você **não** precisa de conhecimento de programação, Python, SimHub nem nada parecido.

## 2. O que são OpenRouter e ElevenLabs?

O RRCA em si é gratuito. Para entender suas perguntas e falar com vozes naturais, ele usa dois serviços online. Você cria uma conta em cada um, coloca um pequeno saldo, e o RRCA consome desse saldo. O pagamento vai para esses serviços, não para nós.

| Serviço | O que ele faz para você | Site |
|---|---|---|
| **OpenRouter** | O "cérebro". Transforma sua pergunta falada em texto e permite que Ben e Mik pensem em uma resposta adequada. O OpenRouter é um marketplace que dá acesso a vários modelos de IA com uma única conta e um único saldo. | [openrouter.ai](https://openrouter.ai) |
| **ElevenLabs** | As "vozes". Transforma as respostas da equipe em fala natural, para que Ben, Mik e Sara soem como pessoas reais. | [elevenlabs.io](https://elevenlabs.io) |

Cada serviço fornece uma **chave de API**. É uma senha longa feita de letras e números que você cola no RRCA uma única vez para autorizar o programa a usar sua conta. Trate como senha: nunca publique em fóruns nem mostre em capturas de tela.

## 3. Quanto custa?

Preços de **novembro de 2026**. Os valores mudam, então confira os sites dos provedores antes de pagar.

**OpenRouter** (pré-pago, pague pelo uso)
- Você compra crédito antecipado, por exemplo 10 dólares americanos (USD). O OpenRouter cobra uma taxa de 5,5 % (mínimo de 0,80 USD) ao recarregar no cartão.
- Por padrão, o RRCA usa um modelo rápido e barato para respostas no rádio e um modelo mais forte apenas para análises longas enquanto você está parado nos boxes. O reconhecimento de voz custa cerca de 0,0045 USD por minuto falado.
- Estimativa aproximada: **uma corrida de 30 minutos costuma custar alguns centavos, raramente mais de 0,25 USD.** Isso depende de quanto você conversa com a equipe.
- O OpenRouter pode expirar créditos não utilizados após um ano.

**ElevenLabs** (plano mensal ou pague pelo uso)
- **Free:** 0 USD, cerca de 10.000 caracteres por mês. Dá para testar, mas não para correr com frequência, e nem toda voz funciona no plano gratuito.
- **Starter:** cerca de 6 USD por mês (o primeiro mês custava 1 USD na data em que escrevemos), cerca de 75.000 caracteres por mês. **Recomendado para começar.**
- Existem planos maiores se você corre bastante.
- Uma única vez, durante a configuração, o RRCA prepara os avisos padrão da equipe e os avisos de spotter da Sara. Isso consome aproximadamente de 15.000 a 25.000 caracteres uma única vez.
- Depois disso, uma corrida típica consome cerca de 3.000 a 10.000 caracteres, dependendo de quanto você fala com a equipe e do quanto acontece na corrida.

**Dicas para manter os custos sob controle**
- Defina um **limite de gastos** em cada chave (explicado abaixo).
- Comece com uma recarga pequena (por exemplo, 10 USD no OpenRouter e o plano Starter na ElevenLabs).
- No RRCA, a opção **Máximo de chamadas de IA por sessão** (padrão 300) limita quantas vezes Ben e Mik podem consultar a IA em uma sessão.
- Ambos os sites mostram exatamente o que você consumiu. O RRCA também exibe uma estimativa de hoje e deste mês em **Equipe e vozes** → **Consumo**, e avisa quando restarem menos de 10 % dos seus caracteres da ElevenLabs.

Esses números são estimativas, não garantia. Os valores reais aparecem nas suas contas.

## 4. Crie sua chave do OpenRouter

1. Acesse [openrouter.ai](https://openrouter.ai) e clique em **Sign in** (canto superior direito). Você pode entrar com uma conta Google ou com seu e-mail.
2. Abra **Credits** ([openrouter.ai/settings/credits](https://openrouter.ai/settings/credits)) e clique em **Add Credits**. Adicione um valor pequeno, por exemplo 10 USD, no cartão.
3. Abra **Keys** ([openrouter.ai/settings/keys](https://openrouter.ai/settings/keys)) e clique em **Create Key**.
   - Name: por exemplo `RRCA`.
   - **Credit limit:** informe um valor, por exemplo `5`. A chave para de funcionar quando esse valor é atingido.
4. Clique em **Create**. A chave aparece **apenas uma vez**. Ela começa com `sk-or-`. Copie na hora (selecione e aperte Ctrl+C) e guarde em um local seguro, como um gerenciador de senhas.

## 5. Crie sua chave da ElevenLabs

1. Acesse [elevenlabs.io](https://elevenlabs.io) e clique em **Sign up**. Confirme seu e-mail.
2. Escolha um plano em **Pricing** ou nas configurações da conta. O **Starter** é a escolha segura (veja os custos acima).
3. Escolha as vozes: abra a **Voice Library** (às vezes chamada de "Voices" → "Explore"). Filtre pelo seu idioma de rádio (por exemplo **Portuguese**) e ouça algumas. Escolha três de que goste — uma para Ben, uma para Mik e uma para Sara (uma voz feminina combina com a Sara) — e clique em **Add to my voices**. Só as vozes em "My voices" aparecem depois no RRCA.
4. Crie a chave: na sua conta, abra **API Keys** (normalmente em **Developers** ou no menu do perfil) e clique em **Create API key**.
   - Name: por exemplo `RRCA`.
   - Permissões: **Text to Speech: Access** e **Voices: Read** são suficientes. Pode deixar todo o resto desmarcado.
   - Se houver opção, defina um **credit limit**.
5. Copie a chave (ela começa com `sk_`). Ela normalmente aparece **apenas uma vez**.

## 6. Instale o RRCA

1. Baixe o `RobertsCrewChiefAdvanced.zip` na [página de downloads](https://github.com/JoshuaGerke/RobertsCrewChiefAdvanced/releases/latest).
2. Clique com o botão direito no ZIP → **Extrair Tudo…** e escolha uma pasta nova, por exemplo `C:\Simracing\RRCA`. Não extraia dentro de uma pasta existente do Crew Chief.
3. Na pasta nova, dê um duplo clique em **CrewChiefV4.exe**. Se o Windows mostrar a tela azul "O Windows protegeu o computador", clique em **Mais informações** → **Executar assim mesmo**. Isso aparece porque o programa é novo e não tem assinatura digital.
4. A janela do RRCA será aberta. A janela clássica do Crew Chief fica minimizada na barra de tarefas atrás dela; ambas fazem parte do mesmo programa.

**Já usa o Crew Chief?** Sem problema. O RRCA mantém perfis e sons próprios e não altera seu Crew Chief atual. Só não execute os dois ao mesmo tempo.

## 7. Configure o RRCA

Faça tudo isso com o simulador fechado ou com o carro parado nos boxes, nunca enquanto estiver pilotando.

**a) Escolha seus idiomas.** No canto superior direito, em **Idioma da interface**, você pode alternar a janela entre English, Deutsch, Español e Português (Brasil). O idioma em que a equipe fala é configurado separadamente em **IA e rádio** → **Idioma do rádio** (Automático segue o idioma do seu Windows). Se você mudar o idioma do rádio depois, execute novamente **Preparar clipes de rádio** e **Gerar pacote de spotter da Sara** (passo c) e reinicie o RRCA.

**b) Insira suas chaves.** Vá em **Equipe e vozes** → **Serviços e chaves**.
- Cole a chave do OpenRouter no campo **OpenRouter (Ben, Mik, reconhecimento de voz)** (clique no campo, aperte Ctrl+V) e clique em **Salvar**.
- Cole a chave da ElevenLabs no campo **ElevenLabs (vozes)** e clique em **Salvar**.
- Clique em **Testar conexão**. O RRCA mostra se a conexão funcionou.

**c) Dê voz à equipe.** Ainda em **Equipe e vozes**:
1. Clique em **Carregar lista de vozes**. Suas vozes de "My voices" na ElevenLabs aparecem.
2. Escolha uma voz para Ben, Mik e Sara e ouça com **Testar**.
3. Clique em **Preparar clipes de rádio**. Isso cria os avisos padrão uma única vez e leva alguns minutos.
4. Clique em **Gerar pacote de spotter da Sara**. Aguarde terminar.
5. **Feche o RRCA completamente e abra de novo.** Os avisos da Sara só funcionam após reiniciar.

**d) Microfone e botão de falar.**
1. Em **Equipe e vozes** → **Dispositivos e push-to-talk**, escolha seu microfone.
2. Clique em **Janela do Crew Chief** para trazer a janela clássica para a frente.
3. Na janela clássica, selecione seu volante na lista de controles, escolha a ação **"KI-Team anfunken"** (o nome está em alemão: "chamar a equipe de IA") e clique em **Assign**. Depois aperte o botão do volante que deseja usar. Se a ação não aparecer, clique primeiro em **Add/Remove Actions**.
4. Volte para a janela do RRCA. Você já pode minimizar a janela clássica de novo.

**e) Seu nome.** Em **IA e rádio** → **Seu perfil de piloto**, informe seu nome e, se quiser, um nome curto para o rádio (por exemplo "Rob"). Clique em **Aplicar** lá embaixo.

**f) Seu simulador.** Na página **Cockpit**, ative **Detectar jogo automaticamente**. Assim o RRCA inicia a equipe sozinho quando o simulador estiver rodando. Como alternativa, escolha o simulador na lista e clique em **Iniciar**. Garanta que a telemetria ou memória compartilhada esteja ativada nas configurações do próprio simulador; a documentação do Crew Chief explica isso para cada simulador.

**g) Avisos do rádio.** Não há nível de quantidade de rádio para configurar; a equipe sempre fala conforme a corrida exige. Em **IA e rádio** → **Avisos programados do rádio**, você apenas liga ou desliga os tópicos. A equipe dita o ritmo: em corridas curtas de até 15 minutos cada tópico técnico aparece uma ou duas vezes, e com mais frequência em corridas longas. Os carros à frente e atrás aparecem mais vezes, o dobro em disputas próximas. Fases calmas trazem pneus, danos, clima e temperatura da pista; durante uma disputa os relatórios técnicos esperam. Eventos como danos, punições, bandeiras amarelas ou melhores voltas sempre entram na hora.

## 8. Seu primeiro teste

1. Abra o simulador e entre no carro nos boxes.
2. O RRCA deve mostrar o simulador como conectado, e a equipe cumprimenta você.
3. Segure o botão de falar, pergunte algo simples, por exemplo *"Quanto combustível eu tenho?"*, e solte o botão.
4. O Mik deve responder em alguns segundos.
5. Depois faça uma sessão curta de treino antes da sua primeira corrida.

## 9. Problemas e respostas

**A equipe não fala nada.**
Confira se o simulador aparece como conectado no RRCA, se a telemetria está ativada no simulador e se suas chaves passaram em **Testar conexão**. Veja seus saldos no OpenRouter e na ElevenLabs.

**A Sara não me avisa.**
Execute **Gerar pacote de spotter da Sara** novamente, aguarde terminar e reinicie o RRCA. Um aviso em vermelho na janela explica o que está faltando.

**A lista de vozes está vazia.**
Adicione vozes na ElevenLabs em **My voices** e clique em **Carregar lista de vozes** novamente. Confira se a chave tem a permissão **Voices: Read**.

**Minha pergunta não foi entendida.**
Segure o botão um instante antes de falar e só solte depois de terminar. Fale no idioma configurado para o rádio. Confira o microfone selecionado.

**Parou de falar de repente.**
Seu saldo ou seus caracteres mensais podem ter acabado, ou o limite de créditos da chave foi atingido. Confira os dois sites.

**Os comandos de voz clássicos em inglês do Crew Chief não funcionam.**
Esses comandos antigos usam o reconhecimento de voz do Windows. Instale o idioma inglês com reconhecimento de voz no Windows (Configurações → Hora e idioma → Idioma e região). Ben, Mik e Sara não precisam disso.

## 10. Dados e privacidade

- Quando você fala com a equipe, sua pergunta falada, os dados relevantes da corrida e, se a memória de piloto estiver ativada, as notas correspondentes são enviados ao OpenRouter e ao modelo de IA usado. O texto a ser falado é enviado para a ElevenLabs. Valem as políticas de privacidade dos provedores: [privacidade do OpenRouter](https://openrouter.ai/privacy), [termos da ElevenLabs](https://elevenlabs.io/terms-of-use-eu).
- O áudio do microfone só é gravado enquanto você segura o botão de falar. Nenhuma gravação completa fica armazenada.
- Ao iniciar, o RRCA consulta o GitHub para saber se há uma versão mais nova. Nenhum dado pessoal é enviado.
- Suas chaves ficam salvas criptografadas para o seu usuário do Windows (Windows DPAPI) e nunca vão junto no download.
- A opção **Enviar nomes dos pilotos para a IA** vem desligada para perfis novos.
- A memória de piloto guarda notas e preferências apenas no seu PC. Ela não treina nenhum modelo de IA.

## 11. Atualizações, desinstalação e relato de bugs

- **Atualização:** quando houver uma versão nova disponível, o RRCA mostra um botão **Instalar atualização** no topo. Clique e confirme: o RRCA baixa e verifica a atualização, reinicia e mantém suas chaves, perfis e memória. Como alternativa, baixe o novo ZIP e extraia sobre a pasta do RRCA com ele fechado. Se você editou suas próprias falas em `Rennfunk.*.json`, faça backup antes, pois a atualização sobrescreve esses arquivos.
- **Não** instale o instalador normal do Crew Chief nem as atualizações dele por cima da pasta do RRCA. Mantenha o Crew Chief normal, se tiver, na própria pasta dele.
- **Desinstalar:** feche o RRCA e apague a pasta do RRCA. Seus dados pessoais (veja a tabela abaixo) permanecem até você apagá-los manualmente.
- **Relatar um bug:** abra uma [issue no GitHub](https://github.com/JoshuaGerke/RobertsCrewChiefAdvanced/issues) ou escreva no [tópico do virtualracing.org](https://forum.virtualracing.org/threads/rrca-erweiterung-freier-ki-boxenfunk-fuer-crew-chief-v4.146346/). Informe a versão (`VERSION.txt` na pasta do RRCA), simulador, pista, horário e o que você ouviu. **Nunca publique suas chaves.** Por favor, não procure a equipe do Crew Chief sobre o RRCA.

## 12. Detalhes técnicos

### Onde o RRCA guarda dados

"Documentos" significa sua pasta Documentos do Windows (que pode estar redirecionada para o OneDrive). Cada pasta só é criada quando o respectivo recurso é usado.

| O quê | Onde |
|---|---|
| Perfis | `Documents\RRCA\CrewChiefV4\Profiles` |
| Configurações de controles | `…\Profiles\ControllerData` |
| Logs | `Documents\RRCA\CrewChiefV4\DebugLogs` |
| Log do rádio de IA, quando ativado | `Documents\RRCA\CrewChiefV4\AiTeam\Logs` |
| Dados de execução e sons | `%LOCALAPPDATA%\RobertsCrewChiefAdvanced` e `…\Sounds` |
| Pacote de spotter da Sara | `…\Sounds\voice\spotter_Sara` |
| Janela do RRCA (idioma, cache) | `%LOCALAPPDATA%\RCCA\WebView2` |
| Configurações .NET | `%LOCALAPPDATA%\Britton_IT_Ltd\…\user.config` |
| Chaves | `%APPDATA%\RobertsCrewChiefAdvanced\api_key.bin` e `elevenlabs_key.bin` |
| Clipes de voz preparados | `%APPDATA%\RobertsCrewChiefAdvanced\stimmen-cache` |
| Memória de piloto, quando ativada | `Documents\RRCA\Fahrergedaechtnis` |
| Gravador de diagnóstico (ligado por padrão, pode ser desligado) | `Documents\CrewChief20\RCCA-LiveDiagnostics` |
| Resumo de consumo (ElevenLabs, OpenRouter) | `Documents\CrewChief20\RCCA-LiveDiagnostics\Verbrauch\verbrauch.csv` |

O gravador de diagnóstico é limitado a 128 MB por gravação e 512 MB no total. Ele nunca guarda chaves nem gravações de microfone, mas pode conter nomes e textos do rádio, então revise antes de compartilhar.

### Suas próprias falas de rádio

As falas fixas do Ben e do Mik ficam ao lado do EXE, um arquivo por idioma de rádio: `Rennfunk.de.json`, `Rennfunk.en.json`, `Rennfunk.es.json` e `Rennfunk.pt.json`. Você pode editar grupos individuais com o RRCA fechado, com 1 a 16 variantes por grupo. Marcadores como `{position}` ou `{opponent}` precisam ser mantidos. Se um arquivo estiver inválido ou maior que 64 KB, valem as falas embutidas, e o teste de rádio em **Equipe e vozes** → **Testar rádio parado** avisa você. Uma atualização sobrescreve esses arquivos, então faça backup das suas alterações antes.

### Adicionando um novo idioma

Os idiomas são orientados por dados e não exigem editar código C# nem JavaScript:
- Registre os metadados do idioma (código, cultura, nome no prompt, códigos ElevenLabs/fala) em `CrewChiefV4/AiTeam/languages.json` e `CrewChiefV4/AiTeam/ui/i18n/languages.json`.
- Adicione um pacote de rádio `CrewChiefV4/AiTeam/Lang/<código>.json`, um pacote de interface `CrewChiefV4/AiTeam/ui/i18n/<código>.json` e um arquivo de frases fixas `CrewChiefV4/AiTeam/Rennfunk.<código>.json` (usando `en.json` como modelo de referência; chaves ausentes usam o inglês como fallback).

### Compilar por conta própria

Com o Visual Studio 2022 ou o Build Tools:

```
msbuild CrewChiefV4/CrewChiefV4.csproj -restore -p:Configuration=Release
./build/package.ps1 -OutDir dist/RRCA -PublicDistribution
```

## 13. Licença e agradecimentos

Extensão não oficial: o RRCA é construído sobre o Crew Chief V4 da Britton IT Ltd e, assim como o Crew Chief, é distribuído sob a [licença MIT](LICENSE). Muito obrigado à equipe do Crew Chief por essa base. O RRCA não é um produto da equipe do Crew Chief e não tem suporte dela. Os pacotes de som do Crew Chief têm direitos próprios e não estão incluídos. Componentes de terceiros: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md), [NOTICES_EN.md](NOTICES_EN.md).

Um projeto de Robert e Joshua Gerke.

## 14. Histórico de versões

Alterações em versões de teste anteriores, da mais recente para a mais antiga. As novidades do Alpha 0.53 estão no topo desta página.

### Alpha 0.52: Pronto para corrida no iRacing – debrief na bandeirada, avisos limpos de punição e visão de custos

- **Debrief na bandeirada, não uma volta antes.** Em Le Mans no iRacing (09/12), o Ben resumiu a corrida na sua última volta, porque o iRacing conta tarde a volta do líder na bandeirada. Agora um carro só conta como finalizado quando realmente cruza a linha, e os avisos de posição param assim que o líder recebe a bandeirada.
- **Sua volta de qualifying conta.** No Lone Qualify a volta limpa de 1:31.666 era chamada de "sem volta cronometrada". O RRCA agora lê a passagem pela linha na sua própria telemetria, o debrief cita seu tempo e, após a última volta permitida, não há "mais uma volta".
- **Velocidade máxima pelo seu velocímetro.** Avisos de velocidade máxima e debriefs usam o valor real do seu velocímetro (Suzuka ~236 km/h em vez de 270 e poucos). Nomes de pilotos com acentos são soletrados corretamente, e o dígito duplicado do iRacing ("Matos3") é removido.
- **Punições em uma frase clara.** Uma punição de slow-down vem com uma instrução curta em vez de uma frase quebrada. Nada de "punição cumprida" no treino ou quando a sessão muda.
- **Uma saudação, menos avisos de relógio.** Apenas uma saudação por sessão. O tempo restante vem no máximo a cada três minutos, em qualquer aviso em que esteja.
- **Sua pergunta vem primeiro.** Enquanto você espera uma resposta, avisos tranquilos seguram. Perguntas sobre a volta mais rápida usam a tabela de tempos ao vivo. Um aviso interrompido não é repetido depois que o mesmo membro da equipe já seguiu adiante.
- **Visão de custos.** O RRCA contabiliza caracteres e créditos da ElevenLabs e tokens e custo do OpenRouter por sessão. A página Equipe e vozes mostra hoje, este mês e os caracteres restantes do seu plano ElevenLabs até a renovação, com alerta abaixo de 10 %. Cada sessão é registrada em `Documents\CrewChief20\RCCA-LiveDiagnostics\Verbrauch\verbrauch.csv`. Avisos curtos fixos sem números ("Verde, verde, verde!", "Box, box") ficam guardados e só gastam créditos uma vez.
- **Crew Chief 4.19.6 para iRacing 2027 Season 1.** Novas pistas e o novo Lamborghini GT3, a configuração de telemetria renomeada (`irsdkLogAllCar`) e a velocidade oficial do pace car. O atualizador do Crew Chief não oferece mais substituir o RRCA.
- **Diagnóstico ligado por padrão.** O gravador local de diagnóstico inicia com o RRCA para que toda corrida tenha um balanço de rádio. Desligue no RRCA e ele permanece desligado. Relatórios de telemetria também são gravados após a corrida e dizem "desconhecido" se o iRacing não gravou os outros carros.
- **Idioma do rádio "automático" acompanha o Windows.** A equipe volta a falar o idioma do seu Windows (alemão, inglês ou espanhol).

### Alpha 0.50: Foco no iRacing – debrief real de corrida, levar o carro até o fim no limite de incidentes e relatórios de telemetria

- **Um debrief de corrida de verdade no final.** No iRacing, qualifying e corrida compartilham o mesmo ID de sessão, então após a corrida em Suzuka (06/12) a equipe repetiu três vezes o antigo debrief de qualifying. O RRCA agora detecta a chegada por conta própria e o Ben resume a corrida. O debrief de qualifying cita a posição correta mesmo quando a tabela de tempos já foi limpa.
- **Levar até o fim em vez de atacar.** A partir de 80 % do limite de incidentes, ou quando o carro à frente não pode mais ser alcançado até a bandeirada, a equipe diz para levar o carro até o fim em vez de mirar o próximo alvo. O último aviso antes da desclassificação vem primeiro, diz "desclassificado" em vez de "expulso do servidor" e não é falado duas vezes.
- **"Limitador ligado!" e "perto demais".** Se o limitador de box estiver ligado na pista, a Sara avisa na hora; se foi apenas um descuido rápido, o Mik conta depois onde aconteceu. Se você seguir a menos de cerca de 10 m em corrida e houver uma zona de frenagem à frente, a Sara pede para deixar espaço.
- **Danos com bom senso.** Um reparo obrigatório não significa mais "sem condições de corrida, box". A constatação vem uma única vez e não mais dentro do boletim do tempo, e a perda de tempo só conta voltas limpas. Sem elogio de "passou sem contato" após um toque, e um veredito por manobra.
- **Velocidade máxima por volta com o vácuo.** Após um terço e dois terços da corrida a equipe compara velocidades máximas, com seu valor em ar limpo e no vácuo. Sob pedido, compara volta a volta.
- **Relatório de telemetria após cada sessão do iRacing.** A partir do arquivo .ibt o RRCA grava um relatório em Documents\RRCA\Telemetrie-Auswertung: tempos de volta, setores, volta ideal, velocidade máxima com indicação de vácuo, incidentes com local e gap para o carro à frente, limitador na pista. O iRacing precisa estar gravando telemetria.
- **Correções menores.** Sem dicas de controle de tração para carros sem TC, sem avisos de bandeira ou box após a bandeira quadriculada, sem salto falso de temperatura na troca de sessão, veredito da largada apenas pelo resultado líquido.

### Alpha 0.49: Sem carros-fantasma na largada/chegada

- **Chega de "carro parado" na linha de chegada.** Pilotos que estão na garagem, foram rebocados ou perderam conexão não têm mais posição na pista para a equipe. Em Road America no iRacing (06/12), dois pilotos que nem largaram ficaram na linha de chegada para a equipe, e a Sara dizia "o carro parado ainda está lá" toda volta. Isso vale em todos os simuladores: vagas de garagem (RaceRoom), pit lane, box e um safety car ou pace car estacionado nunca são perigo. Incidentes reais até 200 m à frente continuam sendo avisados.
- **Posição certa no debrief de qualifying.** Se os tempos já tivessem sido limpos quando a sessão da corrida carregou, a equipe dizia "P1" mesmo você estando em oitavo. Agora cita a posição vinda do simulador, ou apenas o seu tempo.
- **Pilotos que não largaram são citados.** Se um piloto fica na garagem, o Ben diz logo após a largada quem faltou e quantos carros estão realmente na corrida.
- **Combustível em sprints sem listas de números.** Se o tanque dura mais que o dobro até a chegada, a equipe apenas diz que combustível não é problema, em vez de "dá para 78 voltas" em uma corrida de 15 minutos. Caso contrário informa a autonomia em voltas inteiras.

### Alpha 0.48: Retardatários, punições e danos avisados de forma limpa

- **Aviso antecipado antes de levar volta.** Quando um carro da sua classe que está uma volta à frente vem chegando por trás, a Sara avisa alguns segundos antes da bandeira azul, com nome e gap. Se for o líder, ela diz exatamente isso. Isso também funciona com "spotter off", e a bandeira azul logo depois não repete o aviso. Pedido do Rob após a corrida de LMU em Paul Ricard (05/12).
- **Sem falsa "última volta" em corridas por tempo.** Se o líder cruza a linha pouco antes ou depois de o cronômetro zerar, fica em aberto se ainda vem mais uma volta. A equipe então não avisa última volta. Depois que o líder recebe a bandeirada, a sua volta atual é a última. O ritmo da projeção vem de voltas limpas, não de voltas de box.
- **Sem dano que continua após o reparo.** No LMU a equipe continuava dizendo "aero muito danificada" depois do pit stop porque o jogo guarda o maior impacto da sessão. Sem amassados nem peças soltas, a carroceria agora conta como boa. O mesmo dano volta no máximo a cada 5 minutos, e relatos de rotina não acrescentam mais conselho de box.
- **Punições sem duplicatas.** Se a punição chega primeiro sem o tipo e a direção de prova informa segundos depois, a equipe só fala a que traz o tipo. "Punição ainda pendente" não sai mais logo após cumpri-la. Um drive-through não gera papo de reparo e não conta como pit stop no debrief.
- **Tom certo para ganho de posição.** Se você sobe porque o carro à frente entrou no box, o Ben não elogia uma ultrapassagem. "Recuperou a posição" só sai enquanto você ainda mantém o lugar.
- **Nomes iguais em todo lugar.** Avisos do pelotão e o debrief de fim de corrida agora limpam nomes de pilotos do mesmo jeito que o resto do rádio.

### Alpha 0.47: Silêncio na largada

- **Tudo o que importa antes da largada.** Antes da corrida o Ben faz um check-in rápido e diz o essencial: pista e distância ("corrida, 15 minutos" ou "12 voltas"), posição no grid, clima e estratégia de combustível vinda do treino e do qualifying ("Combustível do treino: dá até o fim"). Sem dados de treino ele não fala de estratégia em vez de chutar. Há apenas um aviso durante a volta de apresentação.
- **Na bandeira verde, só um aviso curto de largada.** "Verde, vai!", "Verde, verde, verde!", "Vai, vai, vai!" e mais três opções, também em alemão e espanhol. Sem nome, sem conselho. Se a saudação ainda estiver tocando, o aviso de largada a corta. Se não puder tocar em até 4 s do verde, é descartado. O Crew Chief detecta o verde; a equipe fala o aviso dela, nunca os dois juntos. Se você mantiver a própria voz do Crew Chief ligada, apenas o Crew Chief fala verde.
- **Calma após a largada.** Até o pelotão se assentar, só passam spotter, perigos à frente, bandeiras, danos e alertas importantes. Um acidente atrás de você e a projeção de combustível esperam passar a fase de largada. Em Silverstone no RaceRoom o aviso de combustível chegava 11 s após o verde, projetado a partir de poucas centenas de metros.
- **Balanço de rádio para a corrida inteira.** Se o simulador ainda informava "finalizado" da sessão anterior durante o carregamento, a 0.46 gravava o relatório logo após a largada. A chegada agora só conta depois que uma fase em bandeira verde foi percorrida.
- **Treino sem avisos falsos.** Sem debrief de treino quando você entra no carro antes de andar (o iRacing informava 0 de tempo restante). Uma parada longa nos boxes durante o treino, para reparos ou setup, não é mais anunciada como um pit stop cronometrado.

### Alpha 0.46: A Sara só olha para a frente

- **Perigos apenas até 200 m à frente, em todo simulador.** A Sara avisa rodadas, carros parados e lentos assim que entram em 200 m à sua frente. Ela não avisa mais o que acontece atrás de você, incluindo tráfego rápido vindo de trás. Decisão do Rob após as corridas de teste.
- **Carros lentos de volta, mas só os reais.** Um carro está lento se anda abaixo da metade da velocidade que o pelotão faz naquele ponto exato por 1,5 s, ou se o próprio Crew Chief o reporta como parado/enguiçado. Frear para uma curva não é perigo. Reproduzido em corridas reais: em Imola (30 nov) nenhum dos 20 falsos avisos de "carro lento" sobrou; em Buenos Aires (4 dez) os avisos de acidente chegam mais cedo do que na 0.45.
- **Pit lane e pit stops nunca são perigo.** A Sara não avisa carros em status de box nem dentro da zona dos boxes, que o RRCA aprende sozinho em cada sessão, inclusive quando você passa ao lado do pit lane.
- **Perigos vêm antes dos dados, também no qualifying.** Um carro parado à frente não é mais empurrado para trás pelo relatório do Mik ou do Ben.
- **Sem gap repetido.** Se a equipe acabou de dizer um gap, não repete por 20 s.
- **Melhores voltas agrupadas.** Uma nova volta mais rápida do mesmo rival só é avisada se for pelo menos 0,3 s mais rápida que a última informada.
- **Avisos técnicos esperam no máximo 10 s.** Pneus muito quentes, pneus sujos, pneu quadrado e motor entram após 10 s mesmo em disputa, mas nunca lado a lado e nunca em curvas ou zonas de frenagem.
- **Saída de pista também no AMS2.** Se o simulador não informa a superfície, o RRCA detecta três rodas fora da pista pela dinâmica do carro.
- **Fim de corrida e debrief.** Sem "última volta" em corridas por tempo enquanto o relógio ainda permite outra volta. Sua posição de chegada conta pela sua própria linha de chegada, e o debrief a utiliza. Se você cair três ou mais posições na largada, a equipe avisa mesmo na fase de largada.
- **Modo spotter realista nunca silencia a Sara.** Ele só muda o estilo: curtos "esquerda", "direita", "livre".
- **Monitor de curva e idade dos pneus do rival.** A equipe pode avisar uma vez quando você chega a uma curva escolhida, e sabe quantas voltas têm os pneus de um rival desde a parada dele. No AMS2 sua contagem de pit stops não volta mais para 0. Obrigado ao flaviorodrigo.
- **Relatório de rádio após cada corrida.** Com o gravador de diagnóstico ligado, 3 minutos após a chegada um relatório é salvo em `RCCA-LiveDiagnostics\Funkbilanz`: o que cada voz falou, o que cada regra segurou e quais sinais o simulador fornece, por exemplo "consumo de combustível desligado no jogo".

### Alpha 0.44: Pacotes limpos nos três idiomas

- **Suas próprias falas de rádio em cada idioma.** `Rennfunk.de.json`, `Rennfunk.en.json` e `Rennfunk.es.json` agora ficam ao lado do EXE. Até então os arquivos em inglês e espanhol faltavam no pacote, e o app apontava para o alemão. Se um arquivo estiver inválido, o teste de rádio agora sinaliza para qualquer idioma, e valem as falas embutidas.
- **Comparação de curvas com rivais.** Pergunte sobre um rival e a equipe sabe em qual curva você é mais rápido ou mais lento, com tempo de curva além da velocidade de entrada e saída. Obrigado ao flaviorodrigo.
- **Guias atualizados.** Os PDFs ilustrados em alemão, inglês e espanhol trazem a versão 0.44 e data, além de uma página nova "Novidades desde o Alpha 0.32". Até então ainda diziam Alpha 0.32.
- **Assetto Corsa EVO sem sobras.** O RRCA lê o AC EVO diretamente pela memória compartilhada. O app Python empacotado do Assetto Corsa 1 nunca era usado e foi removido. O instalador antigo de plugin também não grava mais nada na pasta do AC EVO.

### Alpha 0.43: Só o que é comprovado vai para o rádio

- **A Sara só avisa perigos confirmados.** Um carro parado ou se arrastando por vários quadros recentes, um carro que o próprio Crew Chief indica como parado/enguiçado, ou uma rodada. Estar um pouco mais lento não é mais perigo; era isso que causava os falsos avisos de "carro lento". Uma amarela só cita um piloto se ele mesmo for um perigo.
- **"Spotter off" só desliga esquerda, direita e livre.** Tráfego, perigos até 200 m, amarelas, safety car e todos os avisos de corrida continuam vindo. A confirmação da Sara agora explica isso.
- **Combustível e tempo na largada.** Antes da primeira volta da corrida, uma calculadora fixa usa o tempo do qualifying para a mesma pista e carro, informa isso e verifica se a quantidade cabe no tanque.
- **A última volta é ouvida.** O rádio lembra o que realmente tocou, foi cortado ou descartado. Só um perigo real pode cortar a "última volta", e então ela volta logo em seguida em forma curta.
- **Melhor volta já na primeira volta lançada.** Se a primeira volta contada da corrida já for a mais rápida da classe, o Mik avisa.
- **O debrief da corrida sempre vem.** Após a chegada ele não espera mais um momento calmo e tenta de novo se se perder. Peça o resumo e o Ben repete na hora.
- **Sem comparação de ritmo a partir de volta de batida.** A média de voltas contra um rival só conta três voltas regulares e não se repete com as mesmas voltas.
- **Pneus apenas com leitura.** Todo aviso de pneu informa se o valor é atual ou antigo. Sem "superaquecimento" por valores antigos.
- **AMS2: saída dos boxes não é volta.** Se os boxes ficam logo antes da linha, sair deles não inicia mais uma volta cronometrada.
- **Ataque final apenas no último terço**, sem elogio após perder posição, e um piloto mais rápido que saiu da sessão é citado nos tempos. A resposta de posição de largada e o aviso de status usam a mesma fonte.

### Alpha 0.42 "Funkfeuer": a grande atualização de idioma

- **Muito mais variedade nos três idiomas.** Cerca de 700 novas formulações por idioma, mais de 2.000 frases novas no total. Cada aviso agora tem de 6 a 8 variantes, e os frequentes têm 8. A detecção é exatamente a que o Crew Chief já faz, só as palavras são novas.
- **Aleatório com memória.** A equipe escolhe cada formulação aleatoriamente e evita as ouvidas mais recentemente. Muitos avisos antes seguiam ordem fixa. Números atualizados logo antes de falar mantêm a frase escolhida.
- **Bandeiras da Sara.** Cada bandeira tem oito falas curtas; amarela continua com três palavras ou menos. As falas mais repetidas nos logs de 13 a 28 de nov. (amarela, pista livre, incidente à frente, tempo restante) não se repetem mais palavra por palavra.
- **Pódio que cresce na emoção.** P3 tem suas próprias falas de comemoração, P2 mais emoção, e a vitória a festa completa com doze variantes. Além de novas falas para vitória na classe, corrida de recuperação e bandeira quadriculada.
- **Largada e saudação.** Dez falas de largada, oito para a volta de apresentação, oito falas de motivação na saudação para treino, qualifying e corrida, e oito aberturas no briefing do menu.
- **Debrief da corrida e resumo de meio de prova.** O debrief pós-corrida tem oito aberturas, oito relatos de duelo e ultrapassagem e oito encerramentos para corridas boas e difíceis. O resumo de meio de corrida tem oito encerramentos por clima/humor e mais falas de gap.
- **Rotina e alertas.** Tempo restante, voltas, última volta, clima, ritmo, classificação, stint, limite de box, rodadas, carros lentos, tráfego por trás, retardatários, pontos de incidente, punições, danos, estratégia e sistemas do carro têm de 6 a 8 variantes.

### Alpha 0.41: iRacing em foco, Sara em tempo real até 200 metros

- **A Sara avisa perigos até 200 m à frente e atrás, mas na hora.** Rodadas, carros parados e lentos vêm imediatamente, em geral em menos de um segundo, atrás de você também. O aviso distante até 1000 m foi removido. A Sara julga "lento" em relação à velocidade normal naquele ponto exato, então um pelotão freando junto não vira mais rodada. No iRacing a bandeira de "off track" também conta. Uma parada na largada é avisada 2 s depois que você volta a andar.
- **Danos no iRacing em detalhes.** O iRacing não tem valores por peça, então o Mik informa reparo obrigatório ou opcional, a força da batida em g e se foi muro ou carro. No box ele informa o tempo de reparo e os fast repairs restantes. Depois de uma batida ele mede quanto tempo você perde por volta e diz se o reparo vale a pena antes do fim. Se você perdeu velocidade final, ele avisa também. Após o verde, danos antes nem eram informados.
- **Pneus no iRacing.** O iRacing só mede pneus quando você para no box. É aí que o Mik passa o quadro dos pneus: médias dianteira e traseira, diferença notável entre interno/meio/externo com o que isso sugere (pressão, cambagem) e o pneu mais gasto. Perguntado depois, a equipe passa esses valores como "da última parada", nunca como atuais.
- **Pit stops no iRacing.** Entrando nos boxes, o Mik confirma o serviço marcado (pneus, litros, fast repair). Se você parar no ponto errado, ele avisa "muito para a frente" e coisas do tipo.
- **Pontos de incidente e avisos por terços.** Com limite, os avisos vêm em um terço, dois terços e pouco antes da punição: "Rob, você não pode se dar ao luxo de muito mais agora…". Sem limite, segue uma dica a cada terço da corrida, limites de pista incluídos, mas só se algo tiver sido somado.
- **Lembrete de limitador de box só quando você sai andando.** Não ao entrar na sessão, nem parado no box.
- **Menos repetição.** Saudação uma vez, bandeira preta com círculo laranja e bandeira preta uma vez, rodada uma vez, apenas a melhor volta mais recente de rival. O Ben não repete mais os pontos de incidente do Mik. Após desclassificação, apenas o aviso em si e o resumo.
- **Números corretos.**
  - Posição e gap são na sua classe, inclusive em corridas multiclasse.
  - Chega de "P1000" e de "1000 carros" no pelotão.
  - Posição de qualifying apenas com tabela de tempos completa.
  - Volta um com incidente não serve de referência.
  - Temperatura da pista apenas medida, e nomes de pista sem sufixos.
  - Voltas deletadas contam no resumo.
- **Combustível.** Consumo de treino e qualifying é o valor inicial para a corrida. A projeção só começa após meia volta, e reabastecimento na garagem não conta mais como consumo.
- **Diagnóstico.** A captura continua rodando após 128 MB. Avisos descartados aparecem no log de conversa, e cada aviso de perigo mostra desde quando o carro parecia suspeito.

### Alpha 0.40: Sara também inicia em inglês e espanhol

- **Voz da Sara em EN e ES.** Com rádio em inglês ou espanhol, o RRCA travava em "A voz selecionada da Sara está preparada, mas não carregada no motor de áudio", mesmo após reiniciar. A verificação de inicialização agora conhece o idioma do pacote da Sara. Obrigado a kamil-malinski pelo relato e pela correção.

### Alpha 0.39: correções após a corrida do RaceRoom em Hockenheim

- **Sua melhor volta como referência.** Quando você sai para a pista no treino ou qualifying, o Ben cita sua melhor volta absoluta para esse carro e pista, com o combustível a bordo e temperatura de pista e ar: "Rob, sua melhor marca absoluta nesta pista até agora é … Essa é a sua referência." Quatro variantes alternadas. Se você estiver falando no rádio, o aviso espera até dois minutos; caso contrário vem na próxima saída.
- **Banco de melhores voltas para o RaceRoom.** O RaceRoom não informa nome do carro, então o banco ficava vazio lá. O modelo do carro do simulador agora serve de chave.
- **Posição correta no grid.** Conta o lugar no grid de largada, não o primeiro valor quando a sessão é criada. Sumiu o "perdeu duas posições desde a largada" com a posição inalterada.
- **Ben não distorce o sentido.** Um aviso formulado livremente não pode inverter a direção ("perdendo terreno" em vez de "se aproximando"), inventar uma causa (como pneu furado), comemorar quando você perde posição ou afirmar "você está mais rápido" sem prova. Caso contrário, usa-se a frase fixa.
- **Comparação correta no treino.** O Ben compara as melhores voltas dos outros pilotos com a sua melhor de hoje, incluindo a hotlap anterior.
- **Defesa por trás consegue passar.** "… está se aproximando" espera mais tempo por um rádio livre e tem prioridade maior. Se o gap ainda se mantém é conferido na hora de falar.
- **A primeira comparação de velocidade máxima chega.** Se expirar sem ser ouvida, é montada de novo com valores atualizados.
- **Chega de "ele vai abrir passagem"** para tráfego de outra classe, ninguém sabe disso de antemão.

### Alpha 0.38: correções após a corrida do LMU no Algarve

- **Sara vem primeiro.** Bandeiras amarelas, acidentes, carros parados e lentos cortam Ben e Mik na hora. Ela só corta uma resposta à sua pergunta por um perigo real.
- **Dois níveis para todos os avisos.** Avisos importantes entram na hora; todo o resto entra na fila e sai assim que o rádio estiver livre. O tempo esperando atrás de um áudio em andamento não conta como idade, e um aviso só é descartado quando seu conteúdo realmente ficou defasado.
- **Amarela com nomes:** "Amarela, há um acidente à frente", "Amarela, há um carro parado à frente" ou "Amarela, há um carro lento à frente", cada um com o nome do piloto. A Sara não relata mais toques de outros pilotos que não têm consequências.
- **Abandonos** também são informados pela Sara sob bandeira amarela.
- **Melhores setores na corrida** são comparados pelo Ben com o setor da volta mais rápida da sua classe, com o nome. Ganhos implausíveis da volta de largada são descartados.
- **Velocidade máxima realmente vem duas vezes.** Se o aviso se perder, volta depois. Só são citados carros que ainda estão rodando e têm nome.
- **Grande resumo do Ben:** uma vez em corridas de até 30 minutos, duas vezes até 60 minutos, três vezes em corridas mais longas.
- **As disputas continuam sendo o centro:** carro à frente, carro atrás, gap para o líder e comparações de melhor volta seguem como antes.

### Alpha 0.37: melhores voltas, velocidade máxima e papéis claros

- **Toda melhor volta do pelotão é avisada**, com o nome e o gap para a sua melhor, no treino, qualifying e corrida, inclusive na volta de largada e na última volta. O aviso espera uma brecha no rádio e só caduca se alguém for mais rápido. Se você ainda não tem volta contada na corrida, o Ben compara com a sua melhor de hoje ou sua última volta.
- **Velocidade máxima duas vezes por corrida:** no primeiro terço e no último quarto o Ben cita os três mais rápidos na reta e a sua marca com a sua posição.
- **Sua melhor conta quando o simulador conta.** Se o RaceRoom aceita uma volta como sua melhor que o Crew Chief marca como inválida, o aviso ainda sai.
- **Ben responde tudo o que é geral:** situação da corrida, gaps, tempo restante, melhores voltas, estratégia. Mik só fala combustível, consumo, pneus, temas técnicos e danos, curto e sem rodeios.
- **Combustível no treino na hora:** uma primeira estimativa após algumas centenas de metros, depois o consumo da primeira volta completa, mesmo se essa volta foi deletada. Se você perguntar quanto combustível uma duração de corrida exige, a equipe calcula em litros.
- **Melhores setores no treino e qualifying** chegam na hora e curtos, com um breve elogio pela sua volta mais rápida.
- **Direção de prova para todos os simuladores:** o Ben comenta advertências e punições com suas próprias palavras e com nomes.
- **Retardatários** só são avisados quando você realmente está alcançando, não com gap constante.
- **Antes da largada** a equipe não acha mais que a corrida acabou e informa o tempo restante como o valor atual.

### Alpha 0.36: correções de bugs

- **Classe correta em corridas multiclasse** (LMU, AMS2, iRacing). O resumo da corrida cita o vencedor da sua classe em vez do vencedor geral. Posição na classe e velocidade máxima da classe estão corretas.
- **FCY e bandeira vermelha no LMU.** Sob FCY ou interrupção da corrida, metade do pelotão não conta mais como "lento" ou "parado".
- **Fontes de combustível citadas com honestidade.** Se você perguntar quanto combustível uma distância exige sem dar um número, a equipe diz de onde vem o consumo: medido, projetado ou estimado do treino e qualifying. Só o seu próprio número é chamado de "seu número".
- **Ben não altera números.** Um aviso de disputa formulado livremente não pode mais transformar "12 segundos" em "2 segundos".
- **Nenhum nome se perde.** Se o aviso combinado da Sara para pit stops ou abandonos não passar, os nomes vêm de novo. Com muitos avisos, o menos importante é descartado primeiro, nunca um abandono.
- **Diagnóstico.** O tempo de resposta às suas perguntas agora mede apenas a resposta em si, não outro aviso no meio.

### Alpha 0.35: a equipe chama no rádio conforme a situação

- **Sem mais níveis de rádio.** Ben, Mik e Sara decidem sozinhos quando a informação vem: eventos na hora, carros à frente e atrás com mais frequência, relatórios técnicos quando há espaço.
- **Spotter pelo rádio.** "Spotter on" e "spotter off" funcionam na hora e duram até reiniciar, inclusive quando o qualifying vira corrida.
- **Nada se perde.** Um aviso que você nunca ouviu não conta como dito e vem na próxima tentativa. Pneus e estado do carro não somem mais com um relatório descartado.
- **Melhores setores na corrida**, mesmo no meio de uma disputa.
- **Avisos mais honestos.** "Se aproximando" só quando o carro atrás realmente chega mais perto; "recuperou" só após uma posição perdida de verdade. Na corrida uma volta mais rápida é sua "melhor volta na corrida", e a volta de largada não é mais referência.
- **Avisos de volta primeiro.** "Faltam duas voltas" e "última volta" vêm antes do tempo da volta.
- **Mik faz anotações sob pedido** ("anote isso").
- **Estável.** Parar e reiniciar rápido entre o qualifying e a corrida não trava mais o Crew Chief, e o modo do spotter fica salvo.

### Alpha 0.32: a equipe vive a corrida

O Ben comenta ultrapassagens e disputas com emoção e com o histórico do duelo, diferente a cada vez (se a frase da IA não chegar em até 2,5 segundos ele usa a frase fixa). A Sara informa pit stops, abandonos e desclassificações em todo o grid, vários em uma frase, além de rodadas e acidentes atrás de você. Em corridas por tempo o Ben avisa o tempo restante aos 15, 10, 5 e 2 minutos com a sua posição. Após a bandeirada o Mik também cita seus pit stops.
