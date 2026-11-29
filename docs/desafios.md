# Desafios semanais: spec de design

Situação: implementado (seção 107 do `GUIA-UNITY.md`).

## 1. O que é

Toda semana há um desafio com **7 pistas, uma por dia**. A pista de cada dia abre à meia-noite UTC e fica aberta até a semana acabar. Em cada pista, o jogador corre sozinho contra o **fantasma do 1º colocado daquela pista**, ou de quem ele escolher, e tenta fazer a **melhor volta**.

São dois placares, ambos com as abas **Global** e **Amigos**:

- **Placar de cada pista:** a melhor volta de cada piloto naquela pista.
- **Placar geral da semana:** a **média das melhores voltas** de cada piloto nas 7 pistas, mostrando também o tempo dele em cada pista.

Quem fica no top 10 do placar geral ganha moedas quando a semana fecha. Há também um histórico com o campeão de cada semana.

A semana começa na segunda-feira às 00:00 UTC. Só funciona com a Steam (`SteamBoot.Ready`). Fica liberado desde o início, sem depender do tutorial nem da carreira. As peças ainda fechadas na carreira podem aparecer nas pistas do desafio: correr é sempre livre.

## 2. Regras

### 2.1 Os dias

| Dia | Seg | Ter | Qua | Qui | Sex | Sáb | Dom |
|---|---|---|---|---|---|---|---|
| Pista | 1 | 2 | 3 | 4 | 5 | 6 | 7 |
| Abre (UTC) | seg 00:00 | ter 00:00 | qua 00:00 | qui 00:00 | sex 00:00 | sáb 00:00 | dom 00:00 |

- Todas as pistas fecham juntas, na segunda-feira seguinte às 00:00 UTC. Quem perde um dia ainda pode correr aquela pista até o fim da semana. Por isso a pista 7 fica só 24 h aberta, e a 1, a semana inteira.
- Pista que ainda não abriu aparece com um cadeado e a contagem: "abre em 14h 20min".

### 2.2 A corrida (em cada pista)

- **Baterias:** cada pista tem 3 baterias grátis por semana; cada uma a mais custa 500 moedas. Uma bateria tem 5 voltas e vale a melhor volta dela. O número de voltas vem de cada semana do pacote publicado (`voltas`), então muda sem atualizar o jogo; a página do GitHub mostra as regras da semana. A volta da largada (saída parada) não conta: quando ela fecha, aparece "VALENDO!" e começam as 5 voltas. A volta com saída de pista é cancelada: não conta entre as 5, e o contador só anda nas voltas que valem. Os tempos aparecem com milésimos (5,473 s), para não empatar. Na corrida, a barra lista o tempo de cada volta, com a melhor em verde e a perdida em vermelho ("perdida · saída de pista"), e o cabeçalho mostra "volta 3 de 5" contando só as que valem. Esc no meio encerra a bateria, que conta como usada.
- **Treino:** livre e sem limite, com fantasma, mas não vai para o placar.

- **Corrida:** 1 humano contra o fantasma, sem IA. O jogador dá quantas voltas quiser.
- **Volta válida:** a mesma regra do recorde. Sair da pista não anula a volta, só custa tempo.
- **Pontuação:** a melhor volta; ganha o menor tempo.
- **Só pistas de 2 carros.**
- **Base igual para todos:** a velocidade e a aderência da partida rápida (`MM_RULES`): `vmax 17`, `grip 43` e `ramp 0.5`. Os ajustes da aba Corrida são ignorados; esses números ficam fixos em `Desafios.Base`.
- **Turbo desligado:** volta com turbo não valeria como tempo, então no desafio ele fica desligado e o tipo de turbo do ajuste não faz diferença.
- **Ajuste do carro livre, por pista:** motor, pneu, bolha e chassi. Cada pista pode ter um carro diferente. O fantasma corre com o carro de quem o gravou, e os níveis da garagem da carreira não contam.
- **Trilho:** cada pista diz em que trilho todos largam (`"trilho": 1` ou `2`; sem o campo, vale o 1).
- **Troca de faixa:** com um número ímpar de cruzamentos, as voltas se alternam entre os trilhos. Como todos largam no mesmo trilho, todos têm as mesmas voltas possíveis. Com um número par de cruzamentos, ou nenhum, o carro fica sempre no trilho da largada.

### 2.3 O placar geral

- **Pontuação:** a média das melhores voltas nas pistas que o piloto correu, em milissegundos. Menor é melhor.
- **Quem correu mais pistas fica na frente.** A ordem é primeiro pelo número de pistas corridas (mais é melhor) e depois pela média (menor é melhor). Assim, quem fez as 7 sempre fica à frente de quem fez 6, e ninguém ganha a semana correndo só a pista mais curta.
  - Isso vai num número só do placar da Steam: `pontos = (7 − pistas) × 10.000.000 + média em ms`, com ordem crescente. Uma média nunca chega a 10.000.000 ms (2,7 h).
  - Exemplo: 7 pistas com média 12,431 s dá `12431`; 6 pistas com média 11,000 s dá `10011000`.
- Durante a semana, o número máximo de pistas é o número de pistas já abertas. Na quarta-feira, quem correu as 3 abertas está "completo".
- A média só muda quando o piloto melhora um tempo ou corre uma pista nova. O jogo recalcula e envia o placar geral sozinho.

## 3. Rede (Steam, sem servidor nosso)

Cada semana tem 8 placares na Steam: um por pista e o geral.

| Placar | Nome | Pontuação | Detalhes (ints) |
|---|---|---|---|
| Pista | `desafio-<semana>-<dia>-<identidade>`, por exemplo `desafio-2026W49-3-a34f4cb9` | melhor volta em ms, crescente, `KeepBest` | versão, ajuste do carro, trilho em que a volta começou, hash do fantasma, assinatura |
| Geral | `desafio-<semana>-geral` | `pontos` da seção 2.3, crescente, `ForceUpdate` | versão, número de pistas, os 7 tempos (0 = não correu), assinatura |

- **Fantasma:** o `GhostFile` em JSON, comprimido com GZip, vai para a Remote Storage (`desafio-<semana>-<dia>.json`), é compartilhado com `FileShare` e fica ligado à entrada do placar da pista com `AttachLeaderboardUGC`. Ele só é enviado quando o tempo melhora.
- **Leitura:**
  - Global: `Global, 1, 10` e `GlobalAroundUser, 0, 0`.
  - Amigos: `Friends`.
  - No placar geral, os 7 tempos de cada piloto vêm nos detalhes da própria entrada, sem precisar de mais pedidos.
- **Cache:** os fantasmas baixados ficam em `desafios/<semana>/<dia>/<steamid>.json`.
- **Recordes locais:** ficam no `GhostStore`, com identidade `desafio|<semana>|<dia>|<identidade>`. É deles que sai o placar geral do próprio jogador.
- **Pedidos à Steam:** um de cada vez, numa fila, como no `EloBoard` e no `TrackRatings`. Os nomes dos placares já encontrados ficam guardados, para não procurar de novo.
- **Remote Storage:** cada fantasma de volta tem poucas dezenas de KB, o que dá 7 por semana. Os arquivos com mais de 8 semanas são apagados.

## 4. Aba Desafios

É uma opção nova no menu inicial ("Desafio da semana") e um modo novo do painel. O código fica em `Race/RaceController.Desafio.cs`.

```
DESAFIO DA SEMANA · 2026-W49                       termina em 3d 14h
[ Geral ] [ Seg ✓ ] [ Ter ✓ ] [ Qua ● ] [ Qui 🔒 ] [ Sex 🔒 ] [ Sáb 🔒 ] [ Dom 🔒 ]
```

As abas dos dias têm três estados:

- ✓: o jogador já tem tempo naquela pista;
- ●: é a pista de hoje;
- 🔒: ainda não abriu.

### 4.1 Aba Geral

```
GERAL                                          [ Global ]  [ Amigos ]
Seu lugar: 37º de 1.204 · média 12,431 · 3 de 3 pistas

 #  Piloto        Média    Seg     Ter     Qua     Qui  Sex  Sáb  Dom
 1  Fulano       11,902  10,511  13,020  12,175    —    —    —    —
 2  Ciclano      11,955  10,600  12,988  12,277    —    —    —    —
 ...
10  Beltrano     12,210  10,812  13,330  12,488    —    —    —    —
────────────────────────────────────────────────────────────────────
37  Você         12,431  10,955  13,402  12,936    —    —    —    —
```

- As colunas são **posição · nome · média · o tempo em cada uma das 7 pistas**. "—" quer dizer que o piloto ainda não correu aquela pista.
- O melhor tempo de cada coluna, entre as linhas mostradas, fica destacado. Assim dá para ver onde cada um ganha e onde perde.
- Quem correu menos pistas que as já abertas tem a média em cinza, com a contagem ao lado ("11,000 · 2 de 3").
- Clicar no tempo de uma pista abre a aba daquela pista, com essa linha selecionada.
- Na Global e na Amigos, a sua linha aparece igual à da seção 4.2.

### 4.2 Aba de cada pista

```
QUA · "Serpente do Vale" · por Equipe Autorama · largada no trilho 1
Seu melhor: 12,936 · 58º de 980                [ Global ]  [ Amigos ]
 1  Fulano        12,175   [correr contra]
 2  Ciclano       12,277   [correr contra]
 ...
58  Você          12,936
[ CORRER CONTRA O 1º ]     ajuste do carro: [motor] [pneu] [bolha] [chassi]
```

- **Global:** o top 10 da pista, mais a sua linha embaixo, destacada, com a posição de verdade. Se você estiver no top 10, a sua linha fica destacada ali mesmo e não se repete.
- **Amigos:** todos os seus amigos da Steam que correram a pista, mais você, com rolagem. Ao lado do nome aparece pequena a posição global ("global 212º"). Se ninguém correu, aparece "Nenhum amigo correu esta pista ainda".
- **Correr contra:** dá para correr contra qualquer linha. Quem não tem fantasma anexado fica com o botão apagado, e o botão grande corre contra o 1º válido.
- O ajuste do carro de cada piloto aparece numa dica ao passar o mouse.
- O ajuste do carro do jogador é guardado por pista da semana.

### 4.3 Comum aos placares

- O nome vem de `SteamFriends.GetFriendPersonaName`. Enquanto não chega, aparece "…", e a linha se atualiza com o `PersonaStateChange_t`.
- O tempo aparece como `ss,mmm`, ou `m:ss,mmm` acima de 1 minuto.
- Entrada que não passa na conferência (seção 6) sai da lista, e as posições são renumeradas.
- O placar se atualiza ao abrir a aba e depois de cada envio, com pelo menos 30 s entre uma atualização e outra para a mesma aba.

### 4.4 Histórico global

O botão **Histórico** mostra as semanas já fechadas, da mais nova para a mais antiga:

```
HISTÓRICO
Semana     Campeão       Média    Pilotos   Pistas
2026-W48   Fulano       13,210    1.388     Oito da Serra, Serpente…, …
2026-W47   Ciclano      11,877      954     …
MAIS VITÓRIAS
 1  Fulano     4
 2  Ciclano    2
```

- O campeão é o 1º válido do placar geral, e o total de pilotos vem de `GetLeaderboardEntryCount`.
- Clicar numa semana abre o placar geral final dela, igual ao da seção 4.1, com os 7 tempos e o prêmio de cada posição, e o campeão de cada pista. É só para ver.
- Semana fechada não muda mais. O resultado fica guardado em `desafios/historico.json`, e depois só as semanas novas são buscadas, no máximo 5 por abertura.
- **Mais vitórias** soma os títulos de cada piloto, contando pelo steamid.

### 4.5 Prêmio: top 10 do placar geral

Quando a semana fecha, os **10 primeiros válidos do placar geral** ganham moedas:

| Posição | 1º | 2º | 3º | 4º | 5º | 6º | 7º | 8º | 9º | 10º |
|---|---|---|---|---|---|---|---|---|---|---|
| Moedas | 5000 | 3500 | 2500 | 2000 | 1800 | 1600 | 1400 | 1200 | 1000 | 800 |

- Os valores ficam em `Desafios.Premio`. Para comparar, o online paga no máximo 3000 por dia.
- Quem paga é o jogo do próprio jogador. Ao abrir o jogo com a Steam, ele confere as semanas fechadas que ainda não pagou, até 8 semanas para trás: baixa o `Global, 1, 20` do geral, tira as entradas inválidas e paga pela posição do jogador nessa lista.
- As semanas conferidas ficam em `carteira.json` (`desafiosPagos`), com ou sem prêmio, para que nenhuma semana seja paga duas vezes nem baixada de novo.
- Uma janela avisa: "Desafio 2026-W49: você terminou em 3º · +2500 moedas". O prêmio não conta no limite diário de moedas.
- No placar geral da semana em andamento, as linhas do top 10 mostram o prêmio que valeriam se a semana fechasse agora.

## 5. Calendário

As pistas chegam aos jogadores **sem atualizar o jogo**: num arquivo estático publicado na internet e assinado (seção 5.3). O calendário liga cada semana às 7 pistas dela:

```json
{
  "versao": 1,
  "semanas": [
    { "semana": "2026-W49", "pistas": [
      { "pista": "oito-da-serra" },
      { "pista": "reta-do-porto", "trilho": 2 },
      { "pista": "serpente-do-vale" },
      { "pista": "parafuso-azul" },
      { "pista": "funil-do-clube" },
      { "pista": "salto-triplo" },
      { "pista": "grande-oval" }
    ]}
  ]
}
```

- No projeto, as pistas ficam em `Resources/Desafios/pistas/<id>.json` e o calendário em `Resources/Desafios/calendario.json`. As pistas estão no formato normal do `TrackSave`, sempre com 2 faixas, e o nome de quem fez vai em `autor`. Isso é a fonte do que é publicado, e o que vai dentro do jogo serve de reserva.
- A semana é a semana ISO da hora dos servidores da Steam (`SteamUtils.GetServerRealTime`), igual para todos. Mudar o relógio do PC não abre pista antes da hora.
- **Rodízio:** se uma semana não estiver no calendário (nem no publicado nem no de reserva), as 7 pistas saem da lista de todas as pistas, a partir de `(semanaAbsoluta × 7) % n`, em sequência. Assim a aba nunca fica vazia e todos os jogadores pegam as mesmas pistas.
- A mesma pista pode voltar em outra semana. O placar será outro, porque o nome dele leva a semana e o dia.

### 5.1 Pistas divertidas

As pistas do desafio são feitas para serem divertidas de correr, não só rápidas.

- **Não dá para ir no fundo:** com o gatilho em 100% o tempo todo, o carro tem que sair da pista. Se passa 3 voltas no fundo, a pista é reprovada (erro no Conferir).
- **Formas diferentes:** nada de várias ovais com o destaque numa reta; cada pista da semana tem um desenho próprio.
- **Cada pista tem pelo menos um destaque:** loop, salto, parafuso, muro, cruzamento (troca de faixa), ponte, fechada ou curva inclinada.
- **Variedade na semana:**
  - as 7 pistas não repetem o mesmo destaque principal;
  - pelo menos 2 têm cruzamento, para alternar o trilho;
  - pelo menos 1 tem loop ou parafuso;
  - pelo menos 1 tem salto.
- **Ritmo:**
  - volta de 3 a 15 s na IA de qualidade 150, a escala das pistas da carreira (a primeira versão pedia 10 a 25 s, longe demais da escala do jogo);
  - nada de reta comprida sem curva antes de um destaque;
  - curva fechada logo depois de um salto pede dosar o gatilho.
- **Sábado e domingo:** as pistas mais difíceis da semana, com o destaque mais exigente (salto de vão 3, parafuso, muro de 90°).
- **Nome e autor:** cada pista tem nome próprio e o autor no campo `autor`.
- O "Conferir calendário" acusa a pista sem destaque, a semana que quebra as regras de variedade e a volta fora de 3 a 15 s.

### 5.2 Criar as pistas: menus no Editor

Os menus ficam em `Editor/DesafiosEditor.cs`:

- **Autorama > Desafios > Adicionar pista da biblioteca…:** lista as pistas de 2 faixas da biblioteca e copia a escolhida para `Resources/Desafios/pistas/`. Depois põe a pista no primeiro dia livre da primeira semana incompleta.
- **Autorama > Desafios > Nova semana com pistas da biblioteca…:** escolhe 7 pistas de uma vez para a próxima semana livre.
- **Autorama > Desafios > Conferir calendário:** confere, para cada pista:
  - se ela abre, tem 2 faixas e fecha o circuito;
  - a melhor volta da IA de qualidade 150, em 4 voltas na base do desafio (erro se a IA não completa);
  - o número de cruzamentos e, quando é ímpar, o tempo da IA em cada tipo de volta.

  Na semana inteira, ele confere:
  - se tem exatamente 7 pistas;
  - se há pista repetida na mesma semana;
  - se há semanas repetidas ou buracos;
  - o tempo médio da IA nas 7 pistas, para equilibrar as semanas.

  Também lista as próximas 8 semanas.
- **Autorama > Desafios > Publicar…:** gera o arquivo publicado, assina e grava na pasta do repositório de publicação (seção 5.3).
- **Autorama > Desafios > Gerar chaves:** cria o par de chaves, uma vez só (seção 5.3).
- O calendário é editado direto no JSON, e os menus só ajudam.

### 5.3 Entrega: arquivo estático assinado

**Publicar uma semana nova:**

1. Monte as pistas no construtor e ponha-as no calendário pelos menus (5.2).
2. Rode **Conferir calendário**.
3. Rode **Publicar…**. O menu junta o calendário e as pistas das semanas da atual em diante num `desafios.json` e o assina com a chave privada. Depois grava o arquivo na pasta do repositório de publicação.
4. Faça commit e push desse repositório. O GitHub Pages serve o arquivo num endereço fixo, em `https://andrescapinelli.github.io/autorama-desafios/desafios.json`.

Não precisa de servidor no ar e não custa nada. O jogo não muda.

**No jogo:**

- Ao abrir a aba Desafios, uma vez por sessão e com no máximo 10 s de espera, o jogo baixa o `desafios.json` e confere a assinatura com a **chave pública que vai embutida no jogo**.
- Se a assinatura bater e o arquivo for mais novo que a cópia local (campo `gerado`), o arquivo vale e é guardado em `desafios/publicado.json`.
- A ordem de preferência é: o arquivo baixado e válido, depois a última cópia válida, depois o calendário que vem no jogo, depois o rodízio. A aba nunca fica vazia e funciona sem internet, só sem as semanas novas.
- Arquivo com assinatura errada é descartado. Arquivo mais velho que a cópia local também, para ninguém conseguir voltar a um calendário antigo.

**Por que chave pública e privada, e não HMAC:** a chave que vai no jogo só serve para conferir, não para assinar. Quem tirar a chave de dentro do jogo não consegue publicar um calendário falso. A chave privada fica só no computador de quem publica, fora de qualquer repositório, e precisa de backup: sem ela, não dá mais para publicar, e trocar de chave exige uma atualização do jogo.

**O que fica visível:** o arquivo é público. As pistas das semanas futuras podem ser vistas por quem procurar. Para esconder isso, basta publicar só a semana atual e a próxima, o que pede publicar toda semana.

## 6. Trapaça

A Steam aceita qualquer número que o cliente envia. O objetivo é só dificultar.

1. **Assinatura:** um HMAC, com o mesmo jeito do `eloSig` e uma chave própria.
   - Placar de pista: (tempo, semana, dia, steamid, ajuste, hash do fantasma).
   - Placar geral: (pontos, semana, steamid, os 7 tempos).
2. **Conferência da pista:** ao baixar, o jogo confere a assinatura e confere se o fantasma bate com o tempo declarado (±1 amostra) e com o ajuste dos detalhes. Se não bater, a entrada some da lista e não pode ser escolhida como rival.
3. **Conferência do geral:** para as linhas mostradas, os 7 tempos dos detalhes precisam bater com as entradas de cada placar de pista. O jogo confere isso com `DownloadLeaderboardEntriesForUsers`, um pedido por pista, só para os usuários que estão na tela. Se um tempo não bater, a linha some e o 1º passa a ser o primeiro válido. O prêmio (4.5) usa a mesma conferência.
4. **Mínimo físico:** tempo abaixo do mínimo da pista é descartado. O mínimo é uma volta inteira na velocidade máxima da base com o melhor ajuste de velocidade final.

## 7. Arquivos

| Novo | O quê |
|---|---|
| `Core/Desafios.cs` | Calendário (baixar, conferir a assinatura, cópia local, reserva), semana ISO, dia aberto, rodízio, `Base`, `Premio`, cálculo dos pontos, empacotar e desempacotar os detalhes (lógica pura, testável por `script eval`) |
| `Online/Steam/DesafioBoard.cs` | Fila de pedidos, os 8 placares, envio, fantasma anexado, download, conferência, cache, histórico, prêmio |
| `Race/RaceController.Desafio.cs` | Modo, abas, placares, largada contra o fantasma, envio a cada volta melhor |
| `Editor/DesafiosEditor.cs` | Menus de adicionar, nova semana, conferir, gerar chaves e publicar |
| Repositório `autorama-desafios` (GitHub Pages) | Só o `desafios.json` publicado e um `README` |
| `Editor/DesafioTeste.cs` | Testes: semana ISO na virada do ano, dia aberto, rodízio, pontos, detalhes, assinatura, conferência do fantasma, voltas alternadas com cruzamento |

Arquivos que já existem e mudam:

- `GhostStore`: identidade com prefixo e leitura a partir de bytes.
- `Race/RaceController.Ghost.cs`: o fantasma também no modo Desafio.
- `BuilderPanel`: o modo e a opção no menu inicial.
- `Carteira`: a lista `desafiosPagos`.
- Textos: pelo `L.T` e depois `idiomas.js`.

## 8. Ordem de entrega

1. `Core/Desafios.cs` e um calendário com 2 semanas (14 pistas de 2 faixas), mais os menus do Editor.
2. Entrega: chaves, Publicar, o repositório no GitHub Pages, o download e a conferência no jogo.
3. O modo Desafio sem rede: abas dos dias, corrida na base fixa, fantasma e melhor tempo locais, média local.
4. `DesafioBoard`: placares de pista e geral, Global e Amigos, fantasma anexado e correr contra qualquer linha. Teste com o Spacewar (AppId 480).
5. Assinatura e conferências.
6. Histórico e prêmio do top 10.
7. A seção do guia e o resumo no `CLAUDE.md`.

## 9. Em aberto

- A média deve ser simples (pistas compridas pesam mais) ou normalizada pelo tempo da IA de cada pista (cada pista pesa igual)? A spec usa a simples, que é a que foi pedida.
