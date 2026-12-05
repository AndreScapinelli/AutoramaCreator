#if UNITY_EDITOR && !UNITY_IOS     // iOS: sem Steamworks.NET (seção 112)
using System;
using System.IO;
using System.Text;
using System.Threading;
using UnityEngine;

namespace Autorama
{
    // O desafio semanal contra a Steam de verdade (seção 107.10.2), no Spacewar (480), numa semana falsa (2020W02)
    // para não sujar placares reais: envia volta + fantasma, lê de volta, baixa o fantasma, envia o geral e confere o
    // prêmio (paga uma vez só). Precisa da Steam aberta e logada. Faz cópia da carteira e do histórico e devolve.
    // script eval 'Autorama.SteamDesafioTest.Run(); return Autorama.SteamDesafioTest.Last;'
    public static class SteamDesafioTest
    {
        public static string Last = "";
        static readonly StringBuilder report = new StringBuilder();
        static void Check(bool ok, string what) { if (!ok) throw new Exception("FALHOU: " + what); report.AppendLine("ok  " + what); }

        static bool WaitFor(Func<bool> done, float seconds = 20f)
        {
            var end = DateTime.UtcNow.AddSeconds(seconds);
            while (DateTime.UtcNow < end)
            {
                SteamBoot.Tick();
                DesafioBoard.Tick();
                if (done()) return true;
                Thread.Sleep(20);
            }
            return false;
        }

        static GhostFile Fita(float dur)
        {
            var tape = new CarTape();
            // 10 Hz: o Spacewar tem só 4 KB de Steam Cloud (o app de verdade tem a cota que o Steamworks definir).
            for (float t = 0f; t < dur - 1e-4f; t += 0.1f) tape.Add(new CarFrame { t = t, x = t, v = 10f });
            tape.Add(new CarFrame { t = dur, x = dur, v = 10f });
            return new GhostFile { lap = dur, carro = new CarSetup { motor = 1, pneu = 2 }, tape = tape.ToBase64(), startLane = 0, frac = "" };
        }

        public static void Run()
        {
            report.Clear();
            var agora = Desafios.Agora;
            string carteira = Path.Combine(TrackLibrary.Root, "carteira.json"), carteiraBak = carteira + ".bak-teste";
            string hist = Path.Combine(TrackLibrary.Root, "desafios", "historico.json"), histBak = hist + ".bak-teste";
            DesafioDia d = null;
            try
            {
                if (File.Exists(carteira)) File.Copy(carteira, carteiraBak, true);
                if (File.Exists(hist)) File.Copy(hist, histBak, true);
                Check(SteamBoot.Init(), "a Steam inicia" + (SteamBoot.Ready ? "" : ": " + SteamBoot.Error));
                Check(SteamBoot.AppId == SteamBoot.SpacewarAppId, $"o app é o Spacewar (480): {SteamBoot.AppId}");
                DesafioBoard.Zerar();
                Desafios.Agora = () => new DateTime(2020, 1, 8, 12, 0, 0, DateTimeKind.Utc);
                d = Desafios.DaSemana("2020W02")[0];
                Check(d.pista != null, $"pista do dia 1 de 2020W02 (rodízio): {d.id}");

                float lap = Mathf.Round(Desafios.VoltaMinima(d) * 1.6f * 1000f) / 1000f;
                var g = Fita(lap);
                GhostStore.Save(d.GhostKey, g);
                int subiu = -1;
                Action<DesafioDia, int> onSubiu = (dd, pos) => { if (dd.GhostKey == d.GhostKey) subiu = pos; };
                DesafioBoard.Subiu += onSubiu;
                DesafioBoard.EnviarVolta(d, g);
                Check(WaitFor(() => !DesafioBoard.Ocupado, 40f), "envio da volta, do fantasma e do geral terminou");
                DesafioBoard.Subiu -= onSubiu;
                // Aviso "sobe para Nº": num placar novo a cada execução (KeepBest não avisa tempo igual ao de antes).
                var dn = Desafios.DaSemana(Desafios.Deslocada("2015W01", UnityEngine.Random.Range(0, 200)))[0];
                var gn = Fita(Mathf.Round(Desafios.VoltaMinima(dn) * 1.6f * 1000f) / 1000f);
                GhostStore.Save(dn.GhostKey, gn);
                subiu = -1;
                Action<DesafioDia, int> onN = (dd, pos) => { if (dd.GhostKey == dn.GhostKey) subiu = pos; };
                DesafioBoard.Subiu += onN;
                DesafioBoard.EnviarVolta(dn, gn);
                Check(WaitFor(() => !DesafioBoard.Ocupado, 40f), "envio num placar novo terminou");
                DesafioBoard.Subiu -= onN;
                Check(subiu >= 1, $"aviso da posição nova: sobe para {subiu}º ({dn.Board})");
                File.Delete(Path.Combine(TrackLibrary.Root, "fantasmas", dn.GhostKey.Replace('|', '_') + ".json"));
                Steamworks.SteamRemoteStorage.FileDelete($"desafio-{dn.semana}-1.json");
                Check(GhostStore.Load(d.GhostKey).enviado, "o fantasma local ficou marcado como enviado");

                DesafioBoard.Tabela t = null;
                Check(WaitFor(() => { t = DesafioBoard.Pista(d, DesafioBoard.Scope.Global); return !t.carregando && t.lida > 0f; }), "leitura do placar da pista");
                int ms = DesafioBoard.Ms(lap);
                Check(t.eu != null && t.eu.score <= ms, $"a minha linha está no placar ({t.eu?.score} ≤ {ms})");
                Check(t.eu.valida, "a minha linha passa na assinatura e na volta mínima");
                Check(t.eu.TemFantasma, "o fantasma está anexado à entrada");

                // Baixa como se fosse de outro piloto (sem cache).
                var cache = Path.Combine(TrackLibrary.Root, "desafios", d.semana, "1", t.eu.id + ".json");
                if (File.Exists(cache)) File.Delete(cache);
                var outro = new DesafioBoard.Linha { id = t.eu.id, score = t.eu.score, carro = t.eu.carro, fnv = t.eu.fnv, ugc = t.eu.ugc, eu = false };
                GhostFile baixado = null; bool veio = false;
                DesafioBoard.Fantasma(d, outro, x => { baixado = x; veio = true; });
                Check(WaitFor(() => veio, 30f), "download do fantasma respondeu");
                Check(baixado != null && Mathf.Abs(baixado.lap - t.eu.score / 1000f) < 0.002f, "o fantasma baixado bate com o placar");

                // O meu, noutro computador (sem a cópia local): vem da Steam.
                var local = Path.Combine(TrackLibrary.Root, "fantasmas", d.GhostKey.Replace('|', '_') + ".json");
                var guardado = File.ReadAllText(local);
                File.Delete(local);
                if (File.Exists(cache)) File.Delete(cache);
                GhostFile meu = null; veio = false;
                DesafioBoard.Fantasma(d, t.eu, x => { meu = x; veio = true; });
                Check(WaitFor(() => veio, 30f), "o meu fantasma sem a cópia local respondeu");
                File.WriteAllText(local, guardado);
                Check(meu != null && Mathf.Abs(meu.lap - t.eu.score / 1000f) < 0.002f, "sem a cópia local, o meu fantasma vem da Steam");

                DesafioBoard.Tabela tg = null;
                Check(WaitFor(() => { tg = DesafioBoard.Geral(d.semana, DesafioBoard.Scope.Global); return !tg.carregando && tg.lida > 0f && !DesafioBoard.Ocupado; }), "leitura do placar geral");
                Check(tg.eu != null && tg.eu.valida && tg.eu.tempos[0] == t.eu.score, $"o geral tem o tempo da pista ({tg.eu?.tempos?[0]})");

                // Conferência do geral, caminho ruim: um geral de 2020W03 que diz ter um tempo na pista 1, sem entrada no
                // placar da pista. Assinado certo, mas a conferência cruzada tem que reprovar.
                Desafios.Agora = () => new DateTime(2020, 1, 15, 12, 0, 0, DateTimeKind.Utc);
                var d3 = Desafios.DaSemana("2020W03")[0];
                var g3 = Fita(Mathf.Round(Desafios.VoltaMinima(d3) * 1.7f * 1000f) / 1000f);
                g3.enviado = true;
                GhostStore.Save(d3.GhostKey, g3);
                DesafioBoard.EnviarGeral("2020W03");
                Check(WaitFor(() => !DesafioBoard.Ocupado, 30f), "geral forjado de 2020W03 enviado (sem o placar da pista)");
                DesafioBoard.Tabela t3 = null;
                Check(WaitFor(() => { t3 = DesafioBoard.Geral("2020W03", DesafioBoard.Scope.Global); return !t3.carregando && t3.lida > 0f && !DesafioBoard.Ocupado; }, 40f), "leitura do geral de 2020W03");
                var mine3 = t3.todas.Find(x => x.eu);
                Check(mine3 != null && !mine3.valida, "a conferência cruzada reprova o geral sem o tempo no placar da pista");
                File.Delete(Path.Combine(TrackLibrary.Root, "fantasmas", d3.GhostKey.Replace('|', '_') + ".json"));

                // Limpeza da Steam Cloud: fantasma de semana com mais de 8 semanas é apagado.
                var velho = Encoding.UTF8.GetBytes("x");
                Steamworks.SteamRemoteStorage.FileWrite("desafio-2019W40-1.json", velho, velho.Length);
                Check(Steamworks.SteamRemoteStorage.FileExists("desafio-2019W40-1.json"), "arquivo velho gravado na Cloud");
                DesafioBoard.Limpar(true);
                Check(!Steamworks.SteamRemoteStorage.FileExists("desafio-2019W40-1.json"), "Limpar apagou o fantasma de 2019W40");
                Check(Steamworks.SteamRemoteStorage.FileExists("desafio-2020W02-1.json"), "Limpar manteve o de 2020W02 (dentro de 8 semanas)");

                // Prêmio: na semana seguinte, 2020W02 fecha.
                Desafios.Agora = () => new DateTime(2020, 1, 15, 12, 0, 0, DateTimeKind.Utc);
                Carteira.Reload();
                Carteira.D.desafiosPagos.Remove("2020W02");
                Carteira.Save();
                if (File.Exists(hist)) File.Delete(hist);
                DesafioBoard.Zerar();
                int antes = Carteira.D.moedas, pagou = 0, pos = 0;
                Action<string, int, int> on = (s, p, m) => { if (s == "2020W02") { pagou += m; pos = p; } };
                DesafioBoard.Pago += on;
                DesafioBoard.AtualizarHistorico();
                Check(WaitFor(() => DesafioBoard.HistDe("2020W02") != null && !DesafioBoard.Ocupado, 60f), "o histórico buscou a semana fechada");
                var h = DesafioBoard.HistDe("2020W02");
                Check(h.pilotos >= 1 && h.top.Count >= 1, $"histórico: {h.pilotos} pilotos, campeão {h.top[0].nome}");
                bool noTop = h.top.FindIndex(x => x.id == SteamBoot.MyId.m_SteamID.ToString()) >= 0;
                Check(Carteira.D.desafiosPagos.Contains("2020W02"), "a semana ficou marcada como conferida");
                Check(!noTop || (pagou == Desafios.Premio[pos - 1] && Carteira.D.moedas == antes + pagou), $"prêmio pago ({pos}º, +{pagou})");
                DesafioBoard.Premios();
                Check(Carteira.D.moedas == antes + pagou, "conferir de novo não paga outra vez");
                DesafioBoard.Pago -= on;
                Last = "OK\n" + report;
            }
            catch (Exception e) { Last = (e is NullReferenceException ? e.ToString() : e.Message) + "\n" + report; }
            finally
            {
                Desafios.Agora = agora;
                if (File.Exists(carteiraBak)) { File.Copy(carteiraBak, carteira, true); File.Delete(carteiraBak); Carteira.Reload(); }
                if (File.Exists(histBak)) { File.Copy(histBak, hist, true); File.Delete(histBak); } else if (File.Exists(hist)) File.Delete(hist);
                DesafioBoard.Zerar();
                if (SteamBoot.Ready) Steamworks.SteamRemoteStorage.FileDelete("desafio-2020W02-1.json");
                if (d != null) { var p = Path.Combine(TrackLibrary.Root, "fantasmas", d.GhostKey.Replace('|', '_') + ".json"); if (File.Exists(p)) File.Delete(p); }
            }
        }
    }
}
#endif
