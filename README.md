# ScpBots

**Bots no estilo Counter-Strike para SCP: Secret Laboratory**, feitos como plugin [LabAPI](https://github.com/northwood-studios/LabAPI).

Os bots são os **dummies nativos** do jogo (14.1+), controlados por uma IA que roda no servidor. Eles entram como jogadores normais, jogam de humano ou de SCP, nunca atacam aliados, caçam SCPs (ou humanos, quando são SCP), pegam itens, usam quase todos os itens especiais do jogo, fogem da descontaminação, escapam pelos portões e algemam inimigos.

> [!WARNING]
> O plugin foi compilado contra a versão atual do servidor dedicado, mas **ainda não foi testado num servidor rodando**. Use em servidor de teste primeiro e abra uma issue se algo não funcionar.

---

## Sumário

- [Destaques](#destaques)
- [Requisitos](#requisitos)
- [Instalação](#instalação)
- [Uso rápido](#uso-rápido)
- [Comandos](#comandos)
- [Dificuldades](#dificuldades)
- [Comportamento dos bots](#comportamento-dos-bots)
  - [Times e regras](#times-e-regras)
  - [Bots SCP](#bots-scp)
  - [Combate](#combate)
  - [Armas especiais](#armas-especiais)
  - [Granadas e arremessáveis](#granadas-e-arremessáveis)
  - [Cura e consumíveis](#cura-e-consumíveis)
  - [Itens SCP](#itens-scp)
  - [Loot e armadura](#loot-e-armadura)
  - [Algemas e prisioneiros](#algemas-e-prisioneiros)
  - [Fuga, descontaminação e elevadores](#fuga-descontaminação-e-elevadores)
- [Configuração](#configuração)
- [Como funciona por dentro](#como-funciona-por-dentro)
- [Compilar](#compilar)
- [Limitações conhecidas](#limitações-conhecidas)
- [Contribuindo](#contribuindo)

---

## Destaques

- 🎮 **Comandos estilo CS:** `bot_add`, `bot_kick`, `bot_quota`, `bot_difficulty`, `bot_list`.
- 🧑‍🔬 **Jogam de humano ou de SCP:** Class-D, Cientista, Guarda, MTF e Chaos, ou SCP-173, 049, 049-2, 096, 106, 939 e 3114, perseguindo humanos e usando as habilidades.
- 🤝 **Nunca atacam aliados**, mesmo com friendly fire ligado: seguram o tiro se houver aliado na linha.
- 🎯 **Quatro dificuldades** (easy → expert) com tempo de reação, erro de mira, velocidade de giro e campo de visão diferentes.
- 🔫 **Usam o arsenal inteiro:** armas de fogo, Micro-HID, Jailbird, Particle Disruptor, SCP-127, granadas HE e flash, SCP-018.
- 💊 **Usam consumíveis com critério:** medkit, analgésico, SCP-500, adrenalina, SCP-207, Anti-207, SCP-1853, doces do SCP-330.
- 🎩 **Usam itens SCP táticos:** SCP-268 (invisibilidade), SCP-244 (névoa), SCP-2176 (prender perseguidor), SCP-1576, SCP-914 (melhorar cartão).
- 🔗 **Algemam e escoltam** inimigos desarmados até a zona de fuga.
- 🚪 **Navegam o mapa:** portas com cartão, elevadores entre zonas, fuga pela Surface, evacuação da LCZ antes da descontaminação.
- ⚙️ **Tudo configurável:** cada comportamento tem uma chave própria na config.
- 🧩 **Respeitam outros plugins:** pegar item, algemar, arremessar, usar SCP-914 e SCP-330 passam pelo fluxo do próprio jogo e disparam os eventos do LabAPI.

---

## Requisitos

| Item | Versão |
|---|---|
| SCP: Secret Laboratory Dedicated Server | 14.1 ou mais novo (com dummies nativos) |
| LabAPI | a que vem com o servidor (o plugin pede a mesma versão com que foi compilado) |
| Para compilar | .NET SDK 8+ e as DLLs do servidor dedicado |

Não precisa de EXILED nem de outras dependências.

---

## Instalação

1. Baixe o `ScpBots.dll` da [última release](../../releases/latest).
2. Copie para a pasta de plugins do LabAPI no servidor:
   - `LabAPI/plugins/<porta>/` para um servidor específico, ou
   - `LabAPI/plugins/global/` para todos.
3. Reinicie o servidor.
4. A config é gerada em `LabAPI/configs/<porta>/ScpBots/config.yml`.

No console deve aparecer:

```
ScpBots 1.1.3 habilitado. Comandos (RA/console): bot_add, bot_kick, bot_quota, bot_difficulty, bot_list
```

---

## Uso rápido

No Remote Admin (ou no console do servidor):

```
bot_quota 10          # mantém 10 participantes (bots + jogadores); quando alguém entra, um bot sai
bot_difficulty hard   # muda a dificuldade de todos os bots
bot_add 2 expert      # adiciona mais 2 bots no nível expert
bot_list              # mostra o que cada bot está fazendo
bot_kick all          # remove todos e zera a quota
```

Os bots entram como espectadores e nascem no começo do round (o jogo sorteia as classes) ou na próxima onda MTF/Chaos.

---

## Comandos

Funcionam no Remote Admin e no console do servidor. Precisam da permissão **PlayersManagement**.

| Comando | O que faz |
|---|---|
| `bot_add [n] [easy\|normal\|hard\|expert] [nome]` | Adiciona `n` bots (padrão 1). Eles nascem no começo do round ou na próxima onda. |
| `bot_kick [nome\|id\|all]` | Remove um bot. `all` (ou sem argumento) remove todos e zera a quota. |
| `bot_quota [n]` | Mantém bots + jogadores = `n`. Quando um humano entra, um bot sai; quando sai, um bot entra. `0` desliga. |
| `bot_difficulty [nível]` | Muda a dificuldade de todos os bots e dos próximos. |
| `bot_list` | Mostra id, nome, classe, dificuldade e estado da IA de cada bot. |

Os nomes recebem a tag da config: `[BOT] Gabriel`, `[BOT] Carla`...

---

## Dificuldades

| Nível | Reação | Erro de mira | Giro | Visão |
|---|---|---|---|---|
| easy | 0,9 s | 9° | 160°/s | 90°, 25 m |
| normal | 0,55 s | 5° | 260°/s | 110°, 40 m |
| hard | 0,3 s | 2,5° | 420°/s | 130°, 60 m |
| expert | 0,15 s | 1° | 720°/s | 150°, 80 m |

A dificuldade também muda a chance de usar granadas e a investida do Jailbird (25% no easy a 80% no expert).

---

## Comportamento dos bots

### Times e regras

- **Entram como jogadores normais.** O jogo sorteia as classes no início do round e coloca os bots nas ondas de respawn MTF/Chaos. Nada disso é forçado pelo plugin.
- **Jogam o papel que o sorteio der**, humano ou SCP (veja [Bots SCP](#bots-scp)). Com `play_as_scp: false`, só jogam de humano: SCP vira Class-D e zumbi vira espectador.
- **Times do jogo:**
  - Cientista, Guarda e MTF formam um lado.
  - Class-D e Chaos formam o outro.
  - SCPs são inimigos de todos os humanos.
- **Nunca atacam aliados.** Mesmo com friendly fire ligado, o bot segura o tiro se houver aliado (ou neutro, ou prisioneiro) na linha de tiro.
- **Nunca atiram em prisioneiros** (inimigos já algemados).

### Bots SCP

Com `play_as_scp: true` (padrão), o sorteio do round pode dar SCP a um bot, como a qualquer jogador. Bots SCP caçam todos os humanos (dos dois lados, inclusive algemados) e usam as habilidades pelo emulador de teclas dos dummies, então o jogo valida cooldowns, distâncias e eventos como para um jogador.

- **Caçar:** patrulham as salas correndo (173, 049-2, 939) ou andando.
- **Perseguir:** ao ver um humano, correm atrás dele (reto se o veem, pelo caminho de salas se não). Ao perdê-lo de vista, vão até a última posição vista por mais tempo que um bot humano.
- **SCP-079** (sem corpo) vira um SCP com corpo que ninguém esteja usando (173, 106, 049, 096, 939 ou 3114); se todos estiverem em jogo, vira Class-D.
- **Bot morto e reanimado pelo SCP-049** vira zumbi e joga.

| SCP | O que o bot faz |
|---|---|
| **SCP-173** | Anda quando ninguém olha (o jogo trava o movimento). Quebra o pescoço a ~1,5 m com o alvo na mira. Observado e com o alvo a até ~8 m, faz **blink** mirando nos pés do alvo (mata se cair em cima). Com 2+ observadores, liga o **Breakneck** para blinks mais longos. |
| **SCP-049** | Toca o alvo a ~1,7 m. Usa o **Sense** em humano visto a 4–20 m. Sem alvo, vai até corpos humanos recentes (até 16 s, 30 m) e **reanima**, criando zumbis. |
| **SCP-049-2** | Persegue correndo e ataca de perto. Sem alvo e ferido, **come** um corpo humano perto para recuperar vida. |
| **SCP-096** | Calmo, só anda. Quando alguém olha o rosto, para e segura **R** para começar a fúria (no jogo atual a fúria não começa sozinha). Furioso, persegue só os alvos dele, sabendo onde estão mesmo sem ver, com **Charge** em linha reta a 4–12 m e ataque de perto. |
| **SCP-106** | Ataca de perto (leva para a Pocket Dimension). Usa o **Stalk** para chegar afundado em alvo a 18 m ou mais e para fugir com menos de 30% de vida; sobe perto do alvo ou quando a vida volta. |
| **SCP-939** | Garra de perto. **Investida** focado, com o alvo a 4–9 m e caminho livre. **Nuvem amnésica** ao achar 2+ humanos a até 10 m (no máximo a cada 30 s). |
| **SCP-3114** | Tapa de perto. **Estrangula** humano sozinho (ninguém a 8 m) que está de costas. |

### Combate

- Patrulham as salas da zona e reagem ao ver um inimigo ou ao levar tiro.
- Fazem strafe e atiram em rajadas; o erro de mira e o tempo de reação dependem da dificuldade.
- Recuam para recarregar e perseguem a última posição vista do inimigo.
- Fogem se estiverem desarmados.
- **Portas e checkpoints:** como no jogo o cartão só vale na mão, o bot saca o cartão que abre a porta, interage e volta para a arma. Portas internas de checkpoint são ignoradas, e o bot sempre usa o checkpoint em si.
- **Procuram cartão quando precisam:** se acham uma porta que nenhum cartão deles abre, procuram por 90 s um cartão melhor a até 45 m, mesmo sem vê-lo e mesmo durante a fuga. Quando pegam um que abre, tentam a porta de novo.
- Escolhem a melhor arma por nível (pistola → submetralhadora → fuzil → FR-MG-0/SCP-127) e trocam quando a atual fica sem munição.

### Armas especiais

#### Micro-HID (modo primário)
- Trocam para ele quando o inimigo está a até 13 m, ou sempre que não têm arma de fogo com munição. Voltam para a arma de fogo quando o alvo passa de 18 m.
- Seguram o gatilho para girar (~3 s), avançam até uns 4 m e mantêm o raio (6 m de alcance) no peito do alvo.
- Soltam o gatilho se um aliado ou neutro entrar na frente do raio.
- Nunca usam o modo carregado (que pode explodir) e ignoram Micro quebrado ou sem energia.

#### SCP-127
- Arma principal, no mesmo nível da FR-MG-0, com as mesmas regras de mira, rajada e aliados na frente.
- O carregador se regenera sozinho e não há recarga: quando esvazia, trocam para outra arma e não procuram munição para ele.

#### Particle Disruptor
- Guardam as poucas cargas para o que vale a pena: SCPs, alvos a 18 m ou mais, ou quando não têm outra arma com munição.
- **Tiro único** (perfura e explode) a partir de 6 m; **rajada** mais perto. Trocam de modo sozinhos.
- Mira mais caprichada que nas outras armas, e ficam parados enquanto o tiro carrega.
- Como o tiro único atravessa jogadores, não atiram se houver aliado, neutro ou prisioneiro perto da linha até 25 m depois do alvo.

#### Jailbird
- Sem arma de fogo nem Micro, é a arma principal. Com arma de fogo, só trocam com o inimigo a até 5 m (ou quando a arma está vazia) e voltam acima de 9 m.
- **Golpe:** a até ~2,2 m. Não golpeiam se houver aliado, neutro ou prisioneiro colado no alvo.
- **Investida:** de 3,5 a 9 m, com caminho livre de aliados. A chance aumenta com a dificuldade, com intervalo de 4 a 7 s entre tentativas.
- Nunca trocam de item no meio de uma investida e ignoram Jailbird quebrado.

### Granadas e arremessáveis

Todos usam o arremesso do próprio jogo (pino, animação, projétil real e eventos do LabAPI). O ângulo é calculado simulando a trajetória de cada item.

| Item | Quando | Segurança |
|---|---|---|
| **Granada HE** | 2+ inimigos juntos, ou na última posição de quem se escondeu atrás de cobertura (8–28 m) | Nunca com aliado, neutro ou prisioneiro perto do impacto, nem perto de si |
| **Flash** | Inimigo à vista (6–20 m) | Idem |
| **SCP-018** | Inimigo à vista a 10–25 m; mais chance contra SCPs | Ninguém protegido a 30 m do alvo nem de si. Depois de jogar, recuam por 6 s |
| **SCP-2176** | Na fuga, perseguidor à vista a 4–18 m e em **outra** sala (apaga as luzes e tranca as portas dela por 13 s) | Nunca com aliado, neutro ou prisioneiro naquela sala |

Esperam 8 s entre granadas; a chance de jogar aumenta com a dificuldade.

### Cura e consumíveis

Fora de combate, com vida abaixo de `heal_below_fraction`, curam-se com medkit ou analgésico. Em combate, usam o item recuando de lado sem tirar os olhos do inimigo; na fuga, usam correndo. Depois voltam para a arma.

| Item | Uso |
|---|---|
| **SCP-500** | Guardado para emergência: em combate com vida abaixo de 35%, a qualquer momento contra efeitos graves (parada cardíaca, veneno, hemorragia, sangramento, queimadura, corrosão, asfixia), e fora de combate só se a vida estiver bem baixa ou for o único remédio. |
| **Adrenalina** | Não cura, dá vida artificial e estamina. Em combate com vida baixa quando não há SCP-500, e na fuga (fugindo de SCP ou feridos) para correr mais. |
| **SCP-207** | +30 de vida, velocidade e estamina infinita, mas tira vida enquanto se mexe. Uma dose só (nunca acumulam), com vida acima da metade, para trajetos longos (fuga, evacuação da LCZ) e para fugir de SCP. |
| **Anti-SCP-207** | Cura enquanto anda e salva de um golpe fatal. Em combate ou na fuga com vida abaixo de 35%, depois do SCP-500. |
| **SCP-1853** | Tomam patrulhando. O efeito melhora mira, recuo, recarga e uso de itens, mais forte quanto maior o perigo. |

**Combinações perigosas evitadas:** nunca tomam SCP-207 junto com Anti-207 (o jogo explode o jogador), nem SCP-1853 com qualquer um dos dois (envenena).

#### Doces do SCP-330
- **Pegar:** sem inimigo por perto e fora do aviso de descontaminação, vão ao pote se ele estiver a até 60 m (25 m para quem está fugindo). Param no limite por vida (2 por padrão), porque o doce seguinte cortaria as mãos.
- **Comer, só os seguros.** Nunca o Rosa (explode quem come), o Preto (efeito aleatório, que pode ser explosão) nem os assombrados de evento.
  - Patrulhando: Azul (+30 de vida artificial que não some) se não tiverem nenhuma; feridos, Verde, Vermelho ou Arco-íris.
  - Em combate com vida baixa: Roxo, Vermelho, Arco-íris ou Azul, depois do SCP-500, do Anti-207 e da adrenalina.
  - Na fuga: Amarelo (velocidade e estamina) e, com vida baixa, Vermelho ou Arco-íris.
- Pegam doce do chão só se o doce à mostra for seguro.

### Itens SCP

#### SCP-268 (chapéu)
Fugindo de um inimigo visto há menos de 3 s e a até 25 m, vestem o chapéu e ficam invisíveis por até 15 s, continuando a fuga. Se resolverem lutar, tiram o chapéu. Respeitam o cooldown de 120 s.

#### SCP-244 (vaso)
Na fuga, com o perseguidor a 6–25 m, largam o vaso ativo aos pés: a névoa gelada bloqueia a visão e dá hipotermia. Nunca com aliado, neutro ou prisioneiro a menos de 15 m, nem dentro de elevador. Nunca pegam um vaso já ativo do chão (isso desligaria a armadilha).

#### SCP-1576 (gramofone)
O bot não tem voz, então toca para os jogadores reais: só com um humano real, não inimigo, a até 10 m e sem inimigo visto há 15 s. Continua patrulhando enquanto toca; qualquer mudança de estado interrompe.

#### SCP-914 (melhorar cartão)
1. Sem inimigo por perto e fora do aviso de descontaminação, se a máquina estiver livre e a até 80 m (40 m para quem está fugindo), e o melhor cartão ainda puder melhorar (abaixo de MTF Capitão/Gerente/Chaos/O5).
2. Entram na câmara de entrada e largam o cartão.
3. Vão ao painel, giram o botão até **Fine** e ativam, ficando fora da câmara.
4. Esperam a máquina terminar e pegam o cartão novo na câmara de saída.

Desistem se alguém pegar o cartão, se a rota falhar ou se demorar demais. Só funciona com o `914_mode` do servidor processando itens largados (o padrão, `DroppedAndHeld`).

### Loot e armadura

- **Pegam itens do chão** pelo fluxo de busca do próprio jogo: respeitam o tempo de busca e os limites do inventário, e outros plugins podem cancelar a busca pelos eventos do LabAPI.
- **Prioridade:** arma melhor, armadura, remédio, munição da arma que carregam e cartão melhor. Com o inventário cheio, trocam o pior cartão por um melhor. Itens especiais (Micro-HID, Disruptor, Jailbird, itens SCP) têm peso próprio e são pegos um por vez.
- **Armadura:**
  - Sem armadura, pegam a primeira que acharem, com prioridade alta.
  - Com armadura, trocam só por uma melhor (leve → combate → pesada). O jogo solta a antiga no chão, então a troca funciona mesmo com o inventário cheio.
  - Class-D e Cientistas param na de combate: eles sofrem penalidade maior de velocidade e estamina, e a pesada atrapalharia a fuga.

### Algemas e prisioneiros

- **Algemam inimigos humanos desarmados** (mãos vazias, cartão, remédio...): o bot armado chega perto, fica ~1,5 s ao lado e algema, com as mesmas checagens e eventos `Cuffing`/`Cuffed` do jogo. Se o alvo sacar uma arma, ou fugir para mais de 15 m por 3 s, o bot volta a atirar.
- **Escoltam prisioneiros** até a zona de fuga, pelo portão e pela Surface, esperando se o prisioneiro ficar a mais de 8 m. Lá, o jogo troca o time: Class-D algemado vira MTF, Cientista algemado vira Chaos.
- **Algemados, seguem quem os algemou:** ficam a cerca de 2 m, correm se ficarem para trás e, se perdem a pessoa de vista, vão atrás dela pelo caminho de salas e elevadores. Algemados pelo admin (sem dono), ou com o dono morto, ficam parados.

### Fuga, descontaminação e elevadores

- **Fuga (Class-D e Cientistas sem algemas):** vão até o elevador de portão mais perto da zona de fuga, sobem à Surface e correm até a saída. O jogo faz a troca: Class-D vira Chaos, Cientista vira MTF. No caminho, só desviam para itens a menos de `escape_loot_distance`. Sem cartão para o checkpoint ou o portão, saem para procurar um (a até 45 m) e voltam a tentar a fuga em 20 s. Se o caminho falhar 5 vezes por outro motivo, desistem por 40–70 s.
- **Descontaminação da LCZ:**
  - Faltando `lcz_evacuate_seconds` (150 s), largam loot, cura e patrulha e vão para o elevador de checkpoint mais próximo. Só lutam se um inimigo aparecer e estiverem armados.
  - Faltando `lcz_panic_seconds` (45 s), ignoram inimigos e só correm.
  - Fora da LCZ, não voltam para ela.
- **Elevadores (LCZ↔HCZ, HCZ↔Entrance, portões↔Surface):** chamam o elevador, entram até o meio da cabine, apertam o painel e saem no andar certo. Em geral patrulham a zona atual, mas às vezes trocam de zona. Também usam elevadores internos de uma sala, como o da contenção do SCP-049/173, quando o próximo ponto fica em outro andar.

---

## Configuração

Arquivo: `LabAPI/configs/<porta>/ScpBots/config.yml`. Todas as chaves `use_*` vêm ligadas por padrão.

| Chave | Padrão | Uso |
|---|---|---|
| `is_enabled` | `true` | Liga ou desliga o plugin. |
| `bot_quota` | `0` | Quota inicial (o mesmo que `bot_quota`). |
| `default_difficulty` | `Normal` | Dificuldade dos bots novos. |
| `name_tag` | `[BOT] ` | Prefixo do nome. |
| `names` | lista | Nomes sorteados. |
| `play_as_scp` | `true` | Bots podem ser SCP (sorteio e zumbi do 049), caçam humanos e usam as habilidades. SCP-079 vira outro SCP. |
| `replace_scp_with_class_d` | `false` | Só com `play_as_scp: false`: bot sorteado SCP vira Class-D. |
| `allow_looting` | `true` | Bots pegam itens do chão. |
| `loot_radius` | `14` | Distância máxima (m) para buscar um item. |
| `open_doors` | `true` | Bots abrem portas. |
| `use_micro_hid` | `true` | Bots usam e pegam o Micro-HID. |
| `use_quick_medical` | `true` | Bots usam SCP-500 e adrenalina em combate e na fuga. |
| `use_scp914` | `true` | Bots melhoram o cartão no SCP-914 (Fine). |
| `use_scp330` | `true` | Bots pegam e comem doces do SCP-330 (só os seguros). |
| `use_scp1576` | `true` | Bots tocam e pegam o SCP-1576. |
| `use_scp244` | `true` | Bots usam e pegam o SCP-244. |
| `use_scp2176` | `true` | Bots jogam e pegam o SCP-2176. |
| `use_scp1853` | `true` | Bots tomam e pegam o SCP-1853. |
| `use_scp268` | `true` | Bots usam e pegam o SCP-268. |
| `use_scp207` | `true` | Bots usam e pegam SCP-207 e Anti-SCP-207. |
| `use_armor` | `true` | Bots pegam e trocam armadura. |
| `use_scp018` | `true` | Bots jogam e pegam o SCP-018. |
| `use_scp127` | `true` | Bots usam e pegam o SCP-127. |
| `use_disruptor` | `true` | Bots usam e pegam o Particle Disruptor. |
| `use_jailbird` | `true` | Bots usam e pegam o Jailbird. |
| `throw_grenades` | `true` | Bots jogam granadas HE e flash. |
| `cuff_unarmed_enemies` | `true` | Algemar inimigos humanos sem arma na mão em vez de atirar. |
| `escort_prisoners` | `true` | Levar os prisioneiros até a zona de fuga. |
| `try_escape` | `true` | Class-D e Cientistas tentam escapar pela Surface. |
| `escape_loot_distance` | `8` | Itens até esta distância (m) ainda são coletados durante a fuga. |
| `lcz_evacuate_seconds` | `150` | Segundos antes da descontaminação em que os bots saem da LCZ e param de entrar nela. |
| `lcz_panic_seconds` | `45` | Abaixo disso, ignoram inimigos e só correm para sair. |
| `heal_below_fraction` | `0.6` | Abaixo desta fração da vida, o bot se cura se não houver inimigo à vista. |
| `debug` | `false` | Loga as trocas de estado da IA com o motivo (alvo, item, porta sem cartão, travado, resultado do SCP-914/330...). |

---

## Como funciona por dentro

Cada bot é um dummy nativo (`DummyUtils.SpawnDummy`) com um `BotController` que roda uma máquina de estados:

```
Bot SCP:   Hunt ⇄ Chase ⇄ Search · Special (reanimar, comer corpo)

Bot humano:
Idle → Roam ⇄ Loot / Candy / Upgrade914
          ↓ inimigo visto
       Engage ⇄ Chase
          ↓ vida baixa / desarmado / ameaça
       Heal · Flee · Evacuate · Escape · Detain · Escort · Follow
```

- **Andar e olhar:** o bot escreve a posição desejada no motor do personagem e o servidor move com colisão, degraus e gravidade; a mira gira a câmera com a velocidade e o erro da dificuldade.
- **Atirar, recarregar, mirar:** pelo emulador de teclas dos dummies (`DummyActionCollector`), as mesmas ações que um jogador aperta.
- **Navegação:** grafo próprio de salas e portas (Dijkstra), com ligações de elevador; sem navmesh. Detector de travamento pula, desvia ou troca de destino; ficar na fila atrás de outro jogador não conta como travado (só depois de ~9 s), então bots em bando não desistem todos juntos.
- **Ações de jogo** (pegar item, algemar, arremessar, usar item, SCP-914, SCP-330) passam pelo fluxo do próprio servidor, então eventos do LabAPI, permissões e limites continuam valendo.

| Arquivo | Responsabilidade |
|---|---|
| `Plugin.cs`, `Config.cs` | Entrada do plugin e configuração |
| `Commands/BotCommands.cs` | Comandos de RA/console |
| `Core/BotManager.cs` | Criar/remover bots, quota, nomes, troca de SCP por Class-D |
| `Core/Difficulty.cs`, `Core/Teams.cs`, `Core/LczTimer.cs` | Presets, times, tempo até a descontaminação |
| `Ai/BotController.cs` | Máquina de estados e decisões |
| `Ai/Perception.cs` | Visão (campo de visão + raycast) e memória do alvo |
| `Ai/Navigator.cs`, `Ai/RoomGraph.cs` | Caminho entre salas, portas e elevadores |
| `Ai/Combat.cs`, `Ai/DummyInput.cs` | Armas, mira e entrada emulada |
| `Ai/Grenades.cs` | Granadas, SCP-018 e SCP-2176 |
| `Ai/Consumables.cs`, `Ai/Candy.cs` | Itens de uso rápido e SCP-330 |
| `Ai/Looting.cs` | Escolha e coleta de itens |
| `Ai/Detaining.cs` | Algemar e escoltar |
| `Ai/Scp914Use.cs` | SCP-914 |
| `Ai/ScpBrain.cs`, `Ai/Scp/*.cs` | Bots SCP: caçar, perseguir e a IA de cada SCP |

A API do jogo usada em cada ponto está documentada em [docs/api-dummies.md](docs/api-dummies.md).

---

## Compilar

Precisa do .NET SDK 8+ e das DLLs do **servidor dedicado** (as do cliente não servem, porque o cliente é IL2CPP).

1. Instale o *SCP: Secret Laboratory Dedicated Server* (Steam, app 996560) ou baixe só a pasta `SCPSL_Data/Managed`.
2. Compile apontando `SL_MANAGED` para essa pasta:

```powershell
dotnet build ScpBots -c Release -p:SL_MANAGED="C:\caminho\SCP Secret Laboratory Dedicated Server\SCPSL_Data\Managed"
```

A DLL sai em `ScpBots\bin\Release\net48\ScpBots.dll`. Também dá para definir a variável de ambiente `SL_REFERENCES` com o mesmo caminho em vez de passar `-p:SL_MANAGED`.

---

## Limitações conhecidas

- **Teste em jogo:** compilado contra a versão atual do servidor dedicado, mas ainda não testado num servidor rodando.
- **Elevadores:** elevador trancado (descontaminação, nuke, admin) é evitado. Se a viagem falhar (travou, trancou ou passaram 45 s), o bot evita esse elevador por 60 s.
- **Fuga:** na Surface, o bot anda em linha reta do portão até a zona de fuga, desviando com raycasts. Saindo do portão mais longe, pode travar em obstáculos; depois de 5 falhas, desiste por 40–70 s. Bots algemados não fogem sozinhos.
- **Navegação:** por salas e portas, sem navmesh. Em salas com obstáculos no meio, o bot pode travar um pouco.
- **Granadas:** a mira simula a trajetória sem arrasto nem quicadas. Em corredores com teto baixo, a granada pode bater no teto.
- **Jailbird:** o empurrão da investida pode não se aplicar a dummies.
- **SCP-127:** o bot só volta para ele depois que a arma atual fica sem munição.
- **SCP-268:** abrir portas quebra a invisibilidade.
- **SCP-244:** os bots não desviam da névoa.
- **SCP-1576:** não foi verificado se os jogadores próximos ouvem a transmissão iniciada por um bot.
- **SCP-914:** não foi verificado se a posição do painel deixa o bot chegar perto do botão sem travar.
- **Bots SCP:** é a parte mais nova e menos testada. Habilidades que dependem de mira (blink do 173, investida do 939, Sense do 049) podem errar mais que um jogador. Não usam o Hunter's Atlas do 106, não arrombam portões de propósito com o 096, e o 173 só se aproxima quando ninguém olha. SCPs sem cartão desviam de portas com permissão.

---

## Contribuindo

Issues e pull requests são bem-vindos. Ao relatar um problema, inclua:

- a versão do servidor e do LabAPI;
- o que o bot estava fazendo (`bot_list` mostra o estado da IA);
- o log com `debug: true` na config, se possível.
