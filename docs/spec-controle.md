# Spec técnica: interface 100% jogável no controle

Objetivo: do menu inicial até sair do jogo, tudo o que dá para fazer com mouse e teclado dá para fazer com um controle (Xbox, PlayStation, Steam Deck), sem tocar no teclado nem no mouse. Mouse e teclado continuam iguais.

Código analisado: `Builder/BuilderPanel.cs`, `Builder/BuilderInput.cs`, `View/TopDownCamera.cs`, `Race/RaceController*.cs`, `Race/Controles.cs`, `Race/RaceMinimap.cs`, `UI/Construtor.uss` e a cena `Construtor.unity`.

---

## 1. Como está hoje

### 1.1 O que o controle já faz

| Onde | Botão | Código |
|---|---|---|
| Corrida (todos os modos) | RT = acelerador analógico (zona morta 0,06) | `RaceController.Trigger` |
| | A/✕ = recolocar | `PadPressed(k, p => p.buttonSouth)` |
| | X/□ ou RB = turbo | `PadTurbo` |
| | D-pad ◀ ▶ = meia − / meia + | `HalfPad` |
| | Start = largar (corrida livre), avançar (campeonato) | `AnyPadStart` |
| Carreira | Start = Enter (abrir prova, avançar resultado e cena) | `CareerKeys` |
| Online | os mesmos, 1º controle = jogador 1, 2º = jogador 2 local | `OnlineRace.cs:94` |

O controle k é do jogador k (`PadOf(set)` = `Gamepad.all[set]`); com um humano só, o 1º controle pilota em qualquer trilho.

### 1.2 O que existe na UI e ajuda

- A cena tem um `EventSystem` com `InputSystemUIInputModule` e as ações padrão (`DefaultInputActions`): o analógico esquerdo e o D-pad já chegam ao UI Toolkit como `NavigationMoveEvent`, A como `NavigationSubmitEvent` e B como `NavigationCancelEvent`. **Ninguém trata esses eventos** (nenhum `NavigationCancelEvent` no código).
- Quase tudo é `Button` (184 `Btn(` + 12 `new Button` + 9 `IconBtn`), que já é focável e responde a A.
- Os sliders (`SliderInt`/`Slider`, 11), toggles (8) e foldouts (3) também são focáveis.

### 1.3 O que impede o controle

1. **Sem foco inicial.** Nenhuma tela põe o foco num botão ao abrir. `ShowMenu` faz `Blur()` de propósito. Sem foco, o D-pad não faz nada.
2. **Sem contenção de foco.** As camadas (menu inicial, carreira `k-layer`, loja, garagem, Opções `keys-screen`, desafios `d-*`, pausa, cenas, tutorial) ficam todas no mesmo `root`. A navegação pode sair da tela aberta e cair no painel lateral escondido atrás dela.
3. **Foco invisível.** O USS só tem `:focus` em `.btn` (borda) e `.start-opt`. Peças da paleta (`.tile`), fichas da sequência (`.chip`), abas da paleta (`.pal-tab`), cores (`.swatch`), pinos do mapa, sliders e toggles não mostram foco.
4. **Voltar é só Esc.** Cada tela lê `Keyboard.current.escapeKey` no seu `*Keys()` (`CareerKeys`, `DesafioKeys`, `ShopKeys`, `KeysUpdate`, `BuilderInput`, `BuilderPanel.Update`). O B do controle não volta de lugar nenhum.
5. **Atalhos só de teclado** espalhados em 12 lugares: `BuilderInput.HandleKeys` (peças 1–0, F, E, R, Del, ⌫, Esc, Ctrl+Z/Y), `BuilderPanel.Update` (Tab, C, Q, Ctrl+S), `TopDownCamera` (V), `CamKeys` (1–4), `Tags` (F1), `Narra` (F2), pausa (P), carreira (← → G Esc), desafios, loja.
6. **Construtor depende do mouse** (`BuilderInput.HandleMouse`): selecionar peça na mesa, arrastar a largada, pôr e mover enfeites, esticar a arquibancada pelos pegadores. A câmera (`TopDownCamera.Update`): mover (botão direito/meio), girar na 3D, zoom (roda).
7. **Arrastos na corrida:** marcador da meia na barra ACELERAR (`half` com `PointerMove`), minimapa (mover e redimensionar, `RaceMinimap`). Os dois são opcionais (o controle já tem ◀ ▶), mas o minimapa não tem outro jeito.
8. **Texto:** 7 campos (`TextField`): nome da pista, nome do piloto e do campeonato, nome no online, código da sala, chat, endereço do servidor.
9. **Dicas só no hover:** 46 `tooltip`. Com controle não há hover.
10. **Textos que falam de tecla e clique:** dicas da carreira ("← → escolhe a prova · Enter abre…"), do construtor, do tutorial (passos de botão direito, roda, V, Q, F, Delete), botões com "(Esc)", "(Enter)", "(Q)".
11. **Conflitos já existentes:** na corrida o D-pad é meia e também navegação (resolvido com `HalfFocusGuard`, que tira o foco); no grid, A (recolocar) também aperta o botão focado; Start é largar e não pausa (pausa é só P).
12. **Opções:** remapeia só teclado; não mostra o controle.
13. **`DropdownField`** ("Sua pista", partida rápida): o menu que abre é uma janela à parte; precisa ser conferido com o controle.

---

## 2. Inventário de telas

Legenda da coluna Controle: ✔ funciona; ◐ funciona com foco mas falta foco inicial/voltar/visual; ✘ precisa de código novo.

| # | Tela | Onde | O que tem | Controle | Falta |
|---|---|---|---|---|---|
| T1 | Menu inicial | `BuilderPanel.BuildStartMenu` | 6 modos, Peças, Opções, Sair | ◐ | foco em Carreira; B não faz nada (ou pergunta "Sair?") |
| T2 | Opções | `RaceController.BuildKeysUI` | idioma, teclas por jogador, Steam, servidor, lista de atalhos | ◐ | foco, B fecha, seção CONTROLE, campo do servidor (texto) |
| T3 | Peças (loja) | `Shop.cs` `shopLayer` | mesa, peças, comprar | ◐ | foco, B fecha, rolagem segue o foco |
| T4 | Construtor: painel lateral | `BuilderPanel.BuildLayout` | Nova, nome, Salvar, tamanho, mesa, frente/trás, peça selecionada, sequência, biblioteca + filtro, vista e edição | ◐ | foco, rolagem, nome (texto), abas da paleta |
| T5 | Construtor: mesa e paleta | `BuilderInput`, `palBar`, `tableStatus`, `actionBar` | encaixar, selecionar, apagar, arrastar, enfeites, câmera | ✘ | modo mesa com cursor (seção 4) |
| T6 | Construtor: Fechar circuito | `closeBox` | busca com Cancelar (Esc) | ◐ | B cancela |
| T7 | Corrida: aba lateral | `BuildUI`, `DrawRaceSetup`, `DrawCarCard`, fantasma | trilhos, carros, Jogador/Robô, qualidade, regras, sliders, ajuste do carro, Largar | ◐ | foco, rolagem |
| T8 | Corrida: HUD | `pads`, `camMenu`, minimapa, etiquetas, narração | ACELERAR/TURBO, câmera, F1, F2 | ✔ pilotar · ✘ resto | câmera, F1/F2, pausa no Start |
| T9 | Pausa | `Pause.cs` `pauseBox` | Continuar, Voltar ao grid | ✘ | pausa no Start, foco em Continuar |
| T10 | Resultado e nota | `DrawResult`, `DrawRate`, `DrawRecCard` | botões, estrelas 1–5 | ◐ | foco no primeiro |
| T11 | Campeonato: montagem | `Champ.cs DrawSetup` | pilotos (nome, IA, qualidade), etapas, regras, histórico (foldouts) | ◐ | nome (texto), foco, rolagem |
| T12 | Campeonato: andamento, pódio, tabela | `DrawRun`, `DrawPodium`, `DrawChampScore` | avançar, tabela | ◐ | foco |
| T13 | Escolha do carro (etapa) | `CarPick.cs` | um cartão por humano, cada um no seu tempo | ✘ | cada controle mexe no seu cartão (seção 5.4) |
| T14 | Online: entrada | `BuildOnlineUI` | Steam, nome, criar, código, entrar, lista de salas, partida rápida (tamanhos, pista) | ◐ | nome e código (texto), dropdown |
| T15 | Online: sala | `DrawLobby` | cores, formato, trilhos, etapas (− + ▲ ▼ ✕), sugestões, convidar amigos, pronto, chat | ◐ | chat (texto), foco |
| T16 | Online: corrida e sorteio | `DrawOnlineRun`, `ShowSorteio` | sair, nota | ◐ | foco |
| T17 | Carreira: saves | `k-saves` | save, Recomeçar, voltar | ◐ | foco, B volta |
| T18 | Carreira: mapa | `DrawMapUI`, pinos | região ◀ ▶, provas ← →, cartão, garagem (G) | ◐ (← → e Start) | D-pad/LS nas provas, LB/RB região, Y garagem, B volta |
| T19 | Carreira: garagem | `ShowGarage` | opções e níveis | ◐ | foco, B fecha |
| T20 | Carreira: pausa, resultado, construtor | `k-pause`, `k-result`, `k-build` | continuar, reiniciar, mapa · próxima · cancelar, correr | ◐ | foco, B |
| T21 | Cenas do enredo | `Cenas.cs` | fala, clicar avança | ◐ (Start) | A avança, B pula |
| T22 | Desafios | `Desafio.cs` `d-*` | semana, pista do dia, placar Global/Amigos, histórico, prêmio | ◐ | foco, abas no LB/RB, B volta |
| T23 | Tutorial | `Tutorial.cs` | passos com texto e condição | ✘ | passos e textos para controle (seção 6) |
| T24 | Avisos | `toast`, confirmações "aperte de novo" (`Arm`) | — | ✔ | trocar "clique" por "aperte" nos textos |

---

## 3. Arquitetura

### 3.1 `UI/Pad.cs`: entrada de interface num lugar só

Uma classe estática, lida uma vez por quadro, que junta teclado e todos os controles e diz o que foi pedido:

```csharp
public static class Pad
{
    public enum Ui { Confirmar, Voltar, Acao1, Acao2, AbaAnt, AbaProx, PagAnt, PagProx, Menu, Vista }
    public static bool Down(Ui a);          // apertou neste quadro (qualquer controle ou a tecla equivalente)
    public static Vector2 Mover;            // analógico esquerdo + D-pad, com repetição (0,5 s e 0,1 s, os do módulo)
    public static Vector2 Olhar;            // analógico direito (câmera, rolagem)
    public static bool Ativo { get; }       // o último toque foi num controle (modo controle, 3.4)
    public static Gamepad Ultimo;           // para os glifos
}
```

Mapeamento (botões pela posição, que vale para Xbox e PlayStation):

| Ação | Controle | Teclado |
|---|---|---|
| Confirmar | A / ✕ | Enter |
| Voltar | B / ○ | Esc |
| Acao1 | X / □ | (do contexto) |
| Acao2 | Y / △ | (do contexto) |
| AbaAnt / AbaProx | LB / RB | — (Q já é fechar circuito; as abas seguem no clique) |
| PagAnt / PagProx | LT / RT (meio curso) | PgUp / PgDn |
| Menu | Start / Options | P na corrida |
| Vista | View / Share (Select) | Tab |

Todos os `*Keys()` passam a perguntar `Pad.Down(Pad.Ui.Voltar)` em vez de `kb.escapeKey`. A pilotagem (`GasLevel`, `TurboHeld`, `HalfPad`) não muda.

### 3.2 `UI/Foco.cs`: pilha de telas com foco preso

Cada tela que abre por cima registra a raiz e o botão de partida:

```csharp
public static class Foco
{
    public static void Abre(VisualElement tela, Focusable primeiro, System.Action voltar);
    public static void Fecha(VisualElement tela);     // devolve o foco ao que estava antes de abrir
    public static void Refaz(VisualElement tela, Focusable primeiro);   // a tela se redesenhou (Clear + criar de novo)
}
```

- A tela do topo prende o foco: um `FocusInEvent` em elemento fora dela devolve o foco para dentro.
- `NavigationCancelEvent` (B) e `Pad.Voltar` chamam o `voltar` da tela do topo. Assim cada tela diz uma vez o que o B faz, e o Esc do teclado passa pelo mesmo caminho.
- O foco guardado por tela usa o **nome** do elemento (`name`), não a referência: as telas se redesenham com `Clear()` (mapa da carreira, biblioteca, lobby, loja), e a referência morre. `Btn()` ganha o `name` a partir do texto (ou um id passado).
- Telas registradas: T1 a T22. O painel lateral (T4, T7, T11, T14) é a tela de base de cada modo.

### 3.3 Navegação por direção

O UI Toolkit move o foco com o `NavigationMoveEvent`. **Conferir no 6000.3** se ele escolhe pelo lugar na tela (navegação espacial) ou pela ordem da árvore. Se for pela ordem, `Foco` trata o `NavigationMoveEvent` na raiz e escolhe o focável visível mais próximo na direção (por `worldBound`, peso maior para o eixo pedido), com `PreventDefault`. Em grades (paleta, cores, garagem, loja, mapa), isso dá o comportamento esperado sem ordem manual.

Não focáveis de propósito: rótulos, `pickingMode = Ignore`, elementos com `display: None` ou `SetEnabled(false)` (o `Foco` pula esses também na escolha espacial).

### 3.4 Modo controle e foco visível

- `Pad.Ativo` liga a classe `pad` no `root` quando um controle é tocado; mexer o mouse tira. Com `pad`: cursor do sistema escondido (`Cursor.visible = false`), anel de foco ligado, barra de botões (3.5) visível.
- USS: uma regra única `.pad :focus` com anel `--destaque` de 2 px e leve escala, cobrindo `.btn`, `.tile`, `.chip`, `.pal-tab`, `.swatch`, `.start-opt`, pinos e cartões. Sliders e toggles: `.pad .unity-base-slider:focus`, `.pad .unity-toggle:focus`.
- Rolagem: `FocusInEvent` dentro de um `ScrollView` chama `ScrollTo(elemento)`. O analógico direito rola o `ScrollView` focado (`Pad.Olhar.y`).

### 3.5 Barra de botões e glifos

Faixa no pé da tela, só no modo controle: os botões que valem na tela do topo, com glifo e texto (`Ⓐ Escolher  Ⓑ Voltar  Ⓨ Garagem`). Cada `Foco.Abre` passa a lista. Glifos: Xbox (A B X Y) por padrão, PlayStation (✕ ○ □ △) quando `Pad.Ultimo is DualShockGamepad` (inclui DualSense). Ícones em `UiIcon` (novos: `pad-a`, `pad-b`… e as variantes PS).

A dica (`tooltip`) do elemento focado aparece na mesma faixa, à direita: as 46 dicas passam a valer com controle sem mexer em cada uma.

Textos com tecla: os botões com "(Esc)", "(Enter)", "(Q)", "(G)" passam a mostrar o glifo no modo controle. `KeyText`/`Controles.Nome` ganham um irmão `Pad.Nome(Pad.Ui)`.

### 3.6 Texto

Ordem de tentativa ao confirmar (A) num `TextField` no modo controle:

1. **Steam:** `SteamUtils.ShowFloatingGamepadTextInput` (teclado por cima, no Deck e no Big Picture) e, se falhar, `SteamUtils.ShowGamepadTextInput` com o callback `GamepadTextInputDismissed_t` e `SteamUtils.GetEnteredGamepadTextInput`. Conferir as assinaturas no Steamworks.NET do projeto.
2. **Sem Steam (ou recusou):** teclado na tela próprio (`UI/TecladoTela.cs`): grade de letras navegada pelo D-pad, A digita, X apaga, Y espaço, Start confirma, B cancela. Letras do idioma atual (acentos do pt/es/fr/de; no ja, só romaji e números, que bastam para nome e código).

Para diminuir o quanto se digita:
- Nome da pista: já sai um nome sugerido (o salvar pede nome hoje: passa a sugerir "Pista N").
- Nome do piloto e no online: o nome da Steam por padrão.
- Código da sala: 6 caracteres, teclado na tela só com letras e números do código.
- Chat: frases prontas (`gg`, `boa corrida`, `mais uma?`, `espera`) na fileira de cima do teclado.

### 3.7 Valores (sliders, − +, Jogador/Robô)

- Slider focado: ◀ ▶ muda um passo (o UI Toolkit já faz; conferir), LB/RB muda 10 passos.
- O `DropdownField` da partida rápida vira seletor `◀ pista ▶` (A abre a lista da biblioteca numa tela própria se houver muitas). Assim não depende do menu solto do UI Toolkit.

---

## 4. Construtor no controle

O construtor tem dois modos, trocados pelo View/Select (o Tab de hoje):

- **Painel:** o foco anda no painel lateral (T4), como em qualquer tela.
- **Mesa** (padrão ao entrar no construtor): cursor na mesa e foco preso na barra da paleta.

### 4.1 Cursor da mesa

`BuilderInput` ganha um cursor virtual (posição em células, `Vector2`) desenhado na mesa (o mesmo realce de `SetHoverCell`). O analógico esquerdo move o cursor (velocidade proporcional ao zoom, para atravessar a mesa de 120 células em ~2 s). Tudo que hoje usa `cam.MouseOnTable()` passa a usar `Ponto()`: o mouse no modo mouse, o cursor no modo controle. O raio de seleção (`Physics.Raycast`) sai do cursor projetado na tela (`Camera.WorldToScreenPoint`).

Fora da v1: "ímã" no cursor (puxar para a peça, pegador ou enfeite mais perto). Se mirar com o analógico ficar lento nos testes, ele volta.

Ao entrar no construtor no modo controle, começa no modo mesa.

### 4.2 Botões na mesa

| Botão | Faz | Hoje |
|---|---|---|
| Analógico esq. | move o cursor; segurando A, arrasta (largada, enfeite, pegador) | mouse |
| A | seleciona o que está no cursor (peça, enfeite, pegador); com enfeite armado, põe | clique |
| A segurado | arrasta o selecionado | arrastar |
| B | solta a seleção / desarma; sem nada, nada | Esc |
| X | apaga a selecionada; sem seleção, apaga a última | Del / ⌫ |
| Y | fechar circuito; durante a busca, cancelar | Q / Esc |
| D-pad ◀ ▶ | escolhe a peça na barra da paleta (foco) | — |
| D-pad ▲ | encaixa a peça escolhida na ponta | 1–0, clique no cartão |
| D-pad ▼ | desfazer | Ctrl+Z |
| LB / RB | grupo da paleta anterior / próximo | clique na aba |
| LT / RT | afastar / aproximar | roda |
| Analógico dir. | move a vista; na 3D, gira | botão direito/meio |
| L3 | frente / trás (ponta onde encaixa) | E |
| R3 | vista 3D | V |
| RB segurado + X | inverter curva / girar largada ou enfeite (do selecionado) | F / R |
| Start | menu do construtor: Salvar, Nova pista, Refazer, Enquadrar, Testar, Tela inicial, Opções | Ctrl+S, botões |
| View | painel ↔ mesa | Tab |

O menu do Start é uma tela pequena (`Foco.Abre`) com os botões que já existem no painel; não há lógica nova nele.

### 4.3 Enfeites e arquibancada

- Escolher na aba COSMÉTICOS (LB/RB até ela, ◀ ▶, A arma). O cursor mostra o fantasma (`ShowArmed(cell)`), A põe. Arquibancada: depois de pôr, segurar A e mover estica (o mesmo de `pressedHandle = 2`).
- Girar: RB + X (o R). Tirar: X.

---

## 5. Corrida no controle

### 5.1 Botões

| Botão | Grid | Correndo | Hoje |
|---|---|---|---|
| RT | acelera (larga o carro na contagem) | acelera | igual |
| A | recolocar (no grid: **não** aperta o botão focado) | recolocar | igual |
| X / RB | turbo | turbo | igual |
| D-pad ◀ ▶ | meia − / + | meia − / + | igual |
| D-pad ▲ | troca a câmera (a seguinte das 4) | troca a câmera | teclas 1–4 |
| D-pad ▼ | — | — | (livre; LT fica para a meia, 5.2) |
| Start | largar / avançar | **pausa** | Start larga; pausa só no P |
| View | etiquetas (F1) | etiquetas (F1) | F1 |
| B | volta ao painel/sai (como o Esc de cada modo) | — (na carreira e desafios, abre a pausa, como o Esc) | Esc |

Na pausa (T9 ganha mais botões): Continuar (foco), Voltar ao grid, Narração liga/desliga (F2), Câmera (abre o `camPop`), Minimapa: canto (4 cantos e escondido, no lugar de arrastar), Sair.

### 5.2 Meia aceleração no LT (em Opções)

Hoje a meia no controle é "RT parcial". A opção "LT = meia" faz o LT dar `HalfOf(k)` como a tecla S. Começa **desligada**, para não mudar a sensação de quem já joga. Na verdade é um caso do remapeamento (7.2): pôr a ação Meia no LT.

### 5.3 Foco durante a prova

`HalfFocusGuard` continua: na contagem e correndo, nada da tela fica com foco. No grid e no resultado, o foco vai para o botão principal (Largar, Próxima). Para A não apertar Largar sem querer no grid, o botão focado no grid é confirmado com Start, e A fica só no recolocar enquanto a fase é `Grid`.

### 5.4 Vários controles na mesma tela

- **Navegação:** qualquer controle navega as telas (o `InputSystemUIInputModule` já junta todos).
- **Escolha do carro por etapa (T13) e tela dividida:** cada cartão é de um humano, e cada humano tem o seu controle (`PadOf(KeySet(k))`). Esse foco não passa pelo UI Toolkit (ele só tem um foco): cada cartão tem um cursor próprio desenhado (classe `pick--cursor`), movido pelo D-pad daquele controle, A muda a opção, Start = pronto. Mesmo esquema no botão de câmera de cada quadro da tela dividida (D-pad ▲ daquele controle).
- Jogadores 5 a 8 (só controle, `Controles.Get` = `None`): já pilotam; passam a escolher carro do mesmo jeito.

---

## 6. Carreira, desafios, cenas e tutorial

| Tela | Controle |
|---|---|
| Mapa (T18) | ◀ ▶ / analógico: prova (`CareerStep`); LB/RB: região (`CareerRegion`); A: abre o cartão e, aberto, corre; B: fecha o cartão e, fechado, volta aos saves; Y: garagem |
| Garagem, loja (T19, T3) | grade com foco; A compra/sobe nível (com o "aperte de novo" que já existe); LB/RB troca a peça; B fecha |
| Resultado (T20) | A = próxima (`CareerNext`/`NextHeat`); B = mapa; X = repetir |
| Cenas (T21) | A avança (`CenaNext`), B fecha (`CenaClose`) |
| Desafios (T22) | LB/RB: Global ↔ Amigos e semana ↔ histórico; A corre o dia focado; B volta; modal do prêmio: A fecha |
| Tutorial (T23) | cada passo com mouse/tecla ganha o texto do controle (escolhido por `Pad.Ativo`) e condição que aceita os dois: mover a mesa = botão direito **ou** analógico direito (`tutPanT`); zoom = roda **ou** LT/RT (`tutZoomIn/Out`); V **ou** R3; peça 2 **ou** D-pad ▲; F **ou** RB+X; Delete **ou** X; Q **ou** Y; câmera 1–4 **ou** D-pad ▲; Enter **ou** A/Start. Textos novos pelo `L.T` e `idiomas.js`. |

---

## 7. Opções (T2)

- Seção **CONTROLE** nova: desenho do controle com o que cada botão faz na corrida e no construtor, botões da corrida trocáveis (7.2), vibração liga/desliga (7.1), sensibilidade do cursor da mesa.
- As teclas dos jogadores continuam só de teclado: no modo controle a seção fica visível, mas "capturar tecla" pede o teclado (texto avisa).
- `AllKeys` ganha a coluna do controle; a lista de atalhos mostra os dois.

### 7.1 Vibração

`Gamepad.SetMotorSpeeds` do controle do jogador: saída de pista (curta e forte), pouso duro do salto (`JumpHard`), batida, turbo (leve, contínua). `ResetHaptics` na pausa, no fim da bateria e ao sair do Play. Online: só no controle local. Opção em Opções, começa ligada.

### 7.2 Remapear o controle

Só as ações da **corrida** trocam de botão. A navegação das telas (A confirma, B volta, direcional/analógico movem, Start, View) e o construtor ficam fixos: são o padrão de qualquer jogo, e as telas e o tutorial dependem deles.

`Race/ControlePad.cs`, no molde do `Controles`:

```csharp
public static class ControlePad
{
    public enum Botao { Nenhum, A, B, X, Y, LB, RB, LT, RT, Cima, Baixo, Esquerda, Direita, L3, R3 }
    public enum Acao { Acelerar, Meia, Recolocar, Turbo, MeiaMenos, MeiaMais, Camera }
    public static Botao Get(Acao a);
    public static void Set(Acao a, Botao b);          // se o botão era de outra ação, as duas trocam
    public static bool Reservado(Botao b);            // Start e View (pausa e etiquetas)
    public static float Valor(Gamepad g, Acao a);     // gatilho: 0–1 analógico; botão: 0 ou 1
    public static bool Apertou(Gamepad g, Acao a);    // wasPressedThisFrame
    public static void Restaurar();
}
```

- Padrão = o de hoje: Acelerar RT, Meia Nenhum, Recolocar A, Turbo X (o RB continua como segundo botão do turbo só no padrão), Meia − ◀, Meia + ▶, Câmera ▲.
- Um mapa só para todos os controles (cada jogador tem o seu controle, mas o mesmo desenho). Salvo em `PlayerPrefs` `autorama.controle`, como `autorama.teclas`.
- Acelerar só aceita gatilho (RT ou LT), porque é analógico. As outras aceitam qualquer botão.
- `GasLevel`, `TurboHeld`, `HalfPad`, `PadPressed` e o `OnlineRace.cs:94-108` passam a perguntar ao `ControlePad` em vez de ler `rightTrigger`, `buttonSouth`, `buttonWest`, `dpad`.
- **Na tela de Opções:** uma linha por ação, com o glifo do botão. A no botão espera o próximo botão de **qualquer** controle (o primeiro `wasPressedThisFrame` entre os da lista `Botao`, gatilho acima de 0,5). B cancela a espera. Reservado: "Start é do jogo. Aperte outro botão." Um "Restaurar padrão" no fim.
- O A e o B que estão sendo usados para navegar também podem virar ação da corrida: na corrida não há foco (`HalfFocusGuard`), então não brigam.
- Os textos da corrida (`GasLabel`, `HalfTri`, barra de botões) mostram o glifo do botão escolhido.

---

## 8. Plano de implementação

Cada fase fecha sozinha e deixa o jogo melhor no controle.

| Fase | O quê | Arquivos | Tamanho |
|---|---|---|---|
| 1 | `Pad`, `Foco` (pilha, foco inicial, B), modo controle, anel de foco no USS, rolagem segue foco, cursor escondido | `UI/Pad.cs`, `UI/Foco.cs`, `BuilderPanel.Btn` (name), `Construtor.uss`, cada `Show*`/`Build*` das telas T1–T22 chama `Foco.Abre/Fecha` | M |
| 2 | Trocar os `escapeKey`/`enterKey` dos `*Keys()` por `Pad`; Start pausa; pausa com mais botões; câmera no D-pad ▲; F1 no View | `RaceController*.cs`, `Pause.cs`, `Tags.cs`, `Narra.cs` | P |
| 3 | Barra de botões com glifos, dica do foco, textos de tecla com glifo | `UI/PadBarra.cs`, `UiIcon`, ícones novos, `L` | P |
| 4 | Texto: Steam + teclado na tela, nomes sugeridos, frases do chat | `UI/TecladoTela.cs`, `Online/Steam/SteamBoot.cs` (callback), campos | M |
| 5 | Construtor: cursor da mesa, botões, menu do Start, câmera no analógico | `BuilderInput.cs`, `TopDownCamera.cs`, `BuilderPanel.cs` | G |
| 6 | Vários controles: escolha do carro e câmera da tela dividida por controle | `CarPick.cs`, `Split.cs` | M |
| 7 | Remapear o controle (`ControlePad`, tela em Opções, LT = meia), vibração, `AllKeys` com a coluna do controle | `Race/ControlePad.cs`, `RaceController.cs` (`BuildKeysUI`, `GasLevel`, `TurboHeld`, `HalfPad`), `OnlineRace.cs` | M |
| 7b | Tutorial com o controle | `Tutorial.cs` | P |
| 8 | Guia (seção nova "Controle", com os mapas acima e os números do teste) e traduções | `docs/GUIA-UNITY.md`, `Resources/Idiomas/*.txt` | P |

---

## 9. Testes

- **Controle de mentira por `script eval`** no Play: `var g = InputSystem.AddDevice<Gamepad>();` e `InputSystem.QueueStateEvent(g, new GamepadState().WithButton(GamepadButton.South));` (namespace `UnityEngine.InputSystem.LowLevel`), depois `EditorApplication.Step()` com o Play pausado (o Editor em segundo plano não avança quadros, ver "Como testar"). No fim, `InputSystem.RemoveDevice(g)`.
- **`Editor/PadTeste.cs`** (novo), para cada tela T1–T22:
  1. abre a tela; confere que há um elemento focado e que ele está dentro da tela;
  2. a partir dele, percorre o grafo de navegação (4 direções) e confere que **todo** botão visível e ativo da tela é alcançável e que nenhum passo sai da tela;
  3. B fecha e devolve o foco a quem abriu.
  O passo 2 é o que garante o "100%": botão que não se alcança vira erro com o nome.
- **Construtor:** script que monta a oval só com D-pad ▲ e ◀ ▶, fecha com Y e salva pelo Start; confere a identidade `a34f4cb9`. Outro arrasta a largada com o cursor e confere `builder.Origin.pos`.
- **Remapear:** com o controle de mentira, pôr Turbo no Y, conferir que o X ficou com o que era do Y (troca), que `TurboHeld` responde ao Y e não ao X, que Start é recusado, e Restaurar. Com o padrão, conferir que `GasLevel`/`TurboHeld` dão o mesmo de antes (física bit a bit igual).
- **Teclado na tela:** digitar o nome da pista sem a Steam, só com o direcional e A, e salvar.
- **Manual:** um controle Xbox e um DualSense (glifos), Steam Deck (teclado da Steam e Steam Input), 2 controles na tela dividida e na escolha do carro.
- Testes que salvam pista ou mexem no save mexem nos arquivos reais: backup antes.

---

## 10. Decisões tomadas (28/11/2026)

1. **A no grid:** só recolocar. Start larga e, correndo, pausa (5.1, 5.3).
2. **LT = meia:** opção em Opções, começa desligada (5.2, 7.2).
3. **Construtor:** começa no modo mesa; View vai para o painel (4).
4. **Entram na v1:** remapear o controle (7.2), teclado na tela próprio (3.6) e vibração (7.1).
5. **Fora da v1:** ímã no cursor da mesa (4.1).

Ainda a conferir no código: se a navegação do UI Toolkit no 6000.3 é por posição na tela ou pela ordem da árvore (3.3), se o slider focado já anda com ◀ ▶ (3.7) e as assinaturas do teclado da Steam no Steamworks.NET do projeto (3.6).
