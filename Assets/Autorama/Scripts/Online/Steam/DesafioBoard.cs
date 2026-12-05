using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
#if !UNITY_IOS
using Steamworks;
#endif
using UnityEngine;

namespace Autorama
{
    // Os placares do desafio semanal na Steam (seção 107): 7 de pista (melhor volta, fantasma anexado) e 1 geral por
    // semana (média). Uma fila de pedidos, um de cada vez, como o EloBoard; a tela compara Version e redesenha.
    [Serializable] public class DesafioHistLinha { public string id, nome; public int pontos; public int[] tempos; }
    [Serializable] public class DesafioHist { public string semana; public int pilotos; public List<DesafioHistLinha> top = new List<DesafioHistLinha>(); }
    [Serializable] class DesafioHistFile { public List<DesafioHist> semanas = new List<DesafioHist>(); }

    public static class DesafioBoard
    {
        public enum Scope { Global, Amigos }
        public const float Fresco = 30f, Timeout = 15f;

        public class Linha
        {
            public ulong id; public int pos, global, score;
            public int[] tempos;           // geral: os 7 tempos em ms
            public CarSetup carro; public int lane;
#if !UNITY_IOS
            public UGCHandle_t ugc = UGCHandle_t.Invalid;
            public bool TemFantasma => srvFantasma || ugc != UGCHandle_t.Invalid && ugc.m_UGCHandle != 0 && ugc.m_UGCHandle != ulong.MaxValue;
#else
            public bool TemFantasma => srvFantasma;
#endif
            public bool valida = true, eu;
            public int fnv;
            public bool srvFantasma;       // no servidor (sem Steam) o fantasma vem por /api/fantasma
            public string Nome => DesafioBoard.Nome(id);
        }

        public class Tabela
        {
            public readonly List<Linha> todas = new List<Linha>();     // como chegaram (Global: top; Amigos: todos)
            public Linha eu;                                           // a minha linha global (GlobalAroundUser)
            public int total;
            public float lida = -999f;
            public bool carregando, existe;
            public IEnumerable<Linha> Validas() { foreach (var l in todas) if (l.valida) yield return l; }
        }

        // Sem a Steam (celular, ou PC com a Steam desligada nas Opções), os placares vêm do servidor (DesafioServidor, seção 111).
        static bool Srv => !SteamBoot.Ready && DesafioServidor.Ativo;
        public static bool Available => SteamBoot.Ready || Srv && DesafioServidor.Pronto;
        public static bool TemAmigos => SteamBoot.Ready;
        public static ulong MeuId => SteamBoot.Ready ? SteamBoot.Id : DesafioServidor.MeuId;
        public static string MeuNome => SteamBoot.Ready ? SteamBoot.PersonaName : DesafioServidor.MeuNome;
        public static int Version { get; private set; }
        public static string GeralBoard(string semana) => $"desafio-{semana}-geral";

        // ---------- leitura ----------

        static readonly Dictionary<string, Tabela> tabelas = new Dictionary<string, Tabela>();

        public static Tabela Pista(DesafioDia d, Scope s) => d?.pista == null ? new Tabela() : Get(d.Board, s, d, null);
        public static Tabela Geral(string semana, Scope s) => Get(GeralBoard(semana), s, null, semana);

        static Tabela Get(string board, Scope s, DesafioDia dia, string semanaGeral)
        {
            string key = board + "#" + s;
            if (!tabelas.TryGetValue(key, out var t)) tabelas[key] = t = new Tabela();
            if (Srv) { GetSrv(key, t, s, dia, semanaGeral); return t; }
#if !UNITY_IOS
            if (Available && !t.carregando && Time.realtimeSinceStartup - t.lida > Fresco)
            {
                t.carregando = true;
                var nova = new Tabela();
                int falta = s == Scope.Global ? 2 : 1;
                void Fim()
                {
                    if (--falta > 0) return;
                    nova.lida = Time.realtimeSinceStartup;
                    tabelas[key] = nova;
                    if (semanaGeral != null) ConferirGeral(semanaGeral, nova.todas, null);
                    Version++;
                }
                if (s == Scope.Global)
                {
                    Ler(board, ELeaderboardDataRequest.k_ELeaderboardDataRequestGlobal, 1, 10, dia, semanaGeral, nova, (l, ok) => { nova.todas.AddRange(l); Fim(); });
                    Ler(board, ELeaderboardDataRequest.k_ELeaderboardDataRequestGlobalAroundUser, 0, 0, dia, semanaGeral, nova, (l, ok) => { foreach (var x in l) if (x.eu) nova.eu = x; Fim(); });
                }
                else Ler(board, ELeaderboardDataRequest.k_ELeaderboardDataRequestFriends, 0, 0, dia, semanaGeral, nova, (l, ok) => { nova.todas.AddRange(l); Fim(); });
            }
#endif
            return t;
        }

        // Servidor: top 10 e a minha linha numa chamada; o geral já vem conferido (é calculado lá dos placares de pista).
        static void GetSrv(string key, Tabela t, Scope s, DesafioDia dia, string semanaGeral)
        {
            if (!Available || t.carregando || Time.realtimeSinceStartup - t.lida <= Fresco) return;
            if (s == Scope.Amigos) { t.lida = Time.realtimeSinceStartup; t.existe = true; return; }     // o servidor não tem amigos
            t.carregando = true;
            void Fim(DesafioServidor.PlacarResp r)
            {
                var nova = new Tabela { lida = Time.realtimeSinceStartup };
                if (r == null) { t.carregando = false; t.lida = nova.lida; Version++; return; }       // tenta de novo depois do Fresco
                nova.existe = true; nova.total = r.total;
                if (r.linhas != null) foreach (var x in r.linhas) nova.todas.Add(DeSrv(x, dia));
                if (r.eu != null && !string.IsNullOrEmpty(r.eu.id)) nova.eu = DeSrv(r.eu, dia);
                tabelas[key] = nova;
                Version++;
            }
            if (dia != null) DesafioServidor.Placar(dia.Board, 10, Fim);
            else DesafioServidor.Geral(BoardsDa(semanaGeral), 10, Fim);
        }

        static string[] BoardsDa(string semana)
        {
            var b = new string[Desafios.Dias];
            for (int i = 0; i < b.Length; i++) b[i] = "";
            foreach (var d in Desafios.DaSemana(semana)) if (d.pista != null) b[d.dia] = d.Board;
            return b;
        }

        static readonly Dictionary<ulong, string> nomesSrv = new Dictionary<ulong, string>();

        static Linha DeSrv(DesafioServidor.Linha x, DesafioDia dia)
        {
            ulong.TryParse(x.id, out var id);
            var l = new Linha { id = id, global = x.pos, score = x.score, srvFantasma = x.fantasma, eu = id != 0 && id == MeuId };
            if (!string.IsNullOrEmpty(x.nome)) nomesSrv[id] = x.nome;
            if (dia != null)
            {
                var d = x.details ?? new int[0];
                var (v, carro, lane, fnv, sig) = Desafios.UnpackPista(d, d.Length);
                l.carro = carro; l.lane = lane; l.fnv = fnv;
                l.valida = v == Desafios.Versao && l.score >= Mathf.RoundToInt(Desafios.VoltaMinima(dia) * 1000f)
                           && Desafios.CheckPista(dia.semana, dia.dia, l.id, l.score, carro, lane, fnv, sig);
            }
            else
            {
                l.tempos = x.tempos != null && x.tempos.Length == Desafios.Dias ? x.tempos : new int[Desafios.Dias];
                l.valida = x.tempos != null && x.tempos.Length == Desafios.Dias && Desafios.Pontos(l.tempos) == l.score;
            }
            return l;
        }

        // Esquece o que foi lido (depois de um envio): a próxima leitura vai à Steam.
        public static void Velho(string board) { foreach (var k in new List<string>(tabelas.Keys)) if (k.StartsWith(board + "#")) tabelas[k].lida = -999f; }

#if !UNITY_IOS
        static void Ler(string board, ELeaderboardDataRequest req, int a, int b, DesafioDia dia, string semanaGeral, Tabela t, Action<List<Linha>, bool> fim)
        {
            Fila(new Job
            {
                board = board,
                start = h => cDown.Set(SteamUserStats.DownloadLeaderboardEntries(h, req, a, b)),
                down = (r, fail) =>
                {
                    var list = new List<Linha>();
                    if (!fail) { t.existe = true; t.total = SteamUserStats.GetLeaderboardEntryCount(r.m_hSteamLeaderboard); list = Entradas(r, dia, semanaGeral); }
                    fim(list, !fail);
                },
                fail = () => fim(new List<Linha>(), false),
            });
        }

        static readonly int[] det = new int[64];

        static List<Linha> Entradas(LeaderboardScoresDownloaded_t r, DesafioDia dia, string semanaGeral)
        {
            var list = new List<Linha>();
            ulong me = SteamBoot.MyId.m_SteamID;
            for (int i = 0; i < r.m_cEntryCount; i++)
            {
                if (!SteamUserStats.GetDownloadedLeaderboardEntry(r.m_hSteamLeaderboardEntries, i, out var e, det, det.Length)) continue;
                var l = new Linha { id = e.m_steamIDUser.m_SteamID, global = e.m_nGlobalRank, score = e.m_nScore, ugc = e.m_hUGC };
                l.eu = l.id == me;
                if (dia != null)
                {
                    var (v, carro, lane, fnv, sig) = Desafios.UnpackPista(det, e.m_cDetails);
                    l.carro = carro; l.lane = lane; l.fnv = fnv;
                    l.valida = v == Desafios.Versao && l.score >= Mathf.RoundToInt(Desafios.VoltaMinima(dia) * 1000f)
                               && Desafios.CheckPista(dia.semana, dia.dia, l.id, l.score, carro, lane, fnv, sig);
                }
                else
                {
                    var (v, n, tempos, sig) = Desafios.UnpackGeral(det, e.m_cDetails);
                    l.tempos = tempos ?? new int[Desafios.Dias];
                    int conta = 0; if (tempos != null) foreach (var x in tempos) if (x > 0) conta++;
                    l.valida = v == Desafios.Versao && tempos != null && n == conta && Desafios.Pontos(tempos) == l.score
                               && Desafios.CheckGeral(semanaGeral, l.id, l.score, tempos, sig) && !Recusada(semanaGeral, l);
                }
                list.Add(l);
            }
            return list;
        }
#endif

        // ---------- conferência do geral (8.3): os 7 tempos batem com os placares de pista ----------

        // semana:id:pontos → ok e quando foi conferido. Recusa não é para sempre: o placar de pista da Steam demora
        // a mostrar uma volta recém-enviada, e o geral chega antes; passado ReConfere, confere de novo.
        static readonly Dictionary<string, (bool ok, float t)> conferidas = new Dictionary<string, (bool, float)>();
        const float ReConfere = 30f;
        static string CKey(string semana, Linha l) => $"{semana}:{l.id}:{l.score}";
        static bool Recusada(string semana, Linha l) => conferidas.TryGetValue(CKey(semana, l), out var c) && !c.ok;
        static bool Conferida(string semana, Linha l) => conferidas.TryGetValue(CKey(semana, l), out var c) && (c.ok || Time.realtimeSinceStartup - c.t < ReConfere);

#if !UNITY_IOS
        public static void ConferirGeral(string semana, List<Linha> linhas, Action fim)
        {
            var falta = new List<Linha>();
            // A minha linha não passa pela conferência: os tempos são os meus fantasmas, que eu mesmo enviei.
            foreach (var l in linhas) if (l.eu && l.valida) conferidas[CKey(semana, l)] = (true, Time.realtimeSinceStartup);
            foreach (var l in linhas) if (!l.eu && (l.valida || Recusada(semana, l)) && !Conferida(semana, l)) falta.Add(l);
            if (falta.Count == 0) { fim?.Invoke(); return; }
            var dias = Desafios.DaSemana(semana);
            var ids = new CSteamID[falta.Count];
            for (int i = 0; i < falta.Count; i++) ids[i] = new CSteamID(falta[i].id);
            var achado = new Dictionary<(ulong, int), int>();
            bool falhou = false;                   // download que falhou não recusa ninguém: fica para a próxima leitura
            int pend = 0;
            void Pronto()
            {
                if (--pend > 0) return;
                foreach (var l in falta)
                {
                    bool ok = true;
                    for (int d = 0; d < Desafios.Dias; d++)
                        if (dias[d].pista != null && l.tempos[d] > 0 && (!achado.TryGetValue((l.id, d), out var ms) || ms != l.tempos[d])) ok = false;
                    if (!ok && falhou) continue;
                    conferidas[CKey(semana, l)] = (ok, Time.realtimeSinceStartup);
                    l.valida = ok;
                }
                Version++;
                fim?.Invoke();
            }
            foreach (var d in dias)
            {
                if (d.pista == null) continue;
                bool usa = false; foreach (var l in falta) if (l.tempos[d.dia] > 0) usa = true;
                if (!usa) continue;
                pend++;
                int dd = d.dia;
                Fila(new Job
                {
                    board = d.Board,
                    start = h => cDown.Set(SteamUserStats.DownloadLeaderboardEntriesForUsers(h, ids, ids.Length)),
                    down = (r, fail) =>
                    {
                        if (fail) falhou = true;
                        else foreach (var l in Entradas(r, d, null)) if (l.valida) achado[(l.id, dd)] = l.score;
                        Pronto();
                    },
                    fail = () => { falhou = true; Pronto(); },
                });
            }
            if (pend == 0) { pend = 1; Pronto(); }
        }
#endif

        // ---------- envio ----------

        public static int Ms(float lap) => Mathf.RoundToInt(lap * 1000f);

        // Volta melhor numa pista: o fantasma vai para a Remote Storage, o tempo para o placar (KeepBest) e o fantasma é
        // anexado; depois, o geral é recalculado e enviado.
        public static void EnviarVolta(DesafioDia d, GhostFile g, bool deNovo = false)
        {
            if (!Available || d?.pista == null || g == null) return;
            if (Srv) { EnviarVoltaSrv(d, g); return; }
#if !UNITY_IOS
            int ms = Ms(g.lap);
            ulong me = SteamBoot.MyId.m_SteamID;
            var up = Compacto(g);                      // o que vai para a Steam: metade das amostras (a cópia local fica inteira)
            int fnv = Desafios.Fnv(up.tape);
            var carro = g.carro.Clamped;
            var details = Desafios.PackPista(carro, g.startLane, fnv, Desafios.SignPista(d.semana, d.dia, me, ms, carro, g.startLane, fnv));
            string arquivo = $"desafio-{d.semana}-{d.dia + 1}.json";
            var bytes = Gz(Encoding.UTF8.GetBytes(JsonUtility.ToJson(up)));
            Limpar();
            // Cota cheia (o Spacewar tem só 4 KB): apaga os outros fantasmas do desafio e tenta de novo.
            bool gravou = SteamRemoteStorage.FileWrite(arquivo, bytes, bytes.Length);
            if (!gravou) { AbrirEspaco(arquivo); gravou = SteamRemoteStorage.FileWrite(arquivo, bytes, bytes.Length); }
            if (!gravou) { Debug.LogWarning("Desafio: não gravou o fantasma na Steam Cloud; o tempo vai sem fantasma"); Placar(d, g, ms, details, default, deNovo); return; }
            Fila(new Job
            {
                start = _ => cShare.Set(SteamRemoteStorage.FileShare(arquivo)),
                share = (r, fail) =>
                {
                    // Sem compartilhar (limite da Steam, rede), o tempo vai mesmo assim: os outros veem a linha sem fantasma.
                    bool ok = !fail && r.m_eResult == EResult.k_EResultOK;
                    if (!ok) Debug.LogWarning("Desafio: FileShare falhou (" + r.m_eResult + "); o tempo vai sem fantasma");
                    Placar(d, g, ms, details, ok ? r.m_hFile : default, deNovo);
                },
                fail = () => Placar(d, g, ms, details, default, deNovo),
            });
#endif
        }

#if !UNITY_IOS
        // O tempo no placar da pista (KeepBest) e, se houver, o fantasma anexado; depois o geral. deNovo: o tempo já estava
        // lá sem fantasma (semFantasma) e agora só falta anexar; o KeepBest não muda nada, e o anexo vai mesmo assim.
        static void Placar(DesafioDia d, GhostFile g, int ms, int[] details, UGCHandle_t h, bool deNovo)
        {
            bool temFantasma = h.m_UGCHandle != 0 && h != UGCHandle_t.Invalid;
            Fila(new Job
            {
                board = d.Board, create = true,
                start = b => cUp.Set(SteamUserStats.UploadLeaderboardScore(b, ELeaderboardUploadScoreMethod.k_ELeaderboardUploadScoreMethodKeepBest, ms, details, details.Length)),
                up = (u, f2) =>
                {
                    if (f2 || u.m_bSuccess == 0) return;
                    if (u.m_bScoreChanged != 0) Subiu?.Invoke(d, u.m_nGlobalRankNew);
                    if ((u.m_bScoreChanged != 0 || deNovo) && temFantasma)
                        Fila(new Job
                        {
                            board = d.Board, start = b => cUgc.Set(SteamUserStats.AttachLeaderboardUGC(b, h)),
                            ugcSet = (r, f3) =>
                            {
                                if (f3 || r.m_eResult != EResult.k_EResultOK) { g.semFantasma = true; GhostStore.Save(d.GhostKey, g); }
                                Velho(d.Board); Version++;
                            },
                        });
                    g.enviado = true;
                    g.semFantasma = !temFantasma;
                    GhostStore.Save(d.GhostKey, g);
                    Velho(d.Board);
                    EnviarGeral(d.semana);
                },
            });
        }
#endif

        // Servidor: o tempo, os detalhes assinados e o fantasma (GZip, em base64) num envio só; o geral é calculado lá.
        static void EnviarVoltaSrv(DesafioDia d, GhostFile g)
        {
            int ms = Ms(g.lap);
            var up = Compacto(g);
            int fnv = Desafios.Fnv(up.tape);
            var carro = g.carro.Clamped;
            var details = Desafios.PackPista(carro, g.startLane, fnv, Desafios.SignPista(d.semana, d.dia, MeuId, ms, carro, g.startLane, fnv));
            string gz = Convert.ToBase64String(Gz(Encoding.UTF8.GetBytes(JsonUtility.ToJson(up))));
            DesafioServidor.Volta(d.Board, ms, details, gz, (enviou, mudou, pos) =>
            {
                if (!enviou) return;                       // sem rede: fica pendente (Pendentes manda depois)
                if (mudou) Subiu?.Invoke(d, pos);
                g.enviado = true; g.semFantasma = false;
                GhostStore.Save(d.GhostKey, g);
                Velho(d.Board); Velho(GeralBoard(d.semana));
                Version++;
            });
        }

        // A volta melhor entrou no placar da pista: a posição nova no mundo (o aviso "sobe para Nº" do HUD).
        public static event Action<DesafioDia, int> Subiu;

        // A fita com uma amostra sim, outra não (a primeira e a última ficam): metade do tamanho, e o fantasma ainda
        // corre liso, porque a reprodução interpola. A fração da volta (frac) acompanha as mesmas amostras.
        public static GhostFile Compacto(GhostFile g)
        {
            var t = CarTape.FromBase64(g.tape);
            if (t == null || t.frames.Count < 4) return g;
            var f = string.IsNullOrEmpty(g.frac) ? null : Convert.FromBase64String(g.frac);
            var nt = new CarTape();
            var nf = new List<byte>();
            int n = t.frames.Count;
            for (int i = 0; i < n; i++)
            {
                if (i % 2 == 1 && i != n - 1) continue;
                nt.Add(t.frames[i]);
                if (f != null && f.Length == n * 4) for (int b = 0; b < 4; b++) nf.Add(f[i * 4 + b]);
            }
            var c = JsonUtility.FromJson<GhostFile>(JsonUtility.ToJson(g));
            c.tape = nt.ToBase64();
            c.frac = nf.Count > 0 ? Convert.ToBase64String(nf.ToArray()) : "";
            return c;
        }

#if !UNITY_IOS
        static void AbrirEspaco(string manter)
        {
            var apagar = new List<string>();
            int n = SteamRemoteStorage.GetFileCount();
            for (int i = 0; i < n; i++)
            {
                string f = SteamRemoteStorage.GetFileNameAndSize(i, out _);
                if (f != null && f.StartsWith("desafio-") && f != manter) apagar.Add(f);
            }
            foreach (var f in apagar) SteamRemoteStorage.FileDelete(f);
        }
#endif

        // O geral sai dos fantasmas locais da semana (o melhor de cada pista).
        public static int[] MeusTempos(string semana)
        {
            var t = new int[Desafios.Dias];
            foreach (var d in Desafios.DaSemana(semana))
            {
                if (d.pista == null) continue;
                var g = GhostStore.Load(d.GhostKey);
                if (g != null) t[d.dia] = Ms(g.lap);
            }
            return t;
        }

        public static void EnviarGeral(string semana)
        {
            if (!Available) return;
            if (Srv) { Velho(GeralBoard(semana)); return; }          // no servidor o geral sai dos placares de pista
#if !UNITY_IOS
            var t = MeusTempos(semana);
            int p = Desafios.Pontos(t);
            if (p <= 0) return;
            var details = Desafios.PackGeral(t, Desafios.SignGeral(semana, SteamBoot.MyId.m_SteamID, p, t));
            string b = GeralBoard(semana);
            Fila(new Job
            {
                board = b, create = true,
                start = h => cUp.Set(SteamUserStats.UploadLeaderboardScore(h, ELeaderboardUploadScoreMethod.k_ELeaderboardUploadScoreMethodForceUpdate, p, details, details.Length)),
                up = (_, __) => { Velho(b); Version++; },
            });
#endif
        }

        // Voltas da semana que ficaram sem envio (sem Steam na hora): manda agora.
        public static void Pendentes(string semana)
        {
            if (!Available) return;
            foreach (var d in Desafios.DaSemana(semana))
            {
                if (d.pista == null) continue;
                var g = GhostStore.Load(d.GhostKey);
                // Também o que subiu sem fantasma (FileShare recusado, rede): tenta compartilhar e anexar de novo.
                if (g != null && (!g.enviado || g.semFantasma)) EnviarVolta(d, g, g.enviado);
            }
        }

        // Remote Storage: apaga os fantasmas de semanas com mais de PagaSemanas.
        static bool limpo;
        public static void Limpar(bool sempre = false)
        {
            if (Srv || limpo && !sempre) return;
#if !UNITY_IOS
            limpo = true;
            string corte = Desafios.Deslocada(Desafios.Semana(Desafios.Agora()), -Desafios.PagaSemanas);
            var apagar = new List<string>();
            int n = SteamRemoteStorage.GetFileCount();
            for (int i = 0; i < n; i++)
            {
                string f = SteamRemoteStorage.GetFileNameAndSize(i, out _);
                if (f != null && f.StartsWith("desafio-") && f.Length > 15 && string.CompareOrdinal(f.Substring(8, 7), corte) < 0) apagar.Add(f);
            }
            foreach (var f in apagar) SteamRemoteStorage.FileDelete(f);
#endif
        }

        // ---------- fantasma de outro piloto ----------

        static string CachePath(DesafioDia d, ulong id) => Path.Combine(TrackLibrary.Root, "desafios", d.semana, (d.dia + 1).ToString(), id + ".json");

        public static bool Bate(GhostFile g, Linha l) =>
            g != null && Mathf.Abs(g.lap - l.score / 1000f) <= 0.002f && Desafios.Fnv(g.tape) == l.fnv
            && g.carro.Clamped.motor == l.carro.motor && g.carro.Clamped.pneu == l.carro.pneu && g.carro.Clamped.bolha == l.carro.bolha && g.carro.Clamped.chassi == l.carro.chassi
            && FitaBate(g);

        // A fita cobre a volta declarada: começa em 0 e termina em lap (mais uma amostra de folga).
        static bool FitaBate(GhostFile g)
        {
            var t = CarTape.FromBase64(g.tape);
            return t != null && t.frames.Count >= 2 && Mathf.Abs(t.Length - g.lap) <= 0.1f;
        }

        public static void Fantasma(DesafioDia d, Linha l, Action<GhostFile> pronto)
        {
            // O meu: a cópia local, inteira; noutro computador ela não existe, e vem da Steam como a de qualquer um.
            if (l.eu) { var meu = GhostStore.Load(d.GhostKey); if (meu != null && Mathf.Abs(meu.lap - l.score / 1000f) <= 0.002f) { pronto(meu); return; } }
            string p = CachePath(d, l.id);
            if (File.Exists(p)) { var g = GhostStore.FromJson(File.ReadAllText(p)); if (Bate(g, l)) { pronto(g); return; } }
            if (!Available || !l.TemFantasma) { pronto(null); return; }
            if (Srv)
            {
                DesafioServidor.Fantasma(d.Board, l.id.ToString(), b =>
                {
                    GhostFile g = null;
                    if (b != null)
                    {
                        string json = Encoding.UTF8.GetString(Gunz(b, b.Length));
                        g = GhostStore.FromJson(json);
                        if (Bate(g, l)) { Directory.CreateDirectory(Path.GetDirectoryName(p)); File.WriteAllText(p, json); }
                        else { g = null; l.valida = false; Version++; }
                    }
                    pronto(g);
                });
                return;
            }
#if UNITY_IOS
            pronto(null);
#else
            var h = l.ugc;
            Fila(new Job
            {
                start = _ => cDl.Set(SteamRemoteStorage.UGCDownload(h, 0)),
                dl = (r, fail) =>
                {
                    GhostFile g = null;
                    if (!fail && r.m_eResult == EResult.k_EResultOK && r.m_nSizeInBytes > 0)
                    {
                        var buf = new byte[r.m_nSizeInBytes];
                        int n = SteamRemoteStorage.UGCRead(h, buf, buf.Length, 0, EUGCReadAction.k_EUGCRead_ContinueReadingUntilFinished);
                        string json = Encoding.UTF8.GetString(Gunz(buf, Mathf.Max(0, n)));
                        g = GhostStore.FromJson(json);
                        if (Bate(g, l)) { Directory.CreateDirectory(Path.GetDirectoryName(p)); File.WriteAllText(p, json); }
                        else { g = null; l.valida = false; Version++; }
                    }
                    pronto(g);
                },
                fail = () => pronto(null),
            });
#endif
        }

        // O fantasma vai comprimido (GZip) para a Steam Cloud: a fita de uma volta cai a menos da metade.
        static byte[] Gz(byte[] b)
        {
            using var ms = new MemoryStream();
            using (var z = new System.IO.Compression.GZipStream(ms, System.IO.Compression.CompressionLevel.Optimal, true)) z.Write(b, 0, b.Length);
            return ms.ToArray();
        }

        static byte[] Gunz(byte[] b, int n)
        {
            if (n < 2 || b[0] != 0x1f || b[1] != 0x8b) { var r = new byte[n]; Array.Copy(b, r, n); return r; }
            using var src = new MemoryStream(b, 0, n);
            using var z = new System.IO.Compression.GZipStream(src, System.IO.Compression.CompressionMode.Decompress);
            using var dst = new MemoryStream();
            z.CopyTo(dst);
            return dst.ToArray();
        }

        // ---------- nomes ----------

#if !UNITY_IOS
        static Callback<PersonaStateChange_t> onPersona;
#endif
        static readonly Dictionary<ulong, float> pedidos = new Dictionary<ulong, float>();

        public static string Nome(ulong id)
        {
            if (!Available) return "?";
            if (Srv) return id == MeuId ? MeuNome : nomesSrv.TryGetValue(id, out var ns) ? ns : "?";
#if UNITY_IOS
            return "?";
#else
            if (id == SteamBoot.Id) return SteamBoot.PersonaName;
            onPersona ??= Callback<PersonaStateChange_t>.Create(_ => Version++);
            var c = new CSteamID(id);
            // Pede o nome; se não veio em 10 s, pede de novo.
            float now = Time.realtimeSinceStartup;
            if ((!pedidos.TryGetValue(id, out var t0) || now - t0 > 10f) && SteamFriends.RequestUserInformation(c, true)) { pedidos[id] = now; return "…"; }
            string n = SteamFriends.GetFriendPersonaName(c);
            return string.IsNullOrEmpty(n) || n == "[unknown]" ? "…" : n;
#endif
        }

        // ---------- histórico e prêmio ----------

        static DesafioHistFile hist;
        static string HistPath => Path.Combine(TrackLibrary.Root, "desafios", "historico.json");
        static readonly HashSet<string> buscando = new HashSet<string>();
        static float histT = -999f;

        public static List<DesafioHist> Historico
        {
            get
            {
                if (hist == null)
                {
                    try { hist = File.Exists(HistPath) ? JsonUtility.FromJson<DesafioHistFile>(File.ReadAllText(HistPath)) : null; } catch { hist = null; }
                    hist ??= new DesafioHistFile();
                }
                return hist.semanas;
            }
        }

        public static DesafioHist HistDe(string semana) => Historico.Find(x => x.semana == semana);

        // O nome gravado pode ser o "…" de quando a Steam ainda não tinha o nome (quem não é amigo): pede de novo e,
        // quando chega, troca no arquivo.
        public static string NomeHist(DesafioHistLinha l)
        {
            if (!Available || !ulong.TryParse(l.id, out var id)) return l.nome;
            string n = Nome(id);
            if (n == "…" || n == "?") return string.IsNullOrEmpty(l.nome) ? "…" : l.nome;
            if (n != l.nome) { l.nome = n; GravarHist(); }
            return n;
        }

        static void GravarHist()
        {
            Historico.Sort((a, b) => string.CompareOrdinal(b.semana, a.semana));
            Directory.CreateDirectory(Path.GetDirectoryName(HistPath));
            File.WriteAllText(HistPath, JsonUtility.ToJson(hist, true));
        }

        // Busca as semanas fechadas que faltam (até 5 por chamada, no máximo a cada 60 s).
        public static void AtualizarHistorico()
        {
            if (!Available || Time.realtimeSinceStartup - histT < 60f) return;
            histT = Time.realtimeSinceStartup;
            string w = Desafios.Semana(Desafios.Agora());
            int n = 0;
            for (int i = 1; i <= Desafios.PagaSemanas && n < 5; i++)
            {
                string s = Desafios.Deslocada(w, -i);
                if (HistDe(s) != null || !buscando.Add(s)) continue;
                n++;
                BuscarSemana(s);
            }
        }

        static void BuscarSemana(string s)
        {
            if (Srv)
            {
                DesafioServidor.Geral(BoardsDa(s), 20, r =>
                {
                    if (r == null) { buscando.Remove(s); return; }
                    var list = new List<Linha>();
                    if (r.linhas != null) foreach (var x in r.linhas) list.Add(DeSrv(x, null));
                    Fechar(s, list, r.total);
                });
                return;
            }
#if !UNITY_IOS
            string b = GeralBoard(s);
            var t = new Tabela();
            Fila(new Job
            {
                board = b,
                start = h => cDown.Set(SteamUserStats.DownloadLeaderboardEntries(h, ELeaderboardDataRequest.k_ELeaderboardDataRequestGlobal, 1, 20)),
                down = (r, fail) =>
                {
                    if (fail) { buscando.Remove(s); return; }
                    int total = SteamUserStats.GetLeaderboardEntryCount(r.m_hSteamLeaderboard);
                    var list = Entradas(r, null, s);
                    ConferirGeral(s, list, () => Fechar(s, list, total));
                },
                fail = () => buscando.Remove(s),
                // Placar que não existe: ninguém correu a semana.
                semPlacar = () => Fechar(s, new List<Linha>(), 0),
            });
#endif
        }

        static void Fechar(string s, List<Linha> list, int total)
        {
            buscando.Remove(s);
            var h = new DesafioHist { semana = s, pilotos = total };
            foreach (var l in list)
            {
                if (!l.valida) continue;
                if (h.top.Count >= 10) break;
                h.top.Add(new DesafioHistLinha { id = l.id.ToString(), nome = Nome(l.id), pontos = l.score, tempos = l.tempos });
            }
            Historico.RemoveAll(x => x.semana == s);
            Historico.Add(h);
            GravarHist();
            Version++;
            Premios();
        }

        // Prêmio do top 10 (seção 4.5): paga uma vez por semana, com o histórico conferido.
        public static event Action<string, int, int> Pago;      // semana, posição (1–10), moedas

        public static void Premios()
        {
            if (!Available) return;
            var D = Carteira.D;
            string me = MeuId.ToString();
            string w = Desafios.Semana(Desafios.Agora());
            bool mudou = false;
            for (int i = 1; i <= Desafios.PagaSemanas; i++)
            {
                string s = Desafios.Deslocada(w, -i);
                if (D.desafiosPagos.Contains(s)) continue;
                var h = HistDe(s);
                if (h == null) continue;
                D.desafiosPagos.Add(s);
                mudou = true;
                int pos = h.top.FindIndex(x => x.id == me);
                if (pos >= 0 && pos < Desafios.Premio.Length)
                {
                    D.moedas += Desafios.Premio[pos];
                    Pago?.Invoke(s, pos + 1, Desafios.Premio[pos]);
                }
            }
            if (mudou) Carteira.Save();
        }

        // ---------- fila ----------

#if !UNITY_IOS
        class Job
        {
            public string board; public bool create;
            public Action<SteamLeaderboard_t> start;
            public Action<LeaderboardScoresDownloaded_t, bool> down;
            public Action<LeaderboardScoreUploaded_t, bool> up;
            public Action<LeaderboardUGCSet_t, bool> ugcSet;
            public Action<RemoteStorageFileShareResult_t, bool> share;
            public Action<RemoteStorageDownloadUGCResult_t, bool> dl;
            public Action fail, semPlacar;
        }

        static readonly Queue<Job> fila = new Queue<Job>();
        static readonly Dictionary<string, SteamLeaderboard_t> boards = new Dictionary<string, SteamLeaderboard_t>();
        static readonly HashSet<string> semBoard = new HashSet<string>();
        static Job atual;
        static bool busy, finding;
        static float since;
        static CallResult<LeaderboardFindResult_t> cFind;
        static CallResult<LeaderboardScoresDownloaded_t> cDown;
        static CallResult<LeaderboardScoreUploaded_t> cUp;
        static CallResult<LeaderboardUGCSet_t> cUgc;
        static CallResult<RemoteStorageFileShareResult_t> cShare;
        static CallResult<RemoteStorageDownloadUGCResult_t> cDl;

        static void Fila(Job j) { fila.Enqueue(j); }
        public static bool Ocupado => busy || fila.Count > 0;

        static void Init()
        {
            cFind ??= CallResult<LeaderboardFindResult_t>.Create((r, f) =>
            {
                busy = false; finding = false;
                var j = atual; atual = null;
                if (j == null) return;
                if (f) { fila.Dequeue(); j.fail?.Invoke(); return; }                         // falha de rede: tenta outra hora
                if (r.m_bLeaderboardFound == 0) { semBoard.Add(j.board); fila.Dequeue(); (j.semPlacar ?? j.fail)?.Invoke(); return; }
                boards[j.board] = r.m_hSteamLeaderboard;
            });
            cDown ??= CallResult<LeaderboardScoresDownloaded_t>.Create((r, f) => Done(j => j.down?.Invoke(r, f)));
            cUp ??= CallResult<LeaderboardScoreUploaded_t>.Create((r, f) => Done(j => j.up?.Invoke(r, f)));
            cUgc ??= CallResult<LeaderboardUGCSet_t>.Create((r, f) => Done(j => j.ugcSet?.Invoke(r, f)));
            cShare ??= CallResult<RemoteStorageFileShareResult_t>.Create((r, f) => Done(j => j.share?.Invoke(r, f)));
            cDl ??= CallResult<RemoteStorageDownloadUGCResult_t>.Create((r, f) => Done(j => j.dl?.Invoke(r, f)));
        }

        static void Done(Action<Job> a)
        {
            busy = false;
            var j = atual; atual = null;
            if (j == null) return;
            try { a(j); } catch (Exception e) { Debug.LogException(e); }
        }

        // A cada quadro (RaceController.Update).
        public static void Tick()
        {
            if (Srv) { DesafioServidor.Tick(); return; }
            if (!Available) { if (fila.Count > 0 || busy) { foreach (var j in fila) j.fail?.Invoke(); fila.Clear(); busy = false; atual = null; } return; }
            if (!busy && fila.Count == 0) return;
            SteamBoot.Tick();
            if (busy && Time.realtimeSinceStartup - since > Timeout)
            {
                busy = false;
                var j = atual; atual = null;
                if (finding) { finding = false; if (fila.Count > 0 && fila.Peek() == j) fila.Dequeue(); }
                j?.fail?.Invoke();
            }
            if (busy || fila.Count == 0) return;
            Init();
            var job = fila.Peek();
            if (job.board != null && !boards.ContainsKey(job.board))
            {
                if (!job.create && semBoard.Contains(job.board)) { fila.Dequeue(); (job.semPlacar ?? job.fail)?.Invoke(); return; }
                atual = job; busy = true; finding = true; since = Time.realtimeSinceStartup;
                cFind.Set(job.create
                    ? SteamUserStats.FindOrCreateLeaderboard(job.board, ELeaderboardSortMethod.k_ELeaderboardSortMethodAscending, ELeaderboardDisplayType.k_ELeaderboardDisplayTypeTimeMilliSeconds)
                    : SteamUserStats.FindLeaderboard(job.board));
                return;
            }
            fila.Dequeue();
            if (job.create) semBoard.Remove(job.board);
            atual = job; busy = true; since = Time.realtimeSinceStartup;
            try { job.start(job.board != null ? boards[job.board] : default); }
            catch (Exception e) { busy = false; atual = null; Debug.LogException(e); job.fail?.Invoke(); }
        }
#else
        public static bool Ocupado => false;
        public static void Tick() { if (Srv) DesafioServidor.Tick(); }
#endif

        // Testes (SteamDesafioTest): começa do zero.
        public static void Zerar()
        {
#if !UNITY_IOS
            boards.Clear(); semBoard.Clear(); fila.Clear(); busy = false; atual = null;
#endif
            tabelas.Clear(); conferidas.Clear(); hist = null; buscando.Clear(); histT = -999f; nomesSrv.Clear();
        }
    }
}
