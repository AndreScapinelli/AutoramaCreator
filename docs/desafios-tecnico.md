# Desafios semanais: spec técnica

Plano de implementação da [spec de design](desafios.md). Implementado: seção **107** do `GUIA-UNITY.md`, onde estão os números dos testes.

## 1. Visão geral

| Camada | Arquivo | Depende de |
|---|---|---|
| Regras puras | `Core/Desafios.cs` | `TrackSave`, `Champ.TrackHash`, `Champ.CrossCount`, `CarSetup` |
| Rede Steam | `Online/Steam/DesafioBoard.cs` | Steamworks.NET, `SteamBoot`, `Desafios` |
| Corrida e telas | `Race/RaceController.Desafio.cs` | `RaceSim`, `GhostStore`, `RaceController.Ghost.cs`, `BuilderPanel` |
| Entrega | `Core/DesafioEntrega.cs` (baixar, conferir a assinatura, cópia local) | `UnityEngine.Networking`, `System.Security.Cryptography` |
| Dados | `desafios.json` publicado no GitHub Pages; reserva em `Resources/Desafios/` | |
| Editor | `Editor/DesafiosEditor.cs`, `Editor/DesafioTeste.cs`, `Editor/SteamDesafioTest.cs` | |

Regra de ouro: tudo o que dá para testar sem Steam e sem cena fica em `Desafios`, que é estático e puro. O `DesafioBoard` só conversa com a Steam, e a `RaceController` só desenha e corre.

## 2. `Core/Desafios.cs`

```csharp
namespace Autorama
{
    [Serializable] public class DesafioPista { public string pista; public int trilho = 1; }
    [Serializable] public class DesafioSemana { public string semana; public List<DesafioPista> pistas; }
    [Serializable] public class DesafioCalendario { public int versao; public List<DesafioSemana> semanas; }

    // A pista de um dia, resolvida: a pista carregada, o trilho e a identidade.
    public class DesafioDia
    {
        public string semana;      // "2026W49"
        public int dia;            // 0 = segunda … 6 = domingo
        public string id;          // id do arquivo em Resources/Desafios/pistas
        public TrackSave pista;
        public int trilho;         // 0 ou 1 (no JSON: 1 ou 2)
        public string hash;        // Champ.TrackHash(pista)
        public bool odd;           // Champ.CrossCount(pista) % 2 == 1
        public DateTime abre, fecha;   // UTC
        public string Board => $"desafio-{semana}-{dia + 1}-{hash}";
        public string GhostKey => $"desafio|{semana}|{dia + 1}|{hash}";
    }

    public static class Desafios
    {
        public const int Dias = 7;
        public static readonly int[] Premio = { 5000, 3500, 2500, 2000, 1800, 1600, 1400, 1200, 1000, 800 };
        public const int PagaSemanas = 8, Versao = 1;
        const int Faixa = 10_000_000;          // pontos = (7 − pistas) × Faixa + média em ms

        // A base da partida rápida (MM_RULES do servidor.js), sem turbo.
        public static RaceSettings Base(RaceSettings mine) => new RaceSettings {
            vmax = 17f, grip = 43f, ramp = 0.5f, collide = false, turbo = false, byTime = false, laps = 999,
            reslotTime = mine.reslotTime, halfGas = mine.halfGas, cameraMode = mine.cameraMode, ... };

        // Hora da Steam (SteamUtils.GetServerRealTime, Unix em segundos, igual para todos); sem Steam, o relógio do PC.
        public static Func<DateTime> Agora = () => SteamBoot.Ready
            ? DateTimeOffset.FromUnixTimeSeconds(SteamUtils.GetServerRealTime()).UtcDateTime : DateTime.UtcNow;   // os testes trocam
        public static string Semana(DateTime utc);         // "2026W49" (ISOWeek)
        public static DateTime Inicio(string semana);      // segunda 00:00 UTC
        public static int Absoluta(string semana);         // semanas desde 2024-01-01 (segunda)
        public static int DiasAbertos(DateTime utc);       // 1–7: quantas pistas da semana de utc já abriram
        public static DesafioCalendario Calendario { get; } // o melhor disponível (seção 2.3): publicado, cópia ou reserva
        public static List<string> TodasPistas { get; }     // ids de todas as pistas conhecidas, em ordem alfabética
        public static DesafioDia[] DaSemana(string semana); // 7 dias; semana fora do calendário cai no rodízio
        public static int Pontos(int[] ms);                 // ms[7], 0 = não correu → pontos do placar geral
        public static (int pistas, int media) DePontos(int p);
        public static float VoltaMinima(DesafioDia d);      // seção 8.4
    }
}
```

- **Semana ISO:** `System.Globalization.ISOWeek.GetYear` e `GetWeekOfYear`. O Unity 6 usa .NET Standard 2.1, que tem o `ISOWeek`; se não compilar, uma versão própria de 10 linhas resolve. O formato é sem hífen (`2026W49`), porque ele vai no nome do placar.
- **Rodízio:** `TodasPistas[(Absoluta(s) * 7 + d) % n]`, sempre na ordem alfabética dos arquivos, para todos os jogadores tirarem as mesmas pistas.
- **Pontos:** `n` = quantos tempos são maiores que 0, e `media` = soma ÷ n, arredondada. O resultado é `(7 − n) * Faixa + media`. Com n = 0, não envia nada.
- **Carregar a pista:** primeiro procura no pacote publicado (`DesafioEntrega.Pista(id)`, o JSON da pista dentro do arquivo); se não achar, usa `Resources.Load<TextAsset>("Desafios/pistas/" + id)`, como no `Career.Track`. Depois, `TrackSave.FromJson`. Pista com `Faixas != 2` lança erro no Editor e cai fora do rodízio no jogo.
- **Rodízio com o pacote:** `TodasPistas` junta as pistas da reserva e as do pacote. Como o rodízio depende dessa lista, ele só é usado em semanas que não estão em nenhum calendário. O `Publicar` sempre publica semanas suficientes à frente para isso não acontecer (seção 9.1).

### 2.1 Entrega das pistas: `Core/DesafioEntrega.cs`

As pistas chegam num arquivo estático, assinado com RSA e publicado no GitHub Pages. Não há servidor nosso, e o jogo não precisa ser atualizado.

**Formato de `desafios.json`:**

```json
{
  "dados": "<JSON do pacote, como string>",
  "assinatura": "<Base64 do RSA-SHA256 PKCS#1 v1.5 de UTF8(dados)>"
}
```

O pacote, dentro de `dados`:

```csharp
[Serializable] public class DesafioPacote {
    public int versao = 1;
    public long gerado;                         // Unix ms da publicação; nunca volta para trás
    public List<DesafioSemana> semanas;         // da semana em andamento em diante
    public List<DesafioPistaJson> pistas;       // só as usadas nessas semanas
}
[Serializable] public class DesafioPistaJson { public string id; public string json; }   // TrackSave.ToJson
```

A assinatura é calculada sobre a string `dados` exatamente como ela está, e não sobre um JSON montado de novo. Assim a conferência não depende de como o `JsonUtility` formata o texto.

**API:**

```csharp
public static class DesafioEntrega
{
    public const string Url = "https://andrescapinelli.github.io/autorama-desafios/desafios.json";
    // Chave pública RSA-2048 (RSA.ToXmlString(false)), colada pelo menu Gerar chaves.
    const string ChavePublica = "<RSAKeyValue><Modulus>…</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>";

    public static DesafioPacote Pacote { get; private set; }    // o melhor válido; null = só a reserva
    public static bool Baixando { get; private set; }
    public static int Version { get; private set; }

    public static void CarregarCopia();      // lê desafios/publicado.json, confere e põe em Pacote
    public static IEnumerator Baixar();      // UnityWebRequest.Get(Url), timeout 10 s; confere; troca se for mais novo
    public static bool Conferir(string dados, string assinatura);   // RSA.VerifyData(UTF8(dados), sig, SHA256, Pkcs1)
    public static string Pista(string id);   // JSON da pista no pacote, ou null
}
```

- **Quando baixa:** ao entrar no modo Desafio, uma vez por sessão (`StartCoroutine(DesafioEntrega.Baixar())`). Ao abrir o jogo, só faz `CarregarCopia()`, sem rede.
- **Quando aceita:**
  - a assinatura bate;
  - `pacote.versao <= Versao`;
  - `pacote.gerado >= Pacote?.gerado`, para que um arquivo antigo, vindo de cache ou servido de novo por alguém, não volte o calendário;
  - todas as pistas das semanas estão no pacote e abrem.

  Aceito, o envelope inteiro (com a assinatura) vai para `desafios/publicado.json`, e o `Version++` faz a tela redesenhar.
- **De onde sai a semana:**
  1. a semana no `Pacote`;
  2. a semana no `Resources/Desafios/calendario.json`, que é a reserva que vem no jogo;
  3. o rodízio.
- **Cache do GitHub Pages:** o Pages manda `Cache-Control: max-age=600`. O jogo pede a URL com `?t=<hora da Steam em minutos / 10>`, então uma publicação nova chega em até 10 minutos.
- **Criptografia no Unity 6:** `RSA.Create()`, `FromXmlString` e `VerifyData(…, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)`. Funciona no Mono e no IL2CPP; confirmar num build de verdade no passo 2. A chave privada nunca entra no projeto.
- **Semana já aberta não muda:** depois que uma semana começa, as pistas dela não podem mudar, porque a identidade e o placar mudariam junto. O `Publicar` recusa um pacote que muda uma pista de semana já aberta em relação ao último publicado.

### 2.2 Repositório `autorama-desafios`

- É um repositório público só para a publicação: `desafios.json`, `index.html` e `README.md`, este último explicando que o arquivo é gerado pelo Editor e que não deve ser editado à mão. O `index.html` é uma página simples com as semanas e os nomes das pistas.
- GitHub Pages ligado no branch `main`, pasta raiz.
- Publicar é rodar o menu **Publicar…** (seção 9.1) e depois `git commit` e `git push` nesse repositório.

### 2.3 Detalhes das entradas do placar (ints)

Os detalhes são empacotados por `Desafios.PackPista`/`UnpackPista` e `PackGeral`/`UnpackGeral`. O máximo da Steam é 64 ints (`k_cLeaderboardDetailsMax`).

| Placar | Índice | Conteúdo |
|---|---|---|
| Pista | 0 | versão (1) |
| | 1–5 | motor, pneu, bolha, chassi, modelo |
| | 6 | trilho em que a volta começou (0/1) |
| | 7 | FNV-1a 32 do `GhostFile.tape` |
| | 8–15 | assinatura: HMAC-SHA256, 32 bytes em 8 ints |
| Geral | 0 | versão (1) |
| | 1 | número de pistas |
| | 2–8 | os 7 tempos em ms (0 = não correu) |
| | 9–16 | assinatura |

### 2.4 Assinatura

Fica em `Desafios.Sign(string payload)`. É o mesmo jeito do `Elo.Sign` (`Core/Elo.cs`), com outra chave (`"autorama/desafio/…"`):

- pista: `"p:{semana}:{dia}:{steamid}:{ms}:{motor},{pneu},{bolha},{chassi}:{lane}:{fnv}"`
- geral: `"g:{semana}:{steamid}:{pontos}:{t0},…,{t6}"`

`Desafios.Check(...)` refaz a assinatura e compara. A chave fica no binário, como a do Elo: a assinatura só dificulta a trapaça, não impede (seção 6 do design).

## 3. Dados locais

| Arquivo | Conteúdo | Quem escreve |
|---|---|---|
| `fantasmas/desafio|<semana>|<dia>|<hash>.json` | `GhostFile` da melhor volta do jogador naquela pista | `GhostStore.Save` (o nome é limpo: `|` vira `_`) |
| `desafios/<semana>/<dia>/<steamid>.json` | fantasmas baixados de outros pilotos | `DesafioBoard` |
| `desafios/historico.json` | `List<DesafioHist>`: semana, steamid, nome, média, pistas, pilotos, o top 10 final (steamid, nome, pontos, 7 tempos) | `DesafioBoard` |
| `desafios/carros.json` | o ajuste do jogador por `GhostKey` | `RaceController.Desafio` |
| `desafios/publicado.json` | o último `desafios.json` baixado e válido (envelope com a assinatura) | `DesafioEntrega` |
| `carteira.json` | o campo novo `List<string> desafiosPagos` | `Carteira` |

- **`GhostStore`:** o nome do arquivo vira `PathOf(Safe(hash))`, com `Safe` trocando `|` por `_`. A identidade da corrida livre (hex) não muda, então os fantasmas atuais continuam valendo. Também ganha `Desafios.Melhores(semana) → int[7]`, que é o placar geral local, lido dos 7 `GhostFile`.
- **`GhostFile`** ganha os campos `int startLane` e `string semana`. O `JsonUtility` lê os arquivos antigos com os valores padrão.
- **Limpeza:** ao abrir o modo, as pastas `desafios/<semana>` com mais de `PagaSemanas` semanas são apagadas, junto com os arquivos da Remote Storage que começam com `desafio-` antigos (`FileDelete`).

## 4. `Online/Steam/DesafioBoard.cs`

Segue o padrão do `EloBoard` e do `TrackRatings`: é estático, tem uma fila de pedidos atendidos um de cada vez, usa `CallResult` e tem um `Version` que sobe a cada coisa que chega. A tela compara o `Version` e só redesenha quando ele muda.

```csharp
public static class DesafioBoard
{
    public static bool Available => SteamBoot.Ready;
    public static int Version { get; private set; }
    public enum Scope { Global, Amigos }

    public class Linha { public ulong id; public string nome; public int pos, global, ms; public int[] tempos;
                         public CarSetup carro; public int lane; public UGCHandle_t ugc; public bool valida = true, eu; }
    public class Tabela { public List<Linha> top = new(); public Linha eu; public int total; public float lida; public bool carregando; }

    // Leitura (vem do cache; se estiver velho, mais de 30 s, pede de novo).
    public static Tabela Pista(DesafioDia d, Scope s);
    public static Tabela Geral(string semana, Scope s);
    // Envio: volta melhor numa pista; o geral é recalculado e enviado logo em seguida.
    public static void EnviarVolta(DesafioDia d, GhostFile g);
    // Fantasma de outro piloto: baixa, confere e entrega (ou null se falhar ou não bater).
    public static void Fantasma(DesafioDia d, Linha l, Action<GhostFile> pronto);
    // Histórico e prêmio.
    public static List<DesafioHist> Historico { get; }
    public static void ConferirPremios(Action<string, int, int> pago);   // semana, posição, moedas
    public static void Tick();                                          // a cada quadro, pela RaceController.Update
}
```

### 4.1 A fila

Os pedidos são objetos `Job { tipo, board, args, callback }` numa `Queue`. O `Tick` faz isto:

1. Sem pedido em andamento, tira o próximo da fila.
2. Se o placar ainda não está no dicionário `boards` (nome → `SteamLeaderboard_t`), faz antes o `Find` dele. Na escrita é `FindOrCreateLeaderboard(nome, Ascending, TimeMilliSeconds)`; na leitura é `FindLeaderboard`, e um placar inexistente vira uma tabela vazia, sem criar nada, como no `TrackRatings`.
3. Pedido parado há mais de 15 s é abandonado e a fila segue, como no `EloBoard`.

| Job | Chamadas Steam |
|---|---|
| `LerTop` | `DownloadLeaderboardEntries(b, Global, 1, 10)` |
| `LerEu` | `DownloadLeaderboardEntries(b, GlobalAroundUser, 0, 0)` |
| `LerAmigos` | `DownloadLeaderboardEntries(b, Friends, 0, 0)` |
| `LerUsuarios` | `DownloadLeaderboardEntriesForUsers(b, ids, n)` (conferência do geral, seção 8.3) |
| `EnviarPista` | `FileWrite` → `FileShare` → `UploadLeaderboardScore(KeepBest, ms, det)` → `AttachLeaderboardUGC(b, hFile)` |
| `EnviarGeral` | `UploadLeaderboardScore(ForceUpdate, pontos, det)` |
| `Baixar` | `UGCDownload(ugc, 0)` → `UGCRead(ugc, buf, size, 0, k_EUGCRead_ContinueReadingUntilFinished)` |

- **Ordem do envio da pista:** o arquivo vai antes do placar. Se o `FileShare` falhar, o placar não é enviado e o jogo tenta de novo na próxima volta melhor, ou na próxima vez que abrir a aba: o `GhostFile` local marca `enviado = false`. Se o `UploadLeaderboardScore` voltar `m_bScoreChanged == 0` (outro computador do mesmo jogador tinha um tempo melhor), o anexo é ignorado.
- **Leitura de uma entrada:** `GetDownloadedLeaderboardEntry(h, i, out e, det, 64)`. Com `e.m_steamIDUser`, `e.m_nGlobalRank`, `e.m_nScore` e `e.m_hUGC`, o `UnpackPista`/`UnpackGeral` monta a `Linha`.
- **Nomes:** `SteamFriends.RequestUserInformation(id, true)` para quem ainda não tem nome. Um `Callback<PersonaStateChange_t>` faz `Version++`, e o nome sai de `GetFriendPersonaName`.
- **Posição entre amigos:** a ordem em que chega do `Friends`, contando só as linhas válidas. A posição global é o `m_nGlobalRank`.

### 4.2 Remote Storage

- Nome do arquivo: `desafio-<semana>-<dia>.json`, um por pista, sobrescrito a cada volta melhor.
- `SteamRemoteStorage.FileWrite(nome, bytes, len)` e depois `FileShare(nome)`, que devolve `RemoteStorageFileShareResult_t.m_hFile`.
- Antes do primeiro envio, o jogo confere `GetQuota`. Faltando espaço, apaga os `desafio-*` mais antigos.
- **Configuração no Steamworks** (tarefa do dono do app, fora do código): ligar o Steam Cloud, definir a cota (sugestão: 10 MB e 100 arquivos) e criar os placares sozinhos pelo cliente, como os de nota e Elo. No Spacewar (480) o Cloud já está ligado, e serve para o teste.

## 5. Corrida no modo Desafio

### 5.1 `BuilderPanel`

- `enum Mode { Build, Race, Champ, Online, Career, Desafio }`.
- `RaceMode` passa a incluir `Mode.Desafio`, e há um `DesafioMode => CurrentMode == Mode.Desafio`. O título do painel é `L.T("DESAFIO")`.
- No menu inicial, depois do Online: `Opt(L.T("Desafio da semana"), L.T("7 pistas, uma por dia, contra o fantasma do melhor"), "desafio", Mode.Desafio)`. Sem a Steam, o botão fica desligado, com a dica "Precisa da Steam". Ícone novo `desafio` no `UiIcon` (gerado com os outros por `gen-texturas.js`, se for textura).
- O evento `ModeChanged` já chama a `RaceController`. Ao entrar no modo, `DesafioEnter()`; ao sair, `DesafioExit()`.

### 5.2 Entrar, correr e sair

```
DesafioEnter():
    panel.HideChrome(true); dSemana = Desafios.Semana(Agora); dDias = Desafios.DaSemana(dSemana)
    dPrevTrack = builder.ToSave()              // a mesa volta como estava ao sair
    DesafioScreen(Week); dTab = Geral (ou o dia de hoje na primeira vez da semana)

DesafioRun(dia, rival):                        // botão "correr contra" ou "correr sem fantasma"
    d = dDias[dia]
    sim.set = Desafios.Base(set)
    present[0] = true, os outros false; aiSkill[0] = 0; setup[0] = CarroDe(d)   // sem níveis da garagem
    builder.ShowTrack(d.pista); sim.Reset(); sim.StartLane(0, d.trilho)
    dRival = rival (GhostFile) → ghostTape; DesafioScreen(Race); StartRace()

Esc / "Voltar ao desafio": sim.Reset(); DesafioScreen(Week)
DesafioExit(): builder.ShowTrack(dPrevTrack); panel.HideChrome(false)
```

- **`RaceSim.StartLane(int k, int lane)`** é um método novo. Depois do `Reset`, ele põe o carro `k` no trilho `lane`, no grid, com `crossBase` e `cross` coerentes. A conta é a mesma do `RotateLanes`, mas parada no grid e sem marcar `lapDirty`. Os controles continuam presos ao carro 0, como o rival da carreira, que troca de trilho e segue sendo o carro 0.
- **Trilho em que a volta começou:** `(d.trilho + (d.odd ? cars[0].laps % 2 : 0)) % 2`, calculado no `LapDone` com o `laps` antes da volta. Ele vai no `GhostFile.startLane` e no detalhe 6.
- O jogador corre quantas voltas quiser (`laps = 999`, sem chegada). Pausa no P, F1 e F2 funcionam como sempre.

### 5.3 Fantasma (`RaceController.Ghost.cs`)

Hoje o `GhostFree` só vale na corrida livre. A mudança deixa a gravação igual e troca só de onde o fantasma vem e para onde vai:

```csharp
bool GhostOn => GhostFree || DesafioRacing;
string GhostKeyNow => DesafioRacing ? dDia.GhostKey : FreeTrackHash();
GhostFile GhostShown => DesafioRacing ? dRival : ghost;          // o rival escolhido; null = sem fantasma
```

- **Gravação:** sem mudança (`recorder.Sample` e `tapes[k].Slice`). No desafio, quando a volta é melhor que o `GhostStore.Load(GhostKey)`, o jogo grava o fantasma localmente e chama `DesafioBoard.EnviarVolta(d, g)`, e o painel do piloto mostra "Novo melhor! 12,702 · enviando…".
- **O que se vê:** só o fantasma do rival, largando junto a cada volta (`sim.t − lapStart`), como já é hoje. Sem rival, nenhum fantasma aparece. O próprio melhor tempo fica só no HUD.
- **Diferença no HUD (`DesafioHud`):** a cada quadro, o jogo pega a distância do jogador na volta (`PathOf(0).LapFrac(s)`) e acha, por busca binária, o instante em que o fantasma passou pela mesma fração. Para isso, o `CarTape` do rival ganha uma tabela `frac[]`, calculada uma vez ao carregar, com o `LanePath` projetando cada pose. A diferença é `tJogador − tFantasma`.

### 5.4 Carro por pista

`desafios/carros.json` guarda um `Dictionary<GhostKey, CarSetup>`, serializado como uma lista de pares. O cartão usa o `DrawCarCard(box, carro, onChange, editável)` que já existe, mas sem os controles de turbo (`nitro` fica 0). Os níveis `lv*` ficam em 0 porque são `[NonSerialized]` e só a carreira os preenche.

## 6. Telas (`RaceController.Desafio.cs`)

O layout está no protótipo do [desafios.html](desafios.html). A montagem segue a da carreira:

| Função | Faz |
|---|---|
| `DesafioScreen(DScreen s)` | Mostra uma das telas `Week`, `History` ou `Race` dentro de `dRoot` (`.d-screen`, tela cheia, criado uma vez em `DesafioStart()` no mesmo pai das telas da carreira) |
| `DrawDesafioTop()` | Título, semana, contagem (um `Label` atualizado a cada 1 s em `DesafioTick`) e os botões Histórico e Voltar |
| `DrawDayTabs()` | 8 `.tab`: Geral + 7 dias. O estado de cada dia vem de `Desafios.DiasAbertos` e `GhostStore.Load(d.GhostKey)` |
| `DrawGeral(Tabela t, bool final)` | Linhas `.d-row` com colunas fixas e o destaque `.d-best` por coluna. `final = true` no histórico (mostra prêmio por posição) |
| `DrawPista(DesafioDia d)` | Cartão (miniatura com o `TrackThumb`, informações, carro e botões) e o placar com "correr contra" em cada linha |
| `DrawLock(DesafioDia d)` | Cadeado e contagem |
| `DrawHistory()` | Semanas e mais vitórias; clicar abre `DrawGeral(hist.top, true)` |
| `DesafioTick()` | Chamado no `Update`: `DesafioBoard.Tick()`, contagem, redesenho se `Version` mudou, virada de dia ou de semana com a tela aberta (redesenha; se estiver correndo, avisa e não interrompe) |

- **Sem Steam:** a tela mostra só o aviso e o botão Voltar. Os fantasmas e tempos locais continuam no `GhostStore`, para serem enviados depois.
- **Linha do jogador:** sai de `Tabela.eu`. Se ainda não chegou, a linha local é montada com o `GhostStore` e mostrada em cinza com "enviando…" ou "sem tempo".
- **Classes novas no `Construtor.uss`:** `.d-screen`, `.d-row`, `.d-cell`, `.d-best`, `.d-me`, `.d-sep`, `.d-lock`, `.d-coin`, `.d-delta--pos` e `.d-delta--neg`. Só usam as variáveis que já existem.
- **Textos:** todos por `L.T`/`L.F`; depois, `node ferramentas/idiomas.js faltam` e `junta`.

## 7. Histórico e prêmio

- **`DesafioBoard.Historico`:** carrega `desafios/historico.json`. Para cada semana fechada nas últimas `PagaSemanas` que ainda não está guardada, até 5 por abertura, ele faz:
  1. `LerTop` do `desafio-<s>-geral` com `Global, 1, 20`;
  2. a conferência (8.3);
  3. guarda os 10 primeiros válidos.

  Semanas mais antigas que isso ficam só no que já estava guardado.
- **Prêmio:** `ConferirPremios` roda uma vez por sessão, depois que a Steam fica pronta (`RaceController.Update`, no menu inicial). Para cada semana fechada fora de `Carteira.D.desafiosPagos`, ele usa o mesmo top 10 do histórico. Se o jogador estiver nele, recebe `Desafios.Premio[pos]` direto em `Carteira.D.moedas`, sem passar pelo `Earn` e sem limite diário. A semana entra em `desafiosPagos`, com ou sem prêmio, e o `Carteira.Save()` vem logo em seguida. O aviso é a janela do protótipo.
- **Corrida do prêmio:** quem abre o jogo antes de os outros enviarem as últimas voltas recebe pela tabela daquele momento. Isso é aceitável, porque a semana já fechou e o placar não muda mais. O que ainda chega são só os envios que estavam pendentes no instante da virada.

## 8. Conferência (anti-trapaça)

### 8.1 Envio

O jogo só envia uma volta se ela passar em tudo isto:

- volta ≥ `VoltaMinima(d)`;
- `sim.set` igual à `Base`;
- `setup[0]` com níveis zerados;
- `tape.frames.Count ≥ 2`.

### 8.2 Linha de pista

Na leitura, uma linha de pista só vale se:

- `Check(assinatura)` passa;
- `ms ≥ VoltaMinima`;
- versão é igual a 1.

O fantasma é conferido só quando é baixado: `|tape.Length − ms/1000| ≤ 0,05 s`, ajuste do `GhostFile` igual ao dos detalhes e FNV do tape igual ao detalhe 7. Se o fantasma falhar, a linha é marcada inválida (`valida = false`), some da tabela e o `Version` sobe.

### 8.3 Linha do geral

- `Check(assinatura)` passa.
- O número de pistas bate com os tempos maiores que 0.
- `Pontos(tempos) == score`.
- Para as linhas mostradas, o jogo faz um `LerUsuarios` por pista com os ids da tela e confere `tempos[dia] == score` daquela pista. Uma diferença de até 0, que é o caso normal, vale. Uma pista sem entrada para um tempo maior que 0 invalida a linha.
- O resultado fica guardado por (semana, steamid, pontos). Só repete se os pontos mudarem.

### 8.4 Volta mínima

`VoltaMinima(d)` é o comprimento do trilho mais curto (`LanePath.Total`) dividido pela velocidade máxima possível: `Base.vmax × Speed(escala) × melhor Top do CarSetup`, sem turbo. O jogo multiplica por 0,98 de folga. A volta real fica bem acima disso, porque o carro precisa frear nas curvas: o mínimo só barra números impossíveis.

## 9. Editor

### 9.1 `Editor/DesafiosEditor.cs`

| Menu | Faz |
|---|---|
| **Autorama > Desafios > Adicionar pista da biblioteca…** | `GenericMenu` com as pistas de `TrackLibrary` que têm `Faixas == 2`. Copia a escolhida para `Assets/Autorama/Resources/Desafios/pistas/<slug>.json` (o slug vem do nome), e ela entra no primeiro dia livre da primeira semana incompleta a partir da atual. Depois, `AssetDatabase.Refresh()`. |
| **Autorama > Desafios > Nova semana…** | Uma `EditorWindow` pequena com 7 campos de pista (lista da biblioteca + as que já estão em `Desafios/pistas`) e o trilho de cada uma. Grava a próxima semana livre. |
| **Autorama > Desafios > Gerar chaves** | Usado uma vez só. Cria um par RSA-2048 e grava a chave privada em `%USERPROFILE%/.autorama/desafios-privada.xml`, fora de qualquer repositório. Avisa para fazer backup e mostra a chave pública para colar em `DesafioEntrega.ChavePublica`. Se a privada já existe, não faz nada. |
| **Autorama > Desafios > Publicar…** | Roda o **Conferir** e para se houver erro. Depois monta o `DesafioPacote` com as semanas de `Resources/Desafios/calendario.json` a partir da semana em andamento. Pede pelo menos 4 semanas à frente; com menos, avisa. Põe só as pistas usadas, `gerado = agora`, assina com a chave privada e confere com a pública do jogo. Recusa se uma semana já aberta mudou em relação ao último publicado. Grava em `<pasta de publicação>/desafios.json`. A pasta fica em `EditorPrefs("autorama.desafios.saida")` e é o clone local do `autorama-desafios`. Não faz commit: mostra os comandos `git` para rodar. |
| **Autorama > Desafios > Conferir calendário** | Roda as conferências da seção 9.2 e escreve um relatório no Console, com um erro por linha (clicável) e um resumo no fim. |

### 9.2 Conferências

Para cada pista:

- abre, tem `Faixas == 2` e fecha (`TrackLayout`, `info.closed`);
- tem pelo menos um destaque (seção 5.1 do design);
- **corrida da IA:** `RaceSim` sem cena, IA de qualidade 150, `Desafios.Base`, 4 voltas, `StartLane` no trilho da pista. Erro se ela não completa; aviso se a melhor volta fica fora de 3 a 15 s. Com número ímpar de cruzamentos, mostra a melhor volta de cada paridade.

Para cada semana:

- tem 7 pistas, sem repetir pista;
- segue as regras de variedade (5.1);
- mostra a média da IA nas 7 pistas.

No calendário:

- semanas repetidas ou buracos;
- lista as próximas 8 semanas, incluindo as que vão cair no rodízio.

O código das conferências fica numa função pública, `DesafiosEditor.Conferir() → string`, para rodar também pelo `script eval`.

## 10. Testes

### 10.1 `Editor/DesafioTeste.cs` (sem Steam, por `script eval`)

| Teste | Confere |
|---|---|
| `Semana` | 2026-12-28 → `2026W53`; 2027-01-03 → `2026W53`; 2027-01-04 → `2027W01`; `Inicio(Semana(x)) ≤ x < Inicio + 7d` |
| `DiasAbertos` | segunda 00:00 → 1; domingo 23:59 → 7 |
| `Entrega` | envelope assinado com uma chave de teste passa; mudar 1 caractere em `dados` derruba; `gerado` menor que o da cópia é recusado; pacote sem uma pista da semana é recusado |
| `Ordem` | a semana do pacote ganha da reserva, que ganha do rodízio |
| `Rodizio` | semana fora do calendário dá 7 pistas, sempre as mesmas, e semanas vizinhas não repetem a sequência |
| `Pontos` | 7 pistas com média 12.431 → 12431; 6 pistas com 11.000 → 10011000; ordem: (7, 13 s) < (6, 1 s) |
| `Pack` | `Unpack(Pack(x)) == x` nos dois placares |
| `Sign` | assinatura válida passa; mudar 1 ms, o ajuste ou o steamid derruba |
| `Fantasma` | `GhostFile` com tape de 12,0 s declarado como 11,5 é recusado |
| `StartLane` | pista com cruzamento: largando no trilho 2, a 1ª volta começa no 2 e a 2ª no 1; IA de qualidade 150 completa 4 voltas |
| `VoltaMinima` | menor que a melhor volta da IA de qualidade 200 em todas as pistas do calendário |
| `GhostStore` | identidade com `|` grava e lê; a identidade da corrida livre continua no mesmo arquivo de antes |

### 10.2 `Editor/SteamDesafioTest.cs` (Spacewar, com a Steam aberta)

Usa uma semana falsa (`Desafios.Agora` = 2020-01-06, placar `desafio-2020W02-…`) para não sujar placares reais. Os passos:

1. Envia uma volta com fantasma.
2. Lê `LerEu` e confere o tempo, os detalhes e o `ugc` diferente de 0.
3. Baixa o fantasma e confere que é igual ao enviado.
4. Envia o geral e lê de novo.
5. Roda `ConferirPremios` com o `Agora` na semana seguinte e confere que paga 1 vez e só 1 vez.

O teste faz cópia de `carteira.json` antes e devolve depois.

### 10.3 Manual

O jogo, com duas contas Steam em dois computadores. Na mesma pista, B corre contra o fantasma de A. Conferir a aba Amigos, a virada do dia (com `Desafios.Agora` trocado por um botão de teste, só com `Progresso.Teste`) e o aviso do prêmio.

## 11. Ordem de entrega

Cada passo termina com os testes do passo passando e a seção do guia atualizada.

1. **`Core/Desafios.cs` e os dados.** O calendário com 2 semanas, ou seja, 14 pistas divertidas de 2 faixas, feitas no construtor e copiadas pelo menu, e os menus do Editor. Testes de 10.1, menos `StartLane`.
2. **Entrega.** `DesafioEntrega`, os menus Gerar chaves e Publicar e o repositório `autorama-desafios` com o GitHub Pages. Primeira publicação, com as 2 semanas. Teste `Entrega` e um download de verdade pelo jogo, num build.
3. **Corrida local.** `Mode.Desafio`, `RaceSim.StartLane`, `Desafios.Base`, carro por pista, gravação no `GhostStore` com a nova identidade e as telas Week, Lock e Race, com o placar geral só local. Testes `StartLane` e `GhostStore`.
4. **`DesafioBoard`: leitura e envio.** A fila, os placares de pista e geral, Global e Amigos, os nomes, o anexo e o download do fantasma, e "correr contra". Teste de 10.2, passos 1 a 4.
5. **Conferência:** 8.1 a 8.4. Testes `Sign` e `Fantasma`.
6. **Histórico e prêmio:** `historico.json`, `desafiosPagos`, a janela do prêmio. Teste de 10.2, passo 5.
7. **Fechamento:** HUD com a diferença para o fantasma, limpeza das semanas velhas, traduções (`idiomas.js`), a seção 107 do guia, o resumo no `CLAUDE.md` (também em `AllKeys`, se entrar atalho) e o teste manual de 10.3.

## 12. Riscos

| Risco | O que fazer |
|---|---|
| Steam Cloud desligado ou sem cota no app de verdade | Sem anexo, o placar funciona sem fantasma: o botão "correr contra" fica apagado. Ligar o Cloud no Steamworks antes de lançar (seção 4.2). |
| Limite de pedidos ao placar | Fila única, cache de 30 s por tabela e histórico guardado. Abrir a aba faz no máximo 3 pedidos (top, eu, amigos) mais 7 da conferência do geral. |
| Mudança na física (`RaceSim`) | Muda os tempos, mas o placar é por semana: só a semana em andamento fica misturada. Se a física mudar, subir `Desafios.Versao`. Linhas de outra versão aparecem marcadas "versão antiga" e ficam fora do prêmio. |
| Relógio do PC errado | Não afeta: a semana e o dia vêm da hora dos servidores da Steam (`SteamUtils.GetServerRealTime`), e não do relógio do PC. O relógio do PC só é usado sem Steam, e nesse caso nada é enviado. |
| Perder a chave privada | Sem ela não dá para publicar até sair uma atualização do jogo com uma chave pública nova. Fazer backup da privada (num gerenciador de senhas) logo depois de gerar. |
| GitHub Pages fora do ar ou bloqueado | O jogo usa a última cópia válida e, sem ela, a reserva que vem no jogo. Publicar sempre 4 semanas ou mais à frente dá folga. |
| Pista do calendário que mudar de peça | A identidade muda, e o placar também. Não mexer em pista que já está numa semana passada ou em andamento: o "Conferir" avisa quando a identidade de uma semana já fechada muda (o hash fica guardado no `historico.json`). |
