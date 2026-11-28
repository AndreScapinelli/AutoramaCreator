# Spec técnica: consertar a tela dividida (corrida livre e campeonato offline)

Código: `Race/RaceController.Split.cs`, com pedaços em `RaceController.cs` (`PlaceCars`, `ApplyCameraSettings`, `ChaseCar`), `RaceController.Champ.cs` (`DrawPadHeads`), `RaceController.Wet.cs` e `View/TopDownCamera.cs`. Guia: seção 15.7.2. O próprio guia registra: "Ainda não foi visto rodando".

## 1. Problemas encontrados

### P1. O quadro 0 treme e dá saltos (o mais visível)
Em cada quadro, `PlaceCars` (`RaceController.cs:555`) faz `cam.SetThirdPersonCar(ChaseCar())` e, logo depois, `UpdateSplit` faz `cam.SetThirdPersonCar(splitCar[0])`. `ChaseCar()` devolve `set.cameraTarget` se ele for humano, que nem sempre é o humano do trilho mais baixo (`splitCar[0]`). Quando os dois diferem, `SetThirdPersonCar` (`TopDownCamera.cs:133`) vê o índice trocar e zera `chaseReady`/`fpReady` **duas vezes por quadro**: a câmera de cima nunca suaviza, recomeça do zero a cada frame (salto e tremida).
No campeonato isso é quase certo, porque o rodízio muda o trilho de cada humano e `cameraTarget` fica fixo.

### P2. `ApplyCameraSettings` atropela o modo do quadro 0
`ApplyCameraSettings` chama `cam.SetRaceViewMode(<modo geral>)` na câmera principal, que também é o quadro 0. No frame seguinte, `UpdateSplit` volta para o modo do quadro. `SetRaceViewMode` zera todo o estado (`tvSpot`, `followReady`, `chaseReady`, `fpReady`), então cada chamada é um corte seco no quadro 0. Ela roda no `LayoutSplit`, no `LayoutForCars`, ao trocar a divisão e **em cada passo do slider de distância** (o quadro 0 pisca enquanto arrasta).

### P3. Distância das Opções não vale nos quadros 1 a 3
As cópias saem de `Instantiate`, e os campos privados não serializados da `TopDownCamera` voltam ao valor inicial (`distanceScale = 1`, `Tilted = false`). `ApplyCameraSettings` só chama `SetDistanceScale` em `cam`. Resultado: o slider muda só o quadro 0.

### P4. Bateria nova no campeonato deixa os painéis e botões errados
`UpdateSplit` só refaz o layout (`LayoutSplit`) quando muda o **número** de humanos ou de quadros. No campeonato, a próxima bateria costuma ter o mesmo número de humanos em outros trilhos. `DrawPadHeads` (`Champ.cs:1031`) liga os painéis novos, mas sem `SplitDirty()`:
- o painel do humano que mudou de trilho aparece com `display: Flex`, mas sem `position: absolute`, dentro do `.pads--split` de tela cheia, e fica no canto de cima;
- o painel do trilho antigo, se ainda for de alguém, fica posicionado no quadro antigo;
- os botões de câmera de cada quadro ficam com a cor do trilho anterior.

### P5. O jogador troca de quadro a cada bateria
`splitCar` é preenchido em ordem de trilho (`k` de 0 a N). Com o rodízio, quem estava em cima vai para baixo na bateria seguinte, e a escolha de câmera (`set.paneCam[i]`, guardada por quadro) fica com o outro jogador. Na prática, os jogadores precisam procurar o próprio carro a cada bateria.

### P6. Os quadros da esquerda ficam atrás do painel lateral
O painel do jogador ganha `margin-left = SideWidth + 12` (`Split.cs:77`), mas o `Camera.rect` dos quadros da esquerda começa em x = 0, e a faixa livre (`SetSafeArea`) usa 0,04 nas laterais. Com o painel lateral aberto (Tab), o centro da vista do quadro esquerdo fica coberto, e o carro seguido pode ficar debaixo dele.

### P7. Chuva só em volta do quadro 0
`WetTick` (`Wet.cs:88`) posiciona a caixa de chuva no ponto da mesa olhado por `cam`. Nos outros quadros, a chuva só aparece se o carro estiver perto do jogador 1.

### P8. Etiquetas recalculadas 4 vezes por frame (custo)
`TopDownCamera.Moved` é estático e dispara no `LateUpdate` de cada câmera, e `PlaceTags` refaz as 4 × 8 etiquetas a cada disparo. O resultado final fica certo (vale o do último disparo), mas o trabalho é 4×.

## 2. Correção

### C1. Um só dono das câmeras na tela dividida (P1, P2)
- Em `PlaceCars`, só configure `cam` (`SetThirdPersonCar`, `SetRaceTargets`, `SetFollowCars`) quando a tela **não** estiver dividida (`!SplitOn`). Na divisão, quem manda é o `UpdateSplit`.
- Em `ApplyCameraSettings`, com `SplitOn`, não chame `cam.SetRaceViewMode` nem `cam.SetThirdPersonCar`. Aplique só a distância (C2) e o texto dos menus.
- No `LayoutSplit(0, 0)` (a divisão termina), continue chamando `ApplyCameraSettings` para devolver o modo geral à câmera principal. Mantenha a ordem: primeiro `splitPanes = 0`, depois `ApplyCameraSettings`; isso já acontece.
- `SetRaceViewMode` só quando o modo muda de verdade (o `UpdateSplit` já compara `c.RaceMode != want`).

### C2. Distância em todas as câmeras (P3)
Em `ApplyCameraSettings`: `for (int i = 0; i < CamCount; i++) PaneCam(i).SetDistanceScale(set.cameraDistance / 100f);`. Em `LayoutSplit`, ao ligar uma cópia, chame também `SetDistanceScale` e `SetTilted(cam.Tilted)` nela (o `SetTrackFrame` já é chamado).

### C3. Quadro fixo por jogador (P4, P5)
- Troque o "carro por quadro" por "piloto por quadro". Monte a lista de humanos em ordem estável: na corrida livre, a ordem dos `PilotSlot`; no campeonato, a ordem dos pilotos humanos no `Champ` (índice do piloto, não do trilho). `splitCar[i]` = trilho atual do i-ésimo humano nesta bateria.
- Guarde a câmera por jogador e não por quadro: `set.paneCam[i]` passa a valer para o i-ésimo humano da lista estável. O formato não muda (continua `int[4]`), só o significado; não precisa migrar.
- `UpdateSplit`: compare o conteúdo de `splitCar` com o do último layout (`splitCarLaid[4]`), além de `n` e `panes`. Se mudou, rode `LayoutSplit`.
- Em `DrawPadHeads`, chame `SplitDirty()` no fim, para a bateria nova refazer o layout mesmo se a comparação acima falhar (por exemplo, a mesma lista de trilhos com outros pilotos).

### C4. Quadros respeitam o painel lateral (P6)
- No `UpdateSplit` (ou num `SplitRects()` chamado também quando o painel lateral abre e fecha), calcule o `x0` = `panel.SideWidth / larguraDoPainelUI` e encolha os rects da coluna esquerda para começar em `x0`: `Split2` vira `(x0, y, 1 − x0, h)`; na grade 2×2, a coluna esquerda vai de `x0` a `x0 + (1 − x0)/2` e a direita dali até 1.
- Com os rects já deslocados, tire o `marginLeft = SideWidth + 12` do painel do jogador (vira só `12`) e use `r.xMin` real em `left`.
- Refaça o layout quando `SideWidth` mudar (guarde o último valor e compare no `UpdateSplit`).
- Nota: a área à esquerda de `x0` fica sem câmera. Ponha `cam.Cam.backgroundColor`/um fundo atrás do painel lateral, ou deixe a câmera principal desenhar a tela toda por baixo, com prioridade menor (`depth`). A opção mais simples: uma câmera fundo só com cor sólida.

### C5. Chuva em cada quadro (P7)
Opção simples: com `SplitOn`, a caixa da chuva cobre a pista inteira (`trackFrameRect`, com `sh.scale` do tamanho da mesa e `rateOverTime` proporcional à área). Opção melhor: um `ParticleSystem` por câmera de quadro, posicionado pela própria câmera (cópia do `rain` criada junto em `LayoutSplit`). Recomendo a simples primeiro; meça o custo.

### C6. Etiquetas uma vez por frame (P8)
Em `PlaceTags`, saia cedo se `Time.frameCount` já foi tratado **e** a câmera que disparou não é a última ativa. O jeito mais simples é o `Moved` mandar a câmera (`Action<TopDownCamera>`) e `PlaceTags` só agir quando ela for a de maior `PaneCam` índice ativo. Ou: mover `PlaceTags` para um `LateUpdate` com `[DefaultExecutionOrder]` maior que o da `TopDownCamera`.

## 3. Testes

Por `script eval` / Play, com backup do `campeonatos.json` e do `rascunho.json` (o Play grava dados reais):

1. **P1:** 2 humanos nos trilhos 1 e 2, `set.cameraTarget = 1`, Perseguição. Durante 120 frames, registre `chaseReady` (por reflexão) da câmera principal: tem que ficar `true` depois do primeiro frame. Hoje ele é zerado em todo frame.
2. **P2:** com a divisão ligada, mova o slider de distância 10 vezes: `cam.RaceMode` não pode passar pelo modo geral (registre em cada frame).
3. **P3:** distância 160 % → `distanceScale` das 4 câmeras = 1,6.
4. **P4/P5:** campeonato com 2 humanos e 2 robôs, 4 trilhos, rodízio. Em cada bateria: o piloto A está sempre no quadro 0, o painel dele tem `position = Absolute` e fica dentro do rect do quadro 0, e a cor do botão do quadro é a do trilho dele naquela bateria.
5. **P6:** painel lateral aberto: `cam.Cam.rect.xMin ≈ SideWidth / largura`; fechado: 0. O carro seguido fica dentro do rect visível.
6. **P7:** pista molhada, 2 quadros, carros em lados opostos da mesa: partículas visíveis nos dois (`capture game_view`).
7. **Regressão:** 1 humano (sem divisão) igual a antes; 3 humanos com a TV no 4º quadro; 5 humanos numa pista de 6 sem divisão; desligar a divisão no meio da corrida devolve o modo e o alvo gerais; voltar ao menu (`ShowMenu(true)`) deixa `splitPanes = 0` e 1 câmera ativa.

Depois: atualizar a seção 15.7.2 do guia (quadro por jogador, quadros deslocados pelo painel lateral, distância em todas as câmeras, números dos testes) e tirar o "Ainda não foi visto rodando".

## 4. Ordem sugerida
C1 + C2 (curtos, tiram a tremida) → C3 (campeonato) → C4 → C6 → C5.
