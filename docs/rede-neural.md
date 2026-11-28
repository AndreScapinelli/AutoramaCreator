# Pilotos com rede neural: spec técnica

Status: proposta. Nada implementado ainda.

## 1. Objetivo

Os jogadores estão ganhando das IAs, inclusive das lendas (151–200). Queremos um piloto que:

- ande perto do limite físico em **qualquer** pista, inclusive nas que ninguém viu (as do jogador, as do online, as dos desafios);
- continue cobrindo os níveis 1–200 e os jeitos de pilotar (normal, agressivo, constante, nervoso);
- não mude a física, os recordes nem o online.

A ideia central: **a rede aprende trechos, não pistas.** O que o carro vê é sempre local (os próximos metros e o seu estado). Uma pista é só uma sequência de trechos. Se a rede dominar todo tipo de trecho com qualquer velocidade de entrada, ela domina qualquer pista montada com eles.

## 2. Onde a IA perde hoje

`RaceSim.AiDrive` (`Race/RaceSim.cs`, ~linha 1122) é um piloto de regras:

- olha `AiLook` = 3,5 unidades × `Scale` à frente; cada curva vira um limite `CarSetup.CurveV(...)`;
- a velocidade pedida é `√(v² + 2·AiBrake·G·d)`, com `AiBrake 20` fixo;
- coragem `m` sorteada a cada `AiEvery` 1,2 s, com teto de 1,24 (`AiMasterHi`: "acima disso é o erro da IA");
- lenda: a velocidade sai da folga de derrapagem (`LegendLo 0.55` → `LegendHi 0.86`);
- casos especiais à mão: salto (`JumpAi`), loop (`LoopAi`), muro e parafuso (`TwistAi`), cruzamento (`CrossYield`).

Os limites prováveis de um humano bom:

1. **Freio por fórmula.** A desaceleração real depende de `BRAKE`, `BRAKE0`, da inclinação, do chassi e da velocidade. Uma constante única freia cedo ou tarde demais.
2. **Sem memória de derrapagem entre curvas.** Fora a lenda, a IA não usa a derrapagem como um recurso a gastar.
3. **Uma curva de cada vez.** O "chega lento na curva para sair rápido na reta longa" não existe: `need` é sempre o mínimo das curvas à frente.
4. **Teto artificial** de coragem para não confundir o piloto rápido com o erro.

**Fase 0 (antes de treinar)** é medir isso: tempo de volta da lenda 200 contra os melhores tempos humanos (recordes locais e placares dos desafios) em 6 a 10 pistas. Sem esse número, não há como dizer se a rede melhorou.

## 3. Arquitetura

### 3.1 Divisão do trabalho

A rede decide **só o gatilho** (`c.gas`, 0,01 a 1, e `c.held`) quando o carro está `OnSlot`. Ficam em código, como hoje:

- largada (segura na luz vermelha), recolocar (`AiReslotDelay`), turbo;
- cruzamento e fechada: `CrossYield` continua como **teto** sobre a saída da rede (é regra de convivência, não de velocidade).

Loop, salto, muro e parafuso entram como **trechos de treino** (seção 4), com as regras atuais como **piso de segurança** na fase 1 (`need ≥ JumpAi / LoopAi / TwistAi`). Se a rede aprender bem esses trechos, o piso sai na fase 2.

### 3.2 Entradas (~32 números, todos normalizados)

Distâncias em células (÷ `Scale`) e velocidades ÷ (`vmax · Speed · setup.Top`), para que a mesma rede sirva em pistas de 2, 4, 6 e 8 carros.

Estado do carro (8):
- `v`, `slip`, gatilho anterior, `air` (0/1), inclinação atual, aderência atual (`q.grip`, para curva inclinada), torção atual (`RollAt`), 1 se está dentro de loop.

Pista à frente, amostrada em 12 pontos (0,25 · 0,5 · 0,75 · 1 · 1,5 · 2 · 3 · 4 · 5 · 6 · 8 · 10 células):
- **velocidade-limite** nesse ponto, já calculada por `CarSetup.CurveV` com grip, aero e topo do carro (∞ na reta, limitada a 1,5). Essa entrada é o que faz a rede generalizar: ela não precisa aprender o que é raio, aderência e asa, só a relação entre velocidade e limite.
- inclinação (sobe/desce).

Eventos à frente, como (distância normalizada, tipo) do próximo de cada (4 a 6):
- ponta de rampa de salto (+ vão 1/2/3), loop, muro/parafuso, cruzamento.

Ajuste do carro (4): `setup.Slip`, resposta do chassi, `Aero`, `Top`. Assim a rede pilota bem qualquer carro da garagem.

### 3.3 Rede

- MLP 32 → 32 → 32 → 2, tanh nas ocultas. Saídas: gatilho (sigmoide → 0,01..1) e "segurar" (> 0,5).
- ~2.200 pesos, ~9 KB em `float`. Custo de ~2.200 multiplicações por carro por passo; 8 carros a 60 Hz cabem com folga.
- Código em `Race/NeuralPilot.cs`, C# puro, sem pacote (nada de Sentis ou ML-Agents). Ordem fixa de somas, só `float` e `Mathf.Tanh`: o resultado é igual em toda máquina.
- Pesos em `Resources/Pilotos/rede-<n>.bytes` (cabeçalho com versão, tamanhos e normalização).

### 3.4 Encaixe no `RaceSim`

```csharp
// RaceSim.AiDrive, depois do bloco de sorteio e de Off/OnSlot:
if (neural != null && aiSkill[k] > NeuralMinSkill)
{
    NeuralObs.Fill(this, k, obs);          // seção 3.2
    neural.Eval(obs, out float gas, out bool hold);
    gas = Personalidade(k, gas);           // seção 5
    gas = Mathf.Min(gas, TetoCruzamento(k));
    c.gas = gas; c.held = hold; return;
}
// senão, o AiDrive de hoje, intacto.
```

`neural == null` deixa tudo bit a bit igual a hoje: o `SetupCalib`, os testes e o online antigo continuam valendo.

## 4. Treino por trechos

### 4.1 O trecho

Um **trecho** é uma sequência curta de 3 a 8 peças, com:

- uma **reta de entrada** (o carro chega com velocidade `v0` e derrapagem `s0` sorteadas);
- as peças do meio, que é o que se aprende;
- uma **reta de saída** de 4 células, onde se mede a velocidade de saída.

A nota do trecho é:

```
nota = − tempo_até_o_fim − 3 s × saídas_de_pista + 0,4 × v_saida_normalizada
```

O termo da saída evita a "vitória" de entrar a mil e chegar à reta parado. É o que ensina a sair rápido para a reta longa, que hoje a IA não sabe.

### 4.2 Biblioteca de trechos

Gerada por `Editor/TrechoGen.cs`:

- **Fixos:** os padrões que importam, um por família: curva curta/longa/C/meia C (com e sem inclinação), chicane, S, curva depois de descida, curva logo após um pouso, salto de vão 1/2/3 seguido de curva, salto-salto, loop + curva, muro 30/45/60/90, parafuso, cruzamento com e sem outro carro, fechada.
- **Aleatórios:** encadeamentos sorteados das peças do catálogo (`Pieces.cs`), respeitando as regras de montagem do `TrackLayout`.
- **Recortados das pistas reais:** janelas de 6 peças das 74 provas da carreira, das pistas dos desafios e das pistas salvas do jogador (essas só localmente, para teste). Isso põe no treino a distribuição de verdade, sem decorar pista inteira: a janela começa em ponto sorteado e com `v0` sorteada.

Cada trecho roda em 2, 4 e 8 faixas (escala diferente) e com 3 ajustes de carro sorteados.

### 4.3 Como o trecho vira simulação

O `RaceSim` corre em circuito fechado. Duas opções; a primeira é a preferida:

1. **Fechar o trecho:** reta de entrada + trecho + reta de saída, fechado com `TrackCloser.Close`. A volta de retorno não entra na nota (o cronômetro mede só da linha A à linha B). Não mexe no `RaceSim`.
2. **Caminho aberto no `RaceSim`:** um `Path` que acaba. Mais rápido, mas mexe na física; só se a opção 1 for lenta demais.

Também falta um jeito de pôr o carro em `s`, `v`, `slip` iniciais. Hoje isso não existe na API pública. Precisamos de um método de teste, `RaceSim.Place(k, s, v, slip)`, usado só pelo treino.

### 4.4 Algoritmo

**Neuroevolução com CMA-ES** (ou ES simples com antitéticos, se o CMA for pesado para 2.200 pesos; nesse caso, sep-CMA-ES):

- população 64; cada indivíduo roda um lote de ~200 trechos (sorteados a cada geração, fixos dentro dela, para comparar justo);
- nota do indivíduo = média das notas, **normalizada por trecho** pela nota da lenda 200 no mesmo trecho (`nota − nota_lenda`). Assim um trecho difícil não domina o lote;
- currículo: começa só com curvas e retas, entra salto/loop/muro quando a média passa a lenda nos fáceis;
- a cada 25 gerações, **validação em pistas inteiras** que nunca entraram no treino (um conjunto separado de 15 pistas: carreira, desafios antigos e pistas de jogador). O tempo de volta ali é o número que conta.

Roda em `Editor/RedeTreino.cs`, por `script eval` ou menu **Autorama > Rede > Treinar**, em segundo plano (`EditorApplication.update` em fatias, com `Parallel.For` por indivíduo; o `RaceSim` não pode ter estado estático compartilhado no caminho do treino: conferir `aiK`/`aiRest`, que hoje são `static`). Salva o melhor de cada geração em `Assets/Autorama/Treino/` (fora do `Resources`).

Por que não RL (PPO): a decisão é uma só, contínua, e a nota é densa e barata de calcular. ES paraleliza trivialmente, não precisa de Python e é determinística com semente fixa.

## 5. Níveis e jeito do piloto

A rede treinada é o piloto 200. Os outros saem dela, nesta ordem de preferência:

1. **Margem na velocidade-limite:** a entrada de limite é multiplicada por `μ(qualidade)` antes de chegar à rede (por exemplo 0,82 no nível 1 → 1,0 no 200). A rede pilota "como se a pista fosse mais escorregadia": fica mais lenta, mas continua coerente.
2. **Reação:** a observação chega com atraso de 0 a 120 ms (fila de observações).
3. **Erro:** o sorteio de erro de hoje (`AiMiss`, `AiMissLo/Hi`) continua: durante o erro, `μ` passa de 1,45.
4. **Gerações do treino:** guardar 4 a 5 redes de etapas diferentes do treino dá "estilos" diferentes, mas isso é extra; o nível vem de 1–3.

Jeitos: o agressivo usa `μ` +0,03 e erra ×2; o constante usa reação fixa e erra ×0,3; o nervoso erra mais com `Pressed`. São as mesmas regras de hoje, só aplicadas à entrada.

Calibração: rodar a tabela qualidade × tempo de volta da IA atual e ajustar `μ(q)` até que a rede no nível q tenha tempo parecido nos níveis 1–150. Só os níveis 151–200 devem ficar mais rápidos. Assim a carreira não fica de repente impossível.

## 6. O que não muda

- Física (`ACCEL`, `BRAKE`…), `CarSetup` e identidades de pista e recordes.
- O piloto IA continua sem bater recorde da pista.
- **Online:** a IA roda no host, como hoje. Os pesos vão no build, e a versão da rede entra no protocolo só se o cliente também simular IA (conferir em `NetSync`).
- **Fantasma e desafios:** sem efeito, porque não há IA neles.

## 7. Testes e critérios de pronto

`Editor/RedeTeste.cs`:

- **Determinismo:** mesma observação → mesma saída, bit a bit; a mesma corrida com semente fixa dá o mesmo tempo duas vezes.
- **Generalização:** nas 15 pistas de validação (nunca vistas), o tempo médio de volta da rede 200 fica **≥ 3% abaixo** da lenda 200 atual e a rede sai da pista **≤ 1 vez a cada 10 voltas**.
- **Contra humanos:** nas pistas da fase 0, o nível 200 fica dentro de 1% do melhor tempo humano conhecido.
- **Peças especiais:** 0 quedas em loop, vão de salto, muro e parafuso em 100 voltas de cada trecho fixo (com o piso de segurança ligado na fase 1; sem ele, na fase 2).
- **Escala:** as mesmas metas em 2, 4 e 8 faixas.
- **Custo:** 8 carros com rede ≤ 0,3 ms por quadro no Editor.
- **Níveis:** o tempo de volta cresce monotonicamente da qualidade 200 até a 1, e os níveis 1–150 ficam a ±2% da tabela de hoje.

## 8. Fases

| Fase | Entrega | Resultado |
|---|---|---|
| 0 | Medição: lenda × humanos em 6–10 pistas | número de quanto falta |
| 1 | `NeuralPilot`, `NeuralObs`, `Place`, `TrechoGen` (só retas e curvas), `RedeTreino` | rede ≥ lenda nas curvas |
| 2 | Salto, loop, muro, parafuso, cruzamento no currículo; sai o piso de segurança | rede em todas as peças |
| 3 | Níveis e jeitos (seção 5), calibração da carreira | rede no lugar da IA de 101–200 |
| 4 | Liga em todos os modos; seção nova no `GUIA-UNITY.md`; CLAUDE.md | pronto |

Decisão em aberto: a rede vale para todos os níveis ou só para 151–200 (mais simples, menos risco na carreira)? A proposta é começar só nas lendas e descer se ficar bom.
