using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace Autorama
{
    // Os desafios semanais sem a Steam (seção 111 do guia): conta anônima, hora oficial e placares no servidor Node
    // (servidor/desafios.js), pelo mesmo endereço do online (wss://x → https://x). O DesafioBoard usa isto quando a
    // Steam não está: no celular e no PC com a Steam desligada nas Opções.
    public static class DesafioServidor
    {
        [Serializable] public class Conta { public string id, segredo, nome; }
        [Serializable] public class Linha { public string id, nome; public int pos, score; public int[] details, tempos; public bool fantasma; }
        [Serializable] public class PlacarResp { public int total; public Linha[] linhas; public Linha eu; }
        [Serializable] class VoltaResp { public bool mudou; public int pos, total; }
        [Serializable] class HoraResp { public long agora; }
        [Serializable] class FantasmaResp { public string fantasma; }
        [Serializable] class ContaReq { public string nome; }
        [Serializable] class NomeReq { public string id, segredo, nome; }
        [Serializable] class GoogleReq { public string code, id, segredo; }
        [Serializable] class VoltaReq { public string id, segredo, board; public int score; public int[] details; public string fantasma; }
        [Serializable] class PlacarReq { public string board, eu; public int ate; }
        [Serializable] class GeralReq { public string[] boards; public string eu; public int ate; }
        [Serializable] class FantasmaReq { public string board, conta; }

        const string PrefServer = "autorama.online.servidor", PrefName = "autorama.online.nome", PrefSteam = "autorama.online.steam";
        public const float Timeout = 15f, TimeoutDormindo = 90f;      // o Render grátis dorme e leva perto de 1 min para acordar
        const float VoltaIntervalo = 1.1f;                            // o servidor aceita um envio por segundo por conta

        // No celular, ou no PC com a Steam desligada nas Opções (a mesma escolha do online).
        public static bool Ativo => Plataforma.Mobile || PlayerPrefs.GetInt(PrefSteam, 1) == 0;
        public static bool Pronto => Carregar() != null;
        public static ulong MeuId => Pronto && ulong.TryParse(conta.id, out var v) ? v : 0;
        public static string MeuNome => Pronto ? conta.nome : "";
        public static bool Criando { get; private set; }
        public static string Erro { get; private set; }
        public static int Version { get; private set; }

        public static string Base
        {
            get
            {
                string s = PlayerPrefs.GetString(PrefServer, "").Trim().TrimEnd('/');
                // Sem endereço nas Opções: o servidor de verdade, também no Editor (o placar é um só; o servidor local só escolhendo).
                if (s.Length == 0) s = OnlineClient.ProductionServer.Length > 0 ? OnlineClient.ProductionServer : OnlineClient.DefaultServer;
                if (s.StartsWith("wss://")) return "https://" + s.Substring(6);
                if (s.StartsWith("ws://")) return "http://" + s.Substring(5);
                return s;
            }
        }

        // ---------- conta ----------

        static Conta conta;
        static float falhou = -999f;
        const float Repetir = 20f;                                    // depois de uma falha, a próxima tentativa de criar a conta
        static bool lida;
        static string ContaPath => Path.Combine(TrackLibrary.Root, "conta.json");

        static Conta Carregar()
        {
            if (!lida)
            {
                lida = true;
                try { if (File.Exists(ContaPath)) conta = JsonUtility.FromJson<Conta>(File.ReadAllText(ContaPath)); } catch { conta = null; }
                if (conta != null && string.IsNullOrEmpty(conta.id)) conta = null;
            }
            return conta;
        }

        static string NomeOnline()
        {
            string n = PlayerPrefs.GetString(PrefName, "").Trim();
            return n.Length > 0 ? n : "Piloto " + UnityEngine.Random.Range(1000, 10000);
        }

        // Ao entrar no modo Desafio: cria a conta se não tem, acerta a hora e leva o nome do online para o placar.
        public static void Garantir()
        {
            if (!Ativo) return;
            Hora();
            if (Pronto)
            {
                string n = PlayerPrefs.GetString(PrefName, "").Trim();
                if (n.Length > 0 && n != conta.nome) Renomear(n);
                return;
            }
            if (Criando || Time.realtimeSinceStartup - falhou < Repetir) return;
            Criando = true;
            Post<Conta>("conta", new ContaReq { nome = NomeOnline() }, c =>
            {
                Criando = false;
                if (c == null || string.IsNullOrEmpty(c.id)) { falhou = Time.realtimeSinceStartup; Version++; return; }
                conta = c; lida = true;
                Directory.CreateDirectory(Path.GetDirectoryName(ContaPath));
                File.WriteAllText(ContaPath, JsonUtility.ToJson(c, true));
                if (PlayerPrefs.GetString(PrefName, "").Trim().Length == 0) PlayerPrefs.SetString(PrefName, c.nome);
                Version++;
            });
        }

        // Play Games (seção 113 do guia): o código do Google vira a conta presa ao jogador, com o nome dele.
        // A conta anônima do aparelho, se houver, é a que fica (o servidor liga as duas na primeira vez).
        public static void EntrarGoogle(string code)
        {
            if (!Ativo || string.IsNullOrEmpty(code)) return;
            var c0 = Carregar();
            Post<Conta>("google", new GoogleReq { code = code, id = c0?.id, segredo = c0?.segredo }, c =>
            {
                if (c == null || string.IsNullOrEmpty(c.id)) { Debug.LogWarning("Play Games: o servidor não aceitou o login"); return; }
                conta = c; lida = true;
                Directory.CreateDirectory(Path.GetDirectoryName(ContaPath));
                File.WriteAllText(ContaPath, JsonUtility.ToJson(c, true));
                PlayerPrefs.SetString(PrefName, c.nome);      // o nome do online e do placar passa a ser o do Google
                Version++;
            });
        }

        static void Renomear(string n)
        {
            Post<Conta>("nome", new NomeReq { id = conta.id, segredo = conta.segredo, nome = n }, r =>
            {
                if (r == null || string.IsNullOrEmpty(r.nome)) return;
                conta.nome = r.nome;
                File.WriteAllText(ContaPath, JsonUtility.ToJson(conta, true));
                Version++;
            });
        }

        // ---------- hora ----------

        static long? diferenca;            // hora do servidor − relógio do aparelho, em ms
        static float horaPedida = -999f;

        public static DateTime Agora() => DateTime.UtcNow.AddMilliseconds(diferenca ?? 0);

        static void Hora()
        {
            if (diferenca != null || Time.realtimeSinceStartup - horaPedida < 30f) return;
            horaPedida = Time.realtimeSinceStartup;
            Pedir<HoraResp>(UnityWebRequest.Get(Base + "/api/hora"), r =>
            {
                if (r == null || r.agora <= 0) return;
                diferenca = r.agora - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                Version++;
            });
        }

        // ---------- placares ----------

        public static void Placar(string board, int ate, Action<PlacarResp> fim) =>
            Post("placar", new PlacarReq { board = board, ate = ate, eu = Pronto ? conta.id : "" }, fim);

        public static void Geral(string[] boards, int ate, Action<PlacarResp> fim) =>
            Post("geral", new GeralReq { boards = boards, ate = ate, eu = Pronto ? conta.id : "" }, fim);

        // A melhor volta: fila com um envio a cada 1,1 s (Pendentes pode mandar as 7 pistas de uma vez).
        // fim(enviou, mudou, posição).
        public static void Volta(string board, int ms, int[] details, string fantasmaGz64, Action<bool, bool, int> fim)
        {
            if (!Pronto) { fim(false, false, 0); return; }
            voltas.Enqueue(() => Post<VoltaResp>("volta",
                new VoltaReq { id = conta.id, segredo = conta.segredo, board = board, score = ms, details = details, fantasma = fantasmaGz64 },
                r => { voltaOcupada = false; ultimaVolta = Time.realtimeSinceStartup; if (r == null) fim(false, false, 0); else fim(true, r.mudou, r.pos); }));
        }

        static readonly Queue<Action> voltas = new Queue<Action>();
        static bool voltaOcupada;
        static float ultimaVolta = -999f;

        public static void Tick()
        {
            if (voltaOcupada || voltas.Count == 0 || Time.realtimeSinceStartup - ultimaVolta < VoltaIntervalo) return;
            voltaOcupada = true;
            voltas.Dequeue()();
        }

        public static void Fantasma(string board, string contaId, Action<byte[]> fim) =>
            Post<FantasmaResp>("fantasma", new FantasmaReq { board = board, conta = contaId }, r =>
            {
                byte[] b = null;
                if (r != null && !string.IsNullOrEmpty(r.fantasma)) { try { b = Convert.FromBase64String(r.fantasma); } catch { b = null; } }
                fim(b);
            });

        // ---------- HTTP ----------

        static void Post<T>(string rota, object corpo, Action<T> fim) where T : class
        {
            var req = new UnityWebRequest(Base + "/api/" + rota, "POST")
            {
                uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(JsonUtility.ToJson(corpo))),
                downloadHandler = new DownloadHandlerBuffer(),
            };
            req.SetRequestHeader("Content-Type", "application/json");
            Pedir(req, fim);
        }

        static void Pedir<T>(UnityWebRequest req, Action<T> fim) where T : class
        {
            req.timeout = Mathf.RoundToInt(Base.Contains(".onrender.com") ? TimeoutDormindo : Timeout);
            var op = req.SendWebRequest();
            op.completed += _ =>
            {
                T r = null;
                try
                {
                    if (req.result == UnityWebRequest.Result.Success) { r = JsonUtility.FromJson<T>(req.downloadHandler.text); Erro = null; }
                    else Erro = req.responseCode > 0 ? "HTTP " + req.responseCode : req.error;
                }
                catch (Exception e) { Erro = e.Message; r = null; }
                req.Dispose();
                try { fim(r); } catch (Exception e) { Debug.LogException(e); }
            };
        }

        // Testes: esquece a conta lida e a hora.
        public static void Zerar() { conta = null; lida = false; diferenca = null; horaPedida = -999f; voltas.Clear(); voltaOcupada = false; Criando = false; falhou = -999f; }
    }
}
