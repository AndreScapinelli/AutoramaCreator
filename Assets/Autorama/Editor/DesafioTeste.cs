using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace Autorama
{
    // Testes do desafio semanal sem Steam e sem cena (seção 107.10).
    // script eval 'return Autorama.DesafioTeste.Run();'
    public static class DesafioTeste
    {
        static StringBuilder sb;
        static int falhas;
        static void Ok(bool c, string nome) { if (!c) falhas++; sb.AppendLine((c ? "ok    " : "FALHA ") + nome); }

        public static string Run()
        {
            sb = new StringBuilder(); falhas = 0;
            var agoraAntes = Desafios.Agora;
            try
            {
                Semana(); Dias(); Pontos(); Baterias(); Pack(); Sign(); Fantasma(); Entrega(); Ordem(); Rodizio(); StartLane(); VoltaMinima(); Ghost();
            }
            catch (Exception e) { falhas++; sb.AppendLine("EXCEÇÃO " + e); }
            finally { Desafios.Agora = agoraAntes; DesafioEntrega.UsarParaTeste(null); DesafioEntrega.CarregarCopia(); }
            return $"{falhas} falhas\n" + sb;
        }

        static DateTime U(int y, int m, int d, int h = 0, int mi = 0) => new DateTime(y, m, d, h, mi, 0, DateTimeKind.Utc);

        static void Semana()
        {
            Ok(Desafios.Semana(U(2026, 12, 28)) == "2026W53", "semana 2026-12-28 = 2026W53");
            Ok(Desafios.Semana(U(2027, 1, 3)) == "2026W53", "semana 2027-01-03 = 2026W53");
            Ok(Desafios.Semana(U(2027, 1, 4)) == "2027W01", "semana 2027-01-04 = 2027W01");
            Ok(Desafios.Semana(U(2026, 11, 30)) == "2026W49", "semana 2026-11-30 = 2026W49");
            bool dentro = true;
            for (var x = U(2026, 1, 1); x < U(2028, 1, 1); x = x.AddHours(13))
            {
                var i = Desafios.Inicio(Desafios.Semana(x));
                if (!(i <= x && x < i.AddDays(7)) || i.DayOfWeek != DayOfWeek.Monday) { dentro = false; break; }
            }
            Ok(dentro, "Inicio(Semana(x)) é a segunda da semana de x (2026–2027)");
            Ok(Desafios.Deslocada("2026W52", 2) == "2027W01", "2026W52 + 2 semanas = 2027W01 (2026 tem 53)");
            Ok(Desafios.Absoluta("2024W01") == 0 && Desafios.Absoluta("2024W02") == 1, "semana absoluta");
        }

        static void Dias()
        {
            Ok(Desafios.DiasAbertos(U(2026, 11, 30, 0, 0)) == 1, "segunda 00:00 → 1 pista aberta");
            Ok(Desafios.DiasAbertos(U(2026, 12, 2, 13, 0)) == 3, "quarta → 3 pistas");
            Ok(Desafios.DiasAbertos(U(2026, 12, 6, 23, 59)) == 7, "domingo 23:59 → 7 pistas");
        }

        static void Pontos()
        {
            Ok(Desafios.Pontos(new[] { 12431, 12431, 12431, 12431, 12431, 12431, 12431 }) == 12431, "7 pistas média 12,431 → 12431");
            Ok(Desafios.Pontos(new[] { 11000, 11000, 11000, 11000, 11000, 11000, 0 }) == 10011000, "6 pistas média 11,000 → 10011000");
            Ok(Desafios.Pontos(new[] { 13000, 13000, 13000, 13000, 13000, 13000, 13000 }) < Desafios.Pontos(new[] { 1000, 1000, 1000, 1000, 1000, 1000, 0 }), "7 pistas lentas ficam à frente de 6 rápidas");
            Ok(Desafios.Pontos(new int[7]) == 0, "nenhuma pista → 0 (não envia)");
            var (n, m) = Desafios.DePontos(10011000);
            Ok(n == 6 && m == 11000, "DePontos volta pistas e média");
        }

        static void Baterias()
        {
            Ok(Desafios.CustoBateria(0) == 0 && Desafios.CustoBateria(1) == 0 && Desafios.CustoBateria(2) == 0, "as 3 primeiras baterias são grátis");
            Ok(Desafios.CustoBateria(3) == 500 && Desafios.CustoBateria(10) == 500, "da 4ª em diante, 500 moedas cada");
            Ok(Desafios.VoltasBateria == 5, "a bateria tem 5 voltas");
        }

        static void Pack()
        {
            var c = new CarSetup { motor = 2, pneu = 1, bolha = 3, chassi = 2, modelo = 1 };
            var sig = Desafios.Sign("x");
            var d = Desafios.PackPista(c, 1, 12345, sig);
            var u = Desafios.UnpackPista(d, d.Length);
            Ok(u.versao == 1 && u.carro.motor == 2 && u.carro.pneu == 1 && u.carro.bolha == 3 && u.carro.chassi == 2 && u.carro.modelo == 1 && u.lane == 1 && u.fnv == 12345 && u.sig[7] == sig[7], "pista: Unpack(Pack(x)) == x");
            var t = new[] { 1, 2, 3, 0, 5, 6, 7 };
            var g = Desafios.UnpackGeral(Desafios.PackGeral(t, sig), Desafios.DetGeral);
            Ok(g.versao == 1 && g.n == 6 && g.tempos[4] == 5 && g.tempos[3] == 0 && g.sig[0] == sig[0], "geral: Unpack(Pack(x)) == x");
            Ok(d.Length <= 64 && Desafios.DetGeral <= 64, "detalhes cabem nos 64 ints da Steam");
        }

        static void Sign()
        {
            var c = new CarSetup { motor = 1 };
            var s = Desafios.SignPista("2026W49", 2, 76561198000000001UL, 12345, c, 0, 99);
            Ok(Desafios.CheckPista("2026W49", 2, 76561198000000001UL, 12345, c, 0, 99, s), "assinatura da pista válida passa");
            Ok(!Desafios.CheckPista("2026W49", 2, 76561198000000001UL, 12344, c, 0, 99, s), "1 ms a menos derruba");
            Ok(!Desafios.CheckPista("2026W49", 2, 76561198000000002UL, 12345, c, 0, 99, s), "outro steamid derruba");
            Ok(!Desafios.CheckPista("2026W49", 2, 76561198000000001UL, 12345, new CarSetup { pneu = 1 }, 0, 99, s), "outro ajuste derruba");
            var t = new[] { 1, 2, 3, 4, 5, 6, 7 };
            var g = Desafios.SignGeral("2026W49", 5UL, Desafios.Pontos(t), t);
            Ok(Desafios.CheckGeral("2026W49", 5UL, Desafios.Pontos(t), t, g), "assinatura do geral válida passa");
            t[3] = 3;
            Ok(!Desafios.CheckGeral("2026W49", 5UL, Desafios.Pontos(t), t, g), "mexer num tempo do geral derruba");
        }

        static GhostFile FitaFalsa(float dur, CarSetup c)
        {
            var tape = new CarTape();
            for (float t = 0f; t <= dur + 1e-4f; t += 1f / 60f) tape.Add(new CarFrame { t = t, x = t, v = 10f });
            return new GhostFile { lap = dur, carro = c, tape = tape.ToBase64() };
        }

        static void Fantasma()
        {
            var c = new CarSetup { motor = 1, pneu = 2 };
            var g = FitaFalsa(12f, c);
            var l = new DesafioBoard.Linha { score = 12000, carro = c, fnv = Desafios.Fnv(g.tape) };
            Ok(DesafioBoard.Bate(g, l), "fantasma que bate com o placar passa");
            var l2 = new DesafioBoard.Linha { score = 11500, carro = c, fnv = Desafios.Fnv(g.tape) };
            Ok(!DesafioBoard.Bate(g, l2), "fita de 12,0 s declarada como 11,5 é recusada");
            var g3 = FitaFalsa(12f, c); g3.lap = 11.5f;
            var l3 = new DesafioBoard.Linha { score = 11500, carro = c, fnv = Desafios.Fnv(g3.tape) };
            Ok(!DesafioBoard.Bate(g3, l3), "fita mais longa que a volta declarada é recusada");
            var l4 = new DesafioBoard.Linha { score = 12000, carro = new CarSetup { motor = 2, pneu = 2 }, fnv = Desafios.Fnv(g.tape) };
            Ok(!DesafioBoard.Bate(g, l4), "ajuste diferente do declarado é recusado");
        }

        static (string mod, RSA rsa) ChaveTeste()
        {
            var rsa = new RSACryptoServiceProvider(2048);
            return (Convert.ToBase64String(rsa.ExportParameters(false).Modulus), rsa);
        }

        static DesafioPacote PacoteTeste(long gerado, string semana, string[] ids)
        {
            var p = new DesafioPacote { gerado = gerado };
            var w = new DesafioSemana { semana = semana };
            foreach (var id in ids) w.pistas.Add(new DesafioPista { pista = id });
            p.semanas.Add(w);
            foreach (var id in new HashSet<string>(ids))
            {
                var t = Resources.Load<TextAsset>(Desafios.PistasReserva + id);
                p.pistas.Add(new DesafioPistaJson { id = id, json = t.text });
            }
            return p;
        }

        static void Entrega()
        {
            var (mod, rsa) = ChaveTeste();
            using (rsa)
            {
                var ids = new[] { "retao-e-grampo", "ferradura", "cotovelos", "ziguezague", "funil-em-s", "duplo-loop", "grande-final" };
                string dados = JsonUtility.ToJson(PacoteTeste(1000, "2030W10", ids));
                string env = JsonUtility.ToJson(new DesafioEnvelope { dados = dados, assinatura = DesafiosEditor.Assinar(dados, rsa) });
                Ok(DesafioEntrega.Abrir(env, out _, mod) != null, "envelope assinado passa");
                string mexido = JsonUtility.ToJson(new DesafioEnvelope { dados = dados.Replace("2030W10", "2030W11"), assinatura = DesafiosEditor.Assinar(dados, rsa) });
                Ok(DesafioEntrega.Abrir(mexido, out var e1, mod) == null && e1 == "assinatura inválida", "mudar o pacote derruba a assinatura");
                Ok(DesafioEntrega.Abrir(env, out _, Convert.ToBase64String(new RSACryptoServiceProvider(2048).ExportParameters(false).Modulus)) == null, "outra chave pública recusa");
                var falta = PacoteTeste(1000, "2030W10", ids); falta.pistas.RemoveAt(0);
                string d2 = JsonUtility.ToJson(falta);
                Ok(DesafioEntrega.Abrir(JsonUtility.ToJson(new DesafioEnvelope { dados = d2, assinatura = DesafiosEditor.Assinar(d2, rsa) }), out var e2, mod) == null && e2.Contains("faltando"), "pacote sem uma pista da semana é recusado");
                Ok(!string.IsNullOrEmpty(DesafioEntrega.Modulo) && Convert.FromBase64String(DesafioEntrega.Modulo).Length == 256, "a chave pública do jogo tem 2048 bits");
            }
        }

        static void Ordem()
        {
            // Reserva: 2026W48 está no calendário do jogo. Um pacote com outra pista no dia 1 ganha da reserva.
            DesafioEntrega.UsarParaTeste(null);
            var r = Desafios.DaSemana("2026W48");
            Ok(r[0].id == "no-da-serra" && r[0].pista != null, "reserva: 2026W48 dia 1 = no-da-serra");
            var ids = new[] { "grande-final", "ferradura", "cotovelos", "ziguezague", "funil-em-s", "duplo-loop", "retao-e-grampo" };
            var pk = PacoteTeste(1, "2026W48", ids);
            DesafioEntrega.UsarParaTeste(pk);
            var p = Desafios.DaSemana("2026W48");
            Ok(p[0].id == "grande-final" && p[6].id == "retao-e-grampo", "o pacote publicado ganha da reserva");
            DesafioEntrega.UsarParaTeste(null);
        }

        static void Rodizio()
        {
            DesafioEntrega.UsarParaTeste(null);
            var a = Desafios.DaSemana("2031W20");
            var b = Desafios.DaSemana("2031W20");
            var c = Desafios.DaSemana("2031W21");
            bool igual = true, todas = true, vizinhaDiferente = false;
            for (int d = 0; d < 7; d++) { if (a[d].id != b[d].id) igual = false; if (a[d].pista == null) todas = false; if (a[d].id != c[d].id) vizinhaDiferente = true; }
            Ok(igual && todas, "semana fora do calendário: 7 pistas, sempre as mesmas");
            Ok(vizinhaDiferente, "semanas vizinhas do rodízio não repetem a sequência");
            Ok(Desafios.TodasPistas.Count >= 28, "rodízio com todas as pistas da reserva (" + Desafios.TodasPistas.Count + ")");
        }

        static void StartLane()
        {
            // Pista com 1 cruzamento: largando no trilho 2, a 1ª volta começa no 2 e a 2ª no 1.
            var d = Desafios.DaSemana("2026W48")[0];         // no-da-serra, 1 cruzamento
            Ok(d.odd, "no-da-serra tem número ímpar de cruzamentos");
            var s = d.pista;
            var segs = TrackLayout.Build(s.Origin, s.Pieces(), s.Tail, s.StartZ);
            largada = segs[0].a;
            UnityEngine.Random.InitState(3);
            var sim = new RaceSim(Desafios.Base(new RaceSettings()));
            sim.set.laps = 4;
            sim.SetTrack(segs, true, 2);
            sim.laneMap = new[] { 1 };
            for (int k = 0; k < sim.N; k++) { sim.present[k] = k == 0; sim.aiSkill[k] = k == 0 ? 150 : 0; }
            sim.StartRace();
            Ok(sim.cars[0].lane == 1, "carro 0 larga no trilho 2 (laneMap)");
            float off0 = Lateral(sim);
            int laps = 0; var lados = new List<float> { off0 };
            for (int i = 0; i < 60 * 120 && sim.phase != RaceSim.Phase.Done; i++)
            {
                sim.Step(1f / 60f);
                if (sim.cars[0].laps != laps) { laps = sim.cars[0].laps; lados.Add(Lateral(sim)); }
            }
            Ok(sim.phase == RaceSim.Phase.Done, "IA 150 completa 4 voltas largando no trilho 2");
            Ok(lados.Count >= 3 && Mathf.Sign(lados[0]) != Mathf.Sign(lados[1]) && Mathf.Sign(lados[1]) != Mathf.Sign(lados[2]), $"as voltas alternam o trilho ({string.Join(", ", lados.ConvertAll(x => x.ToString("0.00")))})");
            // Sem laneMap, nada muda: o carro 0 larga no trilho 1.
            var sim2 = new RaceSim(new RaceSettings());
            sim2.SetTrack(segs, true, 2);
            Ok(sim2.cars[0].lane == 0 && sim2.cars[1].lane == 1, "sem laneMap, cada carro no trilho do número");
        }

        // De que lado da linha central da pista o carro 0 está, logo depois da bandeirada: o sinal diz o trilho
        // (trilho 1 = −0,25, trilho 2 = +0,25, como em TrackMath.Lanes).
        static Pose2 largada;
        static float Lateral(RaceSim sim)
        {
            var q = sim.PathOf(0).At(sim.cars[0].s);
            var n = TrackMath.Dir(largada.heading - 90f);
            return Vector2.Dot(q.pos - largada.pos, n);
        }

        static void VoltaMinima()
        {
            bool ok = true; var sbm = new StringBuilder();
            foreach (var d in Desafios.DaSemana("2026W48"))
            {
                var i = DesafiosEditor.AnalisarPista(d.pista, true, d.trilho);
                float m = Desafios.VoltaMinima(d);
                if (!(m > 0f && m < i.volta)) { ok = false; sbm.Append($" {d.id}: mín {m:0.00} ≥ IA {i.volta:0.00}"); }
            }
            Ok(ok, "volta mínima abaixo da melhor volta da IA 150 em todas as pistas de 2026W48" + sbm);
        }

        static void Ghost()
        {
            string key = "desafio|2099W01|1|teste";
            var g = FitaFalsa(5f, default); g.startLane = 1; g.frac = "AAAA";
            GhostStore.Save(key, g);
            var r = GhostStore.Load(key);
            Ok(r != null && Mathf.Approximately(r.lap, 5f) && r.startLane == 1, "identidade com | grava e lê");
            string p = Path.Combine(TrackLibrary.Root, "fantasmas", "desafio_2099W01_1_teste.json");
            Ok(File.Exists(p), "o arquivo usa _ no lugar de |");
            if (File.Exists(p)) File.Delete(p);
            GhostStore.Save("ffff0000teste", g);
            string livre = Path.Combine(TrackLibrary.Root, "fantasmas", "ffff0000teste.json");
            Ok(File.Exists(livre), "identidade da corrida livre (hex) continua no mesmo arquivo de antes");
            if (File.Exists(livre)) File.Delete(livre);

            // Fantasma montado no tempo do líder, quando o dele não vem (seção 107).
            var dm = Desafios.DaSemana("2026W48")[5];
            var ia = RaceController.VoltaIa(dm);
            Ok(ia != null && ia.lap > Desafios.VoltaMinima(dm), $"a IA faz uma volta lançada em {dm.id} ({ia?.lap:0.000} s)");
            var fr = Convert.FromBase64String(ia.frac);
            Ok(fr.Length == CarTape.FromBase64(ia.tape).frames.Count * 4 && BitConverter.ToSingle(fr, fr.Length - 4) > 0.98f, "a fração da volta da IA vai até o fim");
            var nt = RaceController.NoTempo(ia, 5.053f);
            var tn = CarTape.FromBase64(nt.tape);
            Ok(Mathf.Abs(nt.lap - 5.053f) < 1e-4f && Mathf.Abs(tn.Length - 5.053f) < 0.02f, "no tempo do líder: a fita fecha em 5,053 s");
            Ok(nt.frac == ia.frac, "a fração da volta não muda");

            // Volta com saída de pista não gasta volta da bateria (offFree): no fundo o carro sai em toda volta.
            var segsF = TrackLayout.Build(dm.pista.Origin, dm.pista.Pieces(), dm.pista.Tail, dm.pista.StartZ);
            int contadas = 0; bool largadaFora = false;
            int Voltas(bool livre, out int saidas, out bool limpa)
            {
                var f = new RaceSim(Desafios.Base(new RaceSettings()));
                f.set.laps = 2; f.offFree = livre;
                f.SetTrack(segsF, true, 2);
                f.laneMap = new[] { dm.trilho };
                for (int k = 0; k < f.N; k++) { f.present[k] = k == 0; f.aiSkill[k] = 0; }
                f.StartRace();
                int lapsAntes = 0; limpa = false; int offsVolta = 0;
                for (int i = 0; i < 60 * 600 && f.phase != RaceSim.Phase.Done; i++)
                {
                    var c = f.cars[0];
                    // metade das voltas no fundo (sai), a outra metade com a IA 150 (limpa)
                    bool fundo = (c.laps + c.lostLaps) % 2 == 0;
                    f.aiSkill[0] = fundo ? 0 : 150;
                    if (fundo) { c.held = true; c.gas = 1f; }
                    if (c.mode == CarMode.Off) f.Reslot(0);      // o jogador recoloca o carro
                    f.Step(1f / 60f);
                    if (f.cars[0].laps + f.cars[0].lostLaps > lapsAntes) { if (lapsAntes == 0 && livre) largadaFora = f.cars[0].lapWarm && f.cars[0].laps == 0; if (f.cars[0].offs == offsVolta) limpa = true; lapsAntes = f.cars[0].laps + f.cars[0].lostLaps; offsVolta = f.cars[0].offs; }
                }
                saidas = f.cars[0].offs; contadas = f.cars[0].laps;
                return f.phase == RaceSim.Phase.Done ? f.cars[0].laps + f.cars[0].lostLaps : -1;   // voltas fechadas, contando as perdidas
            }
            int vSem = Voltas(false, out int sSem, out _);
            int vCom = Voltas(true, out int sCom, out bool limpaCom);
            Ok(vSem == 2, $"sem offFree a prova acaba em 2 voltas ({vSem}, {sSem} saídas)");
            Ok(largadaFora, "com offFree a volta da largada não conta (lapWarm)");
            Ok(vCom > 2 && limpaCom && contadas == 2, $"com offFree as voltas com saída não contam: {vCom} voltas fechadas, {contadas} contadas, limite 2 ({sCom} saídas)");
        }
    }
}
