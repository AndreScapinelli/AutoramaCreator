#if UNITY_EDITOR
using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace Autorama
{
    // O desafio semanal contra o servidor Node (seção 111), sem a Steam, numa semana falsa sorteada (2001 a 2019, porque o Postgres guarda as rodadas anteriores): cria a conta,
    // acerta a hora, envia volta + fantasma, lê o placar e o geral, baixa o fantasma e confere o prêmio (uma vez só).
    // Com o servidor rodando (cd servidor && PORT=8099 DATA_FILE=... node servidor.js):
    // script eval 'Autorama.ServidorDesafioTest.Run("ws://127.0.0.1:8099"); return "";' e depois, até sair do "rodando",
    // script eval 'return Autorama.ServidorDesafioTest.Last;'. Guarda e devolve a conta, a carteira, o histórico e as Opções.
    public static class ServidorDesafioTest
    {
        public static string Last = "";
        static readonly StringBuilder report = new StringBuilder();
        static void Check(bool ok, string what) { if (!ok) throw new Exception("FALHOU: " + what); report.AppendLine("ok  " + what); }

        static async Task<bool> WaitFor(Func<bool> done, float seconds = 20f)
        {
            var end = DateTime.UtcNow.AddSeconds(seconds);
            while (DateTime.UtcNow < end)
            {
                DesafioBoard.Tick();
                if (done()) return true;
                await Task.Delay(30);
            }
            return false;
        }

        static GhostFile Fita(float dur)
        {
            var tape = new CarTape();
            for (float t = 0f; t < dur - 1e-4f; t += 0.05f) tape.Add(new CarFrame { t = t, x = t, v = 10f });
            tape.Add(new CarFrame { t = dur, x = dur, v = 10f });
            return new GhostFile { lap = dur, carro = new CarSetup { motor = 1, pneu = 2 }, tape = tape.ToBase64(), startLane = 0, frac = "" };
        }

        static string S = "2020W02";

        public static void Run(string servidor)
        {
            Last = "rodando";
            var r = new System.Random();
            S = $"{r.Next(2001, 2020)}W{r.Next(2, 51):00}";
            report.Clear();
            _ = Corre(servidor);
        }

        static async Task Corre(string servidor)
        {
            var agora = Desafios.Agora;
            string root = TrackLibrary.Root;
            string[] guardar = { Path.Combine(root, "conta.json"), Path.Combine(root, "carteira.json"), Path.Combine(root, "desafios", "historico.json") };
            // GetString(k, null) devolve "" sem a chave: o HasKey separa "não tinha" de "vazio".
            string prefSrv = PlayerPrefs.HasKey("autorama.online.servidor") ? PlayerPrefs.GetString("autorama.online.servidor") : null;
            string prefNome = PlayerPrefs.HasKey("autorama.online.nome") ? PlayerPrefs.GetString("autorama.online.nome") : null;
            int prefSteam = PlayerPrefs.GetInt("autorama.online.steam", 1);
            DesafioDia d = null;
            try
            {
                foreach (var f in guardar) if (File.Exists(f)) File.Copy(f, f + ".bak-teste", true);
                Check(!SteamBoot.Ready, "a Steam não está ligada no Editor (senão o placar vai para ela)");
                PlayerPrefs.SetInt("autorama.online.steam", 0);
                PlayerPrefs.SetString("autorama.online.servidor", servidor);
                PlayerPrefs.SetString("autorama.online.nome", "Testador");
                if (File.Exists(guardar[0])) File.Delete(guardar[0]);
                DesafioServidor.Zerar(); DesafioBoard.Zerar();
                Check(DesafioServidor.Ativo && !DesafioBoard.Available, "sem Steam e sem conta: o servidor está ativo e o placar ainda não");

                DesafioServidor.Garantir();
                Check(await WaitFor(() => DesafioServidor.Pronto && Math.Abs((DesafioServidor.Agora() - DateTime.UtcNow).TotalSeconds) < 5, 30f), "conta criada e hora do servidor");
                Check(DesafioServidor.MeuId != 0 && DesafioServidor.MeuNome == "Testador" && File.Exists(guardar[0]), $"conta {DesafioServidor.MeuId} \"{DesafioServidor.MeuNome}\" gravada em conta.json");
                Check(DesafioBoard.Available && DesafioBoard.MeuId == DesafioServidor.MeuId, "o placar usa a conta do servidor");

                Desafios.Agora = () => Desafios.Inicio(S).AddDays(2.5);
                d = Desafios.DaSemana(S)[0];
                Check(d.pista != null, $"pista do dia 1 de {S} (rodízio): {d.id}");
                float lap = Mathf.Round(Desafios.VoltaMinima(d) * 1.6f * 1000f) / 1000f;
                var g = Fita(lap);
                GhostStore.Save(d.GhostKey, g);
                int subiu = -1;
                Action<DesafioDia, int> onSubiu = (dd, pos) => { if (dd.GhostKey == d.GhostKey) subiu = pos; };
                DesafioBoard.Subiu += onSubiu;
                DesafioBoard.EnviarVolta(d, g);
                Check(await WaitFor(() => GhostStore.Load(d.GhostKey).enviado, 30f), "volta e fantasma enviados (fantasma local marcado)");
                DesafioBoard.Subiu -= onSubiu;
                Check(subiu == 1, $"aviso da posição: sobe para {subiu}º");

                DesafioBoard.Tabela t = null;
                Check(await WaitFor(() => { t = DesafioBoard.Pista(d, DesafioBoard.Scope.Global); return !t.carregando && t.lida > 0f && t.existe; }), "leitura do placar da pista");
                int ms = DesafioBoard.Ms(lap);
                Check(t.eu != null && t.eu.score == ms && t.total == 1, $"a minha linha no placar ({t.eu?.score} = {ms}, {t.total} piloto)");
                Check(t.eu.valida && t.eu.TemFantasma && t.eu.Nome == "Testador", "assinatura e volta mínima conferem, com fantasma e nome");

                var cache = Path.Combine(root, "desafios", d.semana, "1", t.eu.id + ".json");
                if (File.Exists(cache)) File.Delete(cache);
                var outro = new DesafioBoard.Linha { id = t.eu.id, score = t.eu.score, carro = t.eu.carro, fnv = t.eu.fnv, srvFantasma = true, eu = false };
                GhostFile baixado = null; bool veio = false;
                DesafioBoard.Fantasma(d, outro, x => { baixado = x; veio = true; });
                Check(await WaitFor(() => veio, 30f), "download do fantasma respondeu");
                Check(baixado != null && Mathf.Abs(baixado.lap - lap) < 0.002f && File.Exists(cache), "o fantasma baixado bate com o placar e fica no cache");

                var amigos = DesafioBoard.Pista(d, DesafioBoard.Scope.Amigos);
                Check(amigos.existe && amigos.todas.Count == 0 && !DesafioBoard.TemAmigos, "sem Steam não há aba Amigos");

                DesafioBoard.Tabela tg = null;
                Check(await WaitFor(() => { tg = DesafioBoard.Geral(d.semana, DesafioBoard.Scope.Global); return !tg.carregando && tg.lida > 0f && tg.existe; }), "leitura do placar geral");
                Check(tg.eu != null && tg.eu.valida && tg.eu.tempos[0] == ms && tg.eu.score == Desafios.Pontos(tg.eu.tempos), $"o geral (calculado no servidor) tem o tempo da pista ({tg.eu?.tempos?[0]})");

                // Prêmio: na semana seguinte, S fecha.
                Desafios.Agora = () => Desafios.Inicio(S).AddDays(9.5);
                Carteira.Reload();
                Carteira.D.desafiosPagos.Remove(S);
                Carteira.Save();
                if (File.Exists(guardar[2])) File.Delete(guardar[2]);
                DesafioBoard.Zerar();
                int antes = Carteira.D.moedas, pagou = 0, pos = 0;
                Action<string, int, int> on = (s, p, m) => { if (s == S) { pagou += m; pos = p; } };
                DesafioBoard.Pago += on;
                DesafioBoard.AtualizarHistorico();
                Check(await WaitFor(() => DesafioBoard.HistDe(S) != null, 60f), "o histórico buscou a semana fechada");
                var h = DesafioBoard.HistDe(S);
                Check(h.pilotos == 1 && h.top.Count == 1 && h.top[0].nome == "Testador", $"histórico: {h.pilotos} piloto, campeão {h.top[0].nome}");
                Check(pos == 1 && pagou == Desafios.Premio[0] && Carteira.D.moedas == antes + pagou, $"prêmio pago ({pos}º, +{pagou})");
                DesafioBoard.Premios();
                Check(Carteira.D.moedas == antes + pagou, "conferir de novo não paga outra vez");
                DesafioBoard.Pago -= on;
                Last = "OK\n" + report;
            }
            catch (Exception e) { Last = (e is NullReferenceException ? e.ToString() : e.Message) + "\n" + report; }
            finally
            {
                Desafios.Agora = agora;
                foreach (var f in guardar)
                {
                    if (File.Exists(f + ".bak-teste")) { File.Copy(f + ".bak-teste", f, true); File.Delete(f + ".bak-teste"); }
                    else if (File.Exists(f)) File.Delete(f);
                }
                Carteira.Reload();
                if (prefSrv == null) PlayerPrefs.DeleteKey("autorama.online.servidor"); else PlayerPrefs.SetString("autorama.online.servidor", prefSrv);
                if (prefNome == null) PlayerPrefs.DeleteKey("autorama.online.nome"); else PlayerPrefs.SetString("autorama.online.nome", prefNome);
                PlayerPrefs.SetInt("autorama.online.steam", prefSteam);
                DesafioServidor.Zerar(); DesafioBoard.Zerar();
                if (d != null) { var p = Path.Combine(root, "fantasmas", d.GhostKey.Replace('|', '_') + ".json"); if (File.Exists(p)) File.Delete(p); }
                var pasta = Path.Combine(root, "desafios", S);
                if (Directory.Exists(pasta)) Directory.Delete(pasta, true);
            }
        }
    }
}
#endif
