using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;

namespace Autorama
{
    // Testes da partida rápida (seções 62.2 e 62.3): o sorteio da Steam e a fila com vários tamanhos no mundo falso.
    // script eval 'Autorama.PartidaRapidaTeste.Run(); return Autorama.PartidaRapidaTeste.Last;'
    public static class PartidaRapidaTeste
    {
        public static string Last = "";
        static readonly StringBuilder rep = new StringBuilder();
        static void Check(bool ok, string what) { if (!ok) throw new Exception("FALHOU: " + what); rep.AppendLine("ok  " + what); }

        class P
        {
            public readonly SteamTransport t; public readonly List<NetMsg> got = new List<NetMsg>();
            public P(ILobbyBackend b) { t = new SteamTransport(b); t.Message += got.Add; t.Connect(""); }
            public NetMsg Last(string type) => got.FindLast(m => m.t == type);
        }

        static bool WaitFor(Func<bool> done, P[] ps, float seconds = 5f)
        {
            var end = DateTime.UtcNow.AddSeconds(seconds);
            while (DateTime.UtcNow < end) { foreach (var p in ps) p.t.Pump(); if (done()) return true; Thread.Sleep(5); }
            return false;
        }

        static NetStage Opt(int n, string name)
        {
            var s = TrackSave.Oval(); s.faixas = n; s.nome = name;
            return new NetStage { faixas = n, name = name, hash = Champ.TrackHash(s), json = s.ToJson(false) };
        }

        static void Queue(P p, params NetStage[] opts) => p.t.Send(new NetOut { t = "mm", on = true, name = "x", opts = new List<NetStage>(opts) });

        public static void Run()
        {
            rep.Clear();
            int keep = SteamTransport.MergeEveryMs;
            try { Sorteio(); Filas(); }
            catch (Exception e) { rep.AppendLine(e.Message); }
            finally { SteamTransport.MergeEveryMs = keep; Last = rep.ToString(); }
        }

        // Muitos sorteios com SteamIDs e códigos variados: cada posição tem de sair perto de 1/n das vezes.
        static void Sorteio()
        {
            var rnd = new Random(7);
            foreach (int n in new[] { 2, 4, 8 })
            {
                var count = new int[n]; const int T = 4000;
                for (int k = 0; k < T; k++)
                {
                    var ids = new List<ulong>(); var hs = new List<string>();
                    for (int i = 0; i < n; i++) { ids.Add(76561197960265728UL + (ulong)rnd.Next(1, 1 << 30)); hs.Add(rnd.Next().ToString("x8")); }
                    ids.Sort();
                    string code = ""; for (int i = 0; i < 6; i++) code += (char)('A' + rnd.Next(26));
                    count[SteamTransport.MatchPick(SteamTransport.MatchSeed(ids, hs, code), n)]++;
                }
                float min = 1, max = 0; foreach (int c in count) { float f = c / (float)T * n; min = Math.Min(min, f); max = Math.Max(max, f); }
                Check(min > 0.85f && max < 1.15f, $"sorteio com {n}: cada posição sai {string.Join(", ", count)} em {T}");
            }
            // Os mesmos dois jogadores e pistas, em filas (códigos) diferentes: as duas pistas saem.
            var a = new List<ulong> { 76561198000000001UL, 76561198000000002UL }; var h = new List<string> { "a34f4cb9", "81546106" };
            var seen = new int[2];
            for (int k = 0; k < 200; k++) seen[SteamTransport.MatchPick(SteamTransport.MatchSeed(a, h, "C" + k), 2)]++;
            Check(seen[0] > 60 && seen[1] > 60, $"mesmos amigos e pistas, 200 filas: {seen[0]} × {seen[1]}");
        }

        static void Filas()
        {
            SteamTransport.MergeEveryMs = 0;
            // 1) A marca 2 e 4 e cria a fila de 2 (a menor); C, só 2, entra nela e larga.
            var hub = new FakeLobbyHub();
            P a = new P(hub.NewPlayer(1001, "Ana")), c = new P(hub.NewPlayer(1003, "Caio"));
            var ps = new[] { a, c };
            Queue(a, Opt(2, "A2"), Opt(4, "A4"));
            Check(WaitFor(() => a.Last("mm")?.faixas == 2, ps), "quem marca 2 e 4 abre a fila de 2");
            Check(a.Last("mm").sizes.Count == 2, "a fila avisa os dois tamanhos marcados");
            Queue(c, Opt(2, "C2"));
            Check(WaitFor(() => a.Last("started") != null && c.Last("started") != null, ps), "fila de 2 cheia larga");
            var s = a.Last("started");
            Check(s.stages[0].faixas == 2 && (s.stages[0].name == "A2" || s.stages[0].name == "C2") && s.mm.pick == c.Last("started").mm.pick, $"pista de 2 sorteada: {s.stages[0].name}");

            // 2) A marca 2 e 4 e B só 4: A, sozinho na fila de 2, vai para a de 4 de B (B não aceita 2).
            hub = new FakeLobbyHub();
            a = new P(hub.NewPlayer(1001, "Ana")); var b = new P(hub.NewPlayer(1002, "Beto"));
            ps = new[] { a, b };
            Queue(a, Opt(2, "A2"), Opt(4, "A4"));
            Check(WaitFor(() => a.Last("mm")?.faixas == 2, ps), "A na fila de 2");
            Queue(b, Opt(4, "B4"));
            Check(WaitFor(() => a.Last("mm")?.faixas == 4 && a.Last("mm").n == 2 && b.Last("mm")?.n == 2, ps), "A vai para a fila de 4 de B: 2 de 4");
            var t = a.Last("mm").tracks;
            Check(t.Contains("A4") && t.Contains("B4"), "na fila de 4 vale a pista de 4 de A: " + string.Join(", ", t));

            // 3) B volta à fila marcando 4 e 2: entra na fila de 2 de A e larga.
            hub = new FakeLobbyHub();
            a = new P(hub.NewPlayer(1001, "Ana")); b = new P(hub.NewPlayer(1002, "Beto"));
            ps = new[] { a, b };
            Queue(b, Opt(4, "B4"));
            Check(WaitFor(() => b.Last("mm")?.faixas == 4, ps), "B na fila de 4");
            Queue(a, Opt(2, "A2"));
            Check(WaitFor(() => a.Last("mm")?.faixas == 2, ps), "A na fila de 2 (não aceita 4)");
            b.t.Send(new NetOut { t = "mm", on = false });
            Queue(b, Opt(4, "B4"), Opt(2, "B2"));
            Check(WaitFor(() => a.Last("started") != null && b.Last("started") != null, ps), "B marca 2 e 4 e vai para a fila de 2 de A: larga");
        }
    }
}
