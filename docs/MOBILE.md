# Versão mobile (branch `mobile`)

Celular **em pé** (retrato), um jogador só e sem nada online na primeira versão: construtor, corrida livre, campeonato, carreira e tutorial.
O código é o mesmo do PC. O que muda passa por `Plataforma.Mobile` (`Core/Plataforma.cs`), e o PC fica igual.

## 1. O que muda no modo celular

| Assunto | No celular | Onde |
|---|---|---|
| Steam | não liga (`OnlineBoot` sai antes; `SteamBoot.Ready` fica falso, e tudo que olha `Available` some sozinho) | `RaceController.Online.cs` |
| Online e partida rápida | só pelo servidor Node (`wss://autorama-servidor.onrender.com`, Render grátis de teste); sem Steam e sem jogador 2 | `RaceController.Online.cs`, `OnlineClient.ProductionServer` |
| Desafios semanais | pelo servidor: conta anônima, hora, placares, fantasmas e prêmio, sem a aba Amigos (seção 111 do guia) | `DesafioServidor`, `DesafioBoard` |
| Login | Play Games no Android: conta do servidor presa ao jogador e nome do Google (seção 113 do guia); precisa do plugin, `PLAY_GAMES` e das variáveis do Google no Render | `PlayGamesLogin`, `DesafioServidor.EntrarGoogle`, `servidor/desafios.js` |
| Multijogador local | 1 humano: o cartão de piloto não vira "gente" além do 1º; tela dividida desligada | `RaceController`, `Champ`, `Split` |
| Tela | retrato; o painel lateral vira uma gaveta embaixo (`.mobile .side`); a câmera enquadra a pista na parte de cima | `Construtor.uss`, `BuilderPanel.ApplyMobile`, `TopDownCamera.Frame` |
| Escala da UI | `PanelSettings` em retrato: referência 430 de largura, casando a largura | `BuilderPanel.ApplyMobile` |
| Gatilho | a barra ACELERAR é analógica no toque: a posição do dedo na largura é o gatilho (esquerda 0, direita 100%), sem o marcador da meia; na carreira, sem meia e ajuste fino, é 0 ou 100% | `RaceController` (`uiGas`) |
| Construtor | toque = clique esquerdo (`Pointer`); dois dedos movem e dão zoom na mesa; na 3D, girar os dedos gira a vista e arrastar os dois para cima ou para baixo inclina (guia 110.3) | `BuilderInput`, `TopDownCamera` |
| Teclas | F1, F2, P, Q, Ctrl+Z viram botões na tela | painel e HUD |

Para testar no Editor sem celular: `PlayerPrefs` `autorama.mobile = 1` (ou o Device Simulator: `Plataforma` lê `UnityEngine.Device.Application.isMobilePlatform`, a única que o simulador troca; a `UnityEngine.Application` continua dizendo PC).

## 2. Fases

1. **Base (feita nesta branch):** `Plataforma.Mobile`, Steam e online desligados, um jogador, layout em retrato, gatilho analógico por toque, toque no construtor, build Android (IL2CPP, ARM64, retrato).
2. **Corrida no toque:** calibrar a curva do gatilho (zona morta, sensibilidade), botões grandes de turbo, recolocar e pausa, vibração na saída de pista. Testar a carreira inteira no toque e ver se a IA está justa.
3. **Construtor no toque:** paleta de peças numa faixa rolável acima da gaveta, toque longo gira/apaga, pegadores maiores, desfazer/refazer na tela.
4. **Telas uma a uma** (estudo em `docs/estudo-ui-mobile.html`; 1ª leva de posições feita, seção 110.1 do guia): menu inicial, carreira (mapa, cartão, resultado), loja, ajuste do carro, campeonato, opções (sem a lista de teclas), cenas do enredo. Área segura (notch) e alvos de 44 px.
5. **Desempenho:** perfil de qualidade "Celular" (sombras curtas, sem MSAA alto, torcida e enfeites com LOD, 60 fps com opção de 30), texturas ASTC, medir num aparelho médio (oval, 8 carros, carreira).
6. **Loja:** ícones, nome do pacote, privacidade, Play Console (teste interno) e depois iOS (precisa de Mac; a Steam já fica fora do build do iOS com `#if !UNITY_IOS`, seção 112 do guia).

## 3. Online por rede local (LAN)

Dá, e é o caminho mais curto para ter online de novo, porque o jogo já tem o transporte separado (`IOnlineTransport`) e o servidor de salas é Node:

- **Opção A, servidor no celular do host:** portar a lógica de `servidor/` para C# dentro do jogo (um `HostLocal` que escuta TCP/WebSocket na rede Wi-Fi). Os outros acham o host por **broadcast UDP** na rede ("Autorama, sala X, porta Y"). Sem internet, sem conta.
- **Opção B, host direto:** o host roda a física (já roda: o host decide no online) e manda os snapshots binários (protocolo 4) por UDP; os outros só mandam o gatilho. Menos código que portar o servidor inteiro.
- Precisa: permissão de rede local no iOS (`NSLocalNetworkUsageDescription`), Wi-Fi com multicast liberado (rede de hotel/empresa costuma bloquear) e um campo "IP do host" como plano B.
- Recomendação: **B** primeiro (sala local de 2 a 4, corrida livre e campeonato), depois juntar com o online de internet.

## 4. Online sem depender da Steam: o mapa

O que a Steam faz hoje e o que entra no lugar:

| Função hoje (Steam) | Substituto | Peso |
|---|---|---|
| Conta e nome (`SteamBoot.MyId`, `PersonaName`) | Login próprio: conta anônima por aparelho + vínculo com Google Play Games / Game Center (ou Unity Authentication) | médio |
| Lobby e sala (`SteamLobbyClient`, `SteamBackend`) | O servidor Node de `servidor/` (já é a outra implementação de `ILobbyBackend`), hospedado na nuvem com TLS (`wss://`) | pequeno (já existe) |
| Transporte P2P (`SteamTransport`) | WebSocket pelo servidor (já existe, `OnlineClient`); depois, se a latência pedir, UDP com relay | pequeno → médio |
| Partida rápida (lobby `mm`, `MatchSeed`) | Fila no servidor Node (protocolo 5 a 8 já faz) | pequeno |
| Elo (`EloBoard`, placar `elo`) | Calculado **no servidor** (hoje cada um grava o seu, assinado: no servidor deixa de precisar confiar no cliente) + tabela no banco | médio |
| Nota das pistas (`TrackRatings`) | Tabela `nota(pista, jogador, nota)` no servidor | pequeno |
| Desafios: placares, fantasmas na Steam Cloud, conferência (`DesafioBoard`) | **Feito** (seção 111): placar, fantasma e geral no servidor, com Postgres; o pacote da semana continua no GitHub Pages. A volta é conferida como na Steam (assinatura, volta mínima, fantasma); refazer a volta com o `RaceSim` no servidor fica para depois | grande |
| Hora oficial (`SteamUtils.GetServerRealTime` em `Desafios.Agora`) | **Feito:** `GET /api/hora` | pequeno |
| Amigos (aba Amigos, convites) | Lista de amigos própria (código de amigo) ou a da Play Games / Game Center | médio |
| Moedas e carteira (`carteira.json` local) | Continuam locais no offline; se houver compra com dinheiro, saldo no servidor | depende da monetização |

Infra mínima: 1 servidor Node (ou .NET) + Postgres/SQLite + armazenamento de arquivos (fantasmas), atrás de HTTPS. Uma interface `IPlataforma` (conta, placar, nuvem, hora) com duas implementações, `PlataformaSteam` (PC) e `PlataformaServidor` (celular, e PC sem Steam), troca tudo sem mexer nas telas.

Ordem: `IPlataforma` → conta anônima + hora → lobby/corrida pelo Node na nuvem → Elo e notas → desafios → amigos.
