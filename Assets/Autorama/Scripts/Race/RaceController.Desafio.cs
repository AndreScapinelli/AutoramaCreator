using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using static Autorama.BuilderPanel;

namespace Autorama
{
    // Desafio semanal (seção 107 do guia; docs/desafios.md): tela cheia por cima da mesa, como a carreira. Abas
    // Geral + 7 dias, placares Global e Amigos, histórico e prêmio; a corrida é 1 humano contra o fantasma escolhido,
    // na base da partida rápida, sem turbo, largando no trilho da pista.
    public partial class RaceController
    {
        enum DScreen { Week, Race }

        VisualElement dLayer, dWeek, dBody, dTabsRow, dRaceBar, dModal, dModalBox;
        Label dSub, dRaceInfo, dDelta, dRaceBest;
        DScreen dScreen;
        string dSemana;
        DesafioDia[] dDias;
        int dTab = -1;                                  // -1 geral, 0–6 o dia
        readonly HashSet<string> dGeralReenvio = new HashSet<string>();   // geral reenviado nesta sessão (semana:pontos)
        bool dHist;                                     // a tela do histórico
        string dHistSel;                                // semana aberta no histórico
        DesafioDia dDia;                                // a pista da corrida em andamento
        GhostFile dRival;
        CarTape dRivalTape;
        float[] dRivalFrac;
        string dRivalNome;
        int dSeenBoard = -1, dSeenEntrega = -1, dSeenSrv = -1, dAbertos;
        float dClockT;
        bool dPremioVisto;
        readonly Queue<(string semana, int pos, int moedas)> dPremios = new Queue<(string, int, int)>();
        DesafioBoard.Scope ScopeG { get => (DesafioBoard.Scope)PlayerPrefs.GetInt("autorama.desafio.scope", 0); set => PlayerPrefs.SetInt("autorama.desafio.scope", (int)value); }

        bool DesafioRacing => panel != null && panel.DesafioMode && dScreen == DScreen.Race && dDia != null;

        // ---------- montagem ----------

        void BuildDesafioUI()
        {
            dLayer = El("k-layer", panel.Root);
            dLayer.pickingMode = PickingMode.Ignore;
            dLayer.style.display = DisplayStyle.None;

            dWeek = El("k-full k-dim", dLayer);
            var box = El("k-panel d-panel", dWeek);
            var top = El("d-top", box);
            var tl = El("d-top-left", top);
            Text(L.T("DESAFIO DA SEMANA"), "k-title", tl);
            dSub = Text("", "small", tl);
            var tr = El("row d-top-right", top);
            Btn(L.T("Histórico"), () => { dHist = !dHist; dHistSel = null; DrawDesafio(); }, "btn", tr);
            Btn(L.T("Voltar (Esc)"), DesafioExit, "btn", tr);
            dTabsRow = El("tabs d-days", box);
            var sv = new ScrollView(ScrollViewMode.Vertical);
            sv.AddToClassList("d-body");
            box.Add(sv);
            dBody = sv.contentContainer;

            // Na corrida: a barra do canto com a volta ao desafio, o rival e a diferença para ele.
            dRaceBar = El("d-racebar", dLayer);
            Btn(L.T("◀ Desafio (Esc)"), DesafioStop, "btn", dRaceBar);
            dRaceInfo = Text("", "small", dRaceBar);
            dDelta = Text("", "d-delta", dRaceBar);
            dRaceBest = Text("", "small", dRaceBar);
            dLapsBox = El("d-laps", dRaceBar);

            // Prêmio: por cima de tudo (aparece também no menu inicial).
            dModal = El("d-notif", panel.Root);        // notificação no canto de cima, sem cobrir o logo nem a tela
            dModal.style.display = DisplayStyle.None;
            dModalBox = dModal;

            DesafioBoard.Pago += (s, pos, moedas) => dPremios.Enqueue((s, pos, moedas));
            DesafioBoard.Subiu += (d, pos) =>
            {
                if (!DesafioRacing || dDia.GhostKey != d.GhostKey || pos <= 0) return;
                var mine = GhostStore.Load(d.GhostKey);
                var pad = pads[0];
                pad.flash = L.F("Novo melhor! {0} · sobe para {1}º", mine != null ? Fmt(mine.lap) : "", pos);
                pad.flashRec = true; pad.flashT = 3f;
            };
            DesafioEntrega.CarregarCopia();
        }

        // ---------- entrar e sair ----------

        void DesafioEnter()
        {
            panel.HideChrome(true);
            dLayer.style.display = DisplayStyle.Flex;
            StartCoroutine(DesafioEntrega.Baixar());
            DesafioServidor.Garantir();                // sem Steam: conta no servidor, hora oficial e nome (seção 111)
            DesafioSemana();
            dHist = false; dHistSel = null;
            dTab = dAbertos - 1;
            DesafioBoard.Pendentes(dSemana);
            DesafioScreen(DScreen.Week);
        }

        // No Editor (seção 107): todos os dias abertos, ◀ ▶ trocam de semana e nenhuma volta vale (nem gasta bateria).
        static bool DEditor => Application.isEditor;
        int dEdDesloc;
        string SemanaDe(DateTime agora) => Desafios.Deslocada(Desafios.Semana(agora), DEditor ? dEdDesloc : 0);
        int AbertosDe(DateTime agora) => DEditor ? Desafios.Dias : Desafios.DiasAbertos(agora);

        void DesafioSemana()
        {
            var agora = Desafios.Agora();
            dSemana = SemanaDe(agora);
            dDias = Desafios.DaSemana(dSemana);
            dAbertos = AbertosDe(agora);
        }

        void DesafioLeave()
        {
            if (dLayer == null || dLayer.style.display == DisplayStyle.None) return;
            dLayer.style.display = DisplayStyle.None;
            dDia = null; dRival = null; dRivalTape = null;
            sim.laneMap = null; sim.offFree = false;
            sim.set = set;
            for (int k = 0; k < RaceSim.MaxCars; k++) sim.present[k] = true;
            panel.HideChrome(false);
        }

        void DesafioExit()
        {
            panel.SetMode(Mode.Build);
            panel.ShowMenu(true);
        }

        void DesafioScreen(DScreen s)
        {
            dScreen = s;
            dWeek.style.display = s == DScreen.Week ? DisplayStyle.Flex : DisplayStyle.None;
            dRaceBar.style.display = s == DScreen.Race ? DisplayStyle.Flex : DisplayStyle.None;
            topBox.style.display = RaceUI ? DisplayStyle.Flex : DisplayStyle.None;
            if (s == DScreen.Week)
            {
                // A mesa mostra a pista da aba aberta (ou a de hoje).
                var d = dDias[Mathf.Clamp(dTab < 0 ? dAbertos - 1 : dTab, 0, Desafios.Dias - 1)];
                if (d.pista != null && dTab < dAbertos) { builder.ShowTrack(d.pista); panel.FrameTrack(); }
                DrawDesafio();
            }
            if (!RaceUI) RaceUiOff();
            DrawPadHeads();
            scoreDirty = true;
        }

        // ---------- corrida ----------

        // ---------- baterias ----------

        [Serializable] class DBaterias { public List<string> keys = new List<string>(); public List<int> usadas = new List<int>(); }
        DBaterias dBat;
        static string DBatPath => Path.Combine(TrackLibrary.Root, "desafios", "baterias.json");
        bool dOficial;              // a corrida em andamento é uma bateria (vale para o placar); senão, treino
        float dFimT = -1f;
        VisualElement dLapsBox;
        readonly List<(float t, bool lost, bool warm)> dVoltas = new List<(float, bool, bool)>();   // as voltas desta bateria, na ordem
        bool dPagarArmado;
        DesafioBoard.Linha dRivalLinha;     // rival escolhido no placar (null: o 1º)
        readonly HashSet<string> dReanexo = new HashSet<string>();
        int dRivalModo;                     // 0 do placar, 1 meu melhor, 2 sem fantasma

        int Usadas(DesafioDia d)
        {
            if (dBat == null) { try { dBat = File.Exists(DBatPath) ? JsonUtility.FromJson<DBaterias>(File.ReadAllText(DBatPath)) : null; } catch { } dBat ??= new DBaterias(); }
            int i = dBat.keys.IndexOf(d.GhostKey);
            return i >= 0 ? dBat.usadas[i] : 0;
        }

        // Gasta uma bateria (e as moedas, se não for grátis). Falso: sem moedas.
        bool GastaBateria(DesafioDia d)
        {
            int u = Usadas(d), custo = Desafios.CustoBateria(u);
            if (custo > 0)
            {
                if (Carteira.D.moedas < custo) { panel.Toast(L.F("Faltam moedas: a bateria extra custa {0}.", custo)); return false; }
                Carteira.D.moedas -= custo;
                Carteira.Save();
            }
            int i = dBat.keys.IndexOf(d.GhostKey);
            if (i >= 0) dBat.usadas[i] = u + 1; else { dBat.keys.Add(d.GhostKey); dBat.usadas.Add(u + 1); }
            Directory.CreateDirectory(Path.GetDirectoryName(DBatPath));
            File.WriteAllText(DBatPath, JsonUtility.ToJson(dBat));
            return true;
        }

        // Larga com o rival escolhido: oficial gasta uma bateria; treino não grava nada.
        void Largar(DesafioDia d, bool oficial, DesafioBoard.Linha primeiro)
        {
            if (oficial && !DEditor && !GastaBateria(d)) return;
            var mine = GhostStore.Load(d.GhostKey);
            if (dRivalModo == 1 && mine != null) { DesafioRun(d, mine, L.T("você"), oficial); return; }
            var l = dRivalModo == 0 ? dRivalLinha ?? primeiro : null;
            if (l == null) { DesafioRun(d, null, null, oficial); return; }
            string nome = l.Nome;
            panel.Toast(L.F("Buscando o fantasma de {0}…", nome));
            DesafioBoard.Fantasma(d, l, g =>
            {
                if (!panel.DesafioMode) return;
                if (g == null)
                {
                    // Sem o fantasma dele (não compartilhado, rede): um fantasma montado que fecha a volta no tempo dele,
                    // sobre o meu melhor ou, sem ele, sobre uma volta da IA.
                    g = NoTempo(mine ?? VoltaIa(d), l.score / 1000f);
                    panel.Toast(g != null ? L.F("O fantasma de {0} não veio. O fantasma faz a volta no tempo dele ({1}).", nome, Desafios.Ms(l.score))
                                          : L.F("O fantasma de {0} não veio. Correndo sem fantasma.", nome));
                }
                DesafioRun(d, g, g != null ? nome : null, oficial);
            });
        }

        // A mesma volta, no tempo de outro: o tempo de cada amostra multiplicado (e a velocidade dividida) pela razão; a
        // fração da volta de cada amostra não muda, e a diferença no HUD fica certa.
        public static GhostFile NoTempo(GhostFile src, float lap)
        {
            if (src == null || src.lap <= 0f || lap <= 0f) return null;
            var t = CarTape.FromBase64(src.tape);
            if (t == null || t.frames.Count < 2) return null;
            float k = lap / src.lap;
            var nt = new CarTape();
            foreach (var f in t.frames) { var x = f; x.t *= k; x.v /= k; nt.Add(x); }
            var g = JsonUtility.FromJson<GhostFile>(JsonUtility.ToJson(src));
            g.lap = lap; g.tape = nt.ToBase64(); g.enviado = false; g.semFantasma = false;
            return g;
        }

        // Uma volta lançada da IA 150 na base do desafio, sem cena, largando no trilho da pista; numa pista com número
        // ímpar de cruzamentos, a 3ª volta, que começa no mesmo trilho da 1ª. Semente fixa: sempre a mesma volta.
        public static GhostFile VoltaIa(DesafioDia d)
        {
            if (d?.pista == null) return null;
            var s = d.pista;
            List<Segment> segs;
            try { segs = TrackLayout.Build(s.Origin, s.Pieces(), s.Tail, s.StartZ); } catch { return null; }
            var sim = new RaceSim(Desafios.Base(new RaceSettings()));
            int alvo = d.odd ? 3 : 2;
            sim.set.laps = alvo;
            sim.SetTrack(segs, true, 2);
            if (!sim.Ready) return null;
            sim.laneMap = new[] { d.trilho };
            for (int k = 0; k < sim.N; k++) { sim.present[k] = k == 0; sim.aiSkill[k] = k == 0 ? 150 : 0; }
            var rec = new RaceRecorder();
            var log = new List<(float t, float d)>();
            float t0 = -1f, t1 = -1f;
            sim.LapDone += (k, lap) => { if (k == 0 && sim.cars[0].laps == alvo) { t1 = sim.t; t0 = sim.t - lap; } };
            var keep = UnityEngine.Random.state;
            UnityEngine.Random.InitState(4321);
            try
            {
                sim.StartRace();
                for (int i = 0; i < 60 * 180 && t1 < 0f; i++)
                {
                    sim.Step(1f / 60f);
                    rec.Sample(sim, true);
                    log.Add((sim.t, sim.Dist(0)));
                }
            }
            finally { UnityEngine.Random.state = keep; }
            if (t1 < 0f) return null;
            var tape = rec.tapes[0].Slice(t0, t1);
            if (tape.frames.Count < 2) return null;
            var frac = new float[tape.frames.Count];
            for (int i = 0; i < frac.Length; i++)
            {
                float ti = t0 + tape.frames[i].t, dd = log[log.Count - 1].d;
                for (int j = 1; j < log.Count; j++) if (log[j].t >= ti) { var a = log[j - 1]; var b = log[j]; dd = Mathf.Lerp(a.d, b.d, b.t > a.t ? (ti - a.t) / (b.t - a.t) : 1f); break; }
                frac[i] = Mathf.Clamp01(dd - (alvo - 1));
            }
            return new GhostFile { lap = t1 - t0, lane = d.trilho, startLane = d.trilho, vmax = sim.set.vmax, grip = sim.set.grip, ramp = sim.set.ramp, tape = tape.ToBase64(), frac = FracTo(frac) };
        }

        void DesafioRun(DesafioDia d, GhostFile rival, string rivalNome, bool oficial)
        {
            if (d?.pista == null) return;
            dOficial = oficial; dFimT = -1f;
            dDia = d; dRival = rival; dRivalNome = rivalNome;
            dRivalTape = rival != null ? CarTape.FromBase64(rival.tape) : null;
            dRivalFrac = rival != null ? FracFrom(rival.frac) : null;
            sim.set = Desafios.Base(set);
            sim.set.laps = oficial ? d.voltas : 999;
            sim.offFree = oficial;
            dVoltas.Clear(); dLapsBox.Clear();
            sim.cutoff = null;
            for (int k = 0; k < RaceSim.MaxCars; k++) { sim.present[k] = k == 0; sim.aiSkill[k] = 0; sim.aiStyle[k] = 0; }
            var carro = CarroDe(d); carro.nitro = 0;
            sim.setup[0] = carro;
            sim.laneMap = new[] { d.trilho };
            builder.ShowTrack(d.pista);
            ApplyCameraSettings();
            sim.Reset();
            dLog.Clear();
            DesafioScreen(DScreen.Race);
            StartRace();
        }

        void DesafioStop()
        {
            sim.Reset();
            dLog.Clear();
            DesafioScreen(DScreen.Week);
        }

        // ---------- carro por pista ----------

        [Serializable] class DCarros { public List<string> keys = new List<string>(); public List<CarSetup> carros = new List<CarSetup>(); }
        DCarros dCarros;
        static string DCarrosPath => Path.Combine(TrackLibrary.Root, "desafios", "carros.json");

        CarSetup CarroDe(DesafioDia d)
        {
            if (dCarros == null) { try { dCarros = File.Exists(DCarrosPath) ? JsonUtility.FromJson<DCarros>(File.ReadAllText(DCarrosPath)) : null; } catch { } dCarros ??= new DCarros(); }
            int i = dCarros.keys.IndexOf(d.GhostKey);
            return i >= 0 ? dCarros.carros[i].Clamped : default;
        }

        void SalvaCarro(DesafioDia d, CarSetup c)
        {
            CarroDe(d);
            c = c.Clamped; c.nitro = 0;
            if (!Progresso.ModelOk(c.bolha, c.modelo)) c.modelo = 0;
            int i = dCarros.keys.IndexOf(d.GhostKey);
            if (i >= 0) dCarros.carros[i] = c; else { dCarros.keys.Add(d.GhostKey); dCarros.carros.Add(c); }
            Directory.CreateDirectory(Path.GetDirectoryName(DCarrosPath));
            File.WriteAllText(DCarrosPath, JsonUtility.ToJson(dCarros));
            DrawDesafio();
        }

        // ---------- fantasma: gravação e diferença ----------

        readonly List<(float t, float d)> dLog = new List<(float, float)>();

        static string FracTo(float[] f)
        {
            var b = new byte[f.Length * 4];
            Buffer.BlockCopy(f, 0, b, 0, b.Length);
            return Convert.ToBase64String(b);
        }

        static float[] FracFrom(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            try { var b = Convert.FromBase64String(s); var f = new float[b.Length / 4]; Buffer.BlockCopy(b, 0, f, 0, f.Length * 4); return f; }
            catch { return null; }
        }

        float LogDist(float t)
        {
            if (dLog.Count == 0) return 0f;
            int lo = 0, hi = dLog.Count - 1;
            if (t <= dLog[0].t) return dLog[0].d;
            if (t >= dLog[hi].t) return dLog[hi].d;
            while (hi - lo > 1) { int m = (lo + hi) >> 1; if (dLog[m].t <= t) lo = m; else hi = m; }
            float e = (t - dLog[lo].t) / Mathf.Max(1e-6f, dLog[hi].t - dLog[lo].t);
            return Mathf.Lerp(dLog[lo].d, dLog[hi].d, e);
        }

        // Do GhostTick, depois do passo: grava a volta melhor da pista no GhostStore e manda para a Steam.
        void DesafioGhostLap(int k, float t0, float t1)
        {
            if (!dOficial || DEditor) return;          // treino e Editor não vão para o placar
            if (sim.cars[k].lapLost || sim.cars[k].lapWarm) return;     // volta com saída de pista e a da largada não contam
            float lap = t1 - t0;
            var d = dDia;
            var best = GhostStore.Load(d.GhostKey);
            if (best != null && lap >= best.lap) return;
            if (lap < Desafios.VoltaMinima(d)) return;
            var tape = recorder.tapes[k].Slice(t0, t1);
            if (tape.frames.Count < 2) return;
            var c = sim.cars[k];
            float lap0 = c.cross - 1;
            var frac = new float[tape.frames.Count];
            for (int i = 0; i < frac.Length; i++) frac[i] = Mathf.Clamp01(LogDist(t0 + tape.frames[i].t) - lap0);
            var g = new GhostFile
            {
                lap = lap, date = Champ.Now, lane = d.trilho, carro = sim.setup[k], vmax = sim.set.vmax, grip = sim.set.grip, ramp = sim.set.ramp,
                tape = tape.ToBase64(), startLane = (d.trilho + (d.odd ? (c.cross - 1) % 2 : 0)) % 2, frac = FracTo(frac),
            };
            GhostStore.Save(d.GhostKey, g);
            DesafioBoard.EnviarVolta(d, g);
            var pad = pads[k];
            pad.flash = L.F("Novo melhor! {0}", Fmt(lap)) + (DesafioBoard.Available ? L.T(" · enviando…") : "");
            pad.flashRec = true; pad.flashT = 2.5f;
        }

        // A diferença para o fantasma: o instante em que ele passou pela fração da volta em que o jogador está.
        void DesafioHud()
        {
            var c = sim.cars[0];
            var mine = GhostStore.Load(dDia.GhostKey);
            int vez = Mathf.Min(c.laps + 1, dDia.voltas);     // a volta que está valendo (as perdidas não contam: laps = cross − lostLaps)
            bool largada = dOficial && c.laps + c.lostLaps == 0;     // ainda na volta da largada
            dRaceInfo.text = (largada ? L.F("BATERIA {0} · volta da largada · não conta", Usadas(dDia)) : dOficial ? L.F("BATERIA {0} · volta {1} de {2} · vale a melhor", Usadas(dDia), Mathf.Max(1, vez), dDia.voltas) : L.T("TREINO · não vale para o placar"))
                + (Plataforma.Mobile ? "" : "\n" + $"{Desafios.DiaCurto[dDia.dia]} · {dDia.Nome}" + (dRival != null ? "  ·  " + L.F("fantasma: {0} {1}", dRivalNome, Fmt(dRival.lap)) : "  ·  " + L.T("sem fantasma")));     // celular: só a linha da bateria
            dRaceBest.text = mine != null ? L.F("seu melhor {0}", Fmt(mine.lap)) : Plataforma.Mobile ? "" : L.T("sem tempo ainda");
            dDelta.text = "";
            if (dRivalTape == null || dRivalFrac == null || dRivalFrac.Length != dRivalTape.frames.Count || sim.phase != RaceSim.Phase.Running) return;
            float f = Mathf.Clamp01(sim.Dist(0) - c.cross);
            float e = sim.t - c.lapStart;
            int lo = 0, hi = dRivalFrac.Length - 1;
            if (f <= dRivalFrac[0] || e < 0.3f) return;
            while (hi - lo > 1) { int m = (lo + hi) >> 1; if (dRivalFrac[m] <= f) lo = m; else hi = m; }
            float a = dRivalFrac[lo], b = dRivalFrac[hi];
            float tg = Mathf.Lerp(dRivalTape.frames[lo].t, dRivalTape.frames[hi].t, b > a ? (f - a) / (b - a) : 0f);
            float delta = e - tg;
            dDelta.text = (delta < 0f ? "−" : "+") + Num(Mathf.Abs(delta), 3);
            dDelta.EnableInClassList("d-delta--neg", delta < 0f);
            dDelta.EnableInClassList("d-delta--pos", delta >= 0f);
        }

        // A lista das voltas na barra: tempo de cada uma, a melhor em verde e a perdida (saída de pista) riscada em vermelho.
        void DesafioVoltas()
        {
            var c = sim.cars[0];
            int feitas = c.laps + c.lostLaps;                      // voltas fechadas, contando as perdidas
            if (feitas < dVoltas.Count) { dVoltas.Clear(); dLapsBox.Clear(); }
            if (feitas <= dVoltas.Count) return;
            while (dVoltas.Count < feitas) dVoltas.Add((c.lastLap ?? 0f, dOficial && c.lapLost && !c.lapWarm, dOficial && c.lapWarm));
            var ult = dVoltas[dVoltas.Count - 1];
            if (ult.warm) { var pad = pads[0]; pad.flash = L.T("VALENDO!"); pad.flashRec = true; pad.flashT = 2.5f; panel.Toast(L.F("Valendo! A partir de agora contam as {0} voltas.", dDia.voltas)); }
            else if (ult.lost) panel.Toast(L.F("Volta perdida: saída de pista. Ela não conta para as {0} voltas.", dDia.voltas));
            float best = float.PositiveInfinity;
            foreach (var v in dVoltas) if (!v.lost && !v.warm && v.t < best) best = v.t;
            dLapsBox.Clear();
            int de = Mathf.Max(0, dVoltas.Count - 10);           // no treino as voltas não acabam: só as 10 últimas
            int n = 0;                                            // as perdidas não ganham número: a contagem é a das 5 que valem
            for (int i = 0; i < de; i++) if (!dVoltas[i].lost && !dVoltas[i].warm) n++;
            for (int i = de; i < dVoltas.Count; i++)
            {
                var v = dVoltas[i];
                if (!v.lost && !v.warm) n++;
                string txt = v.warm ? L.T("Largada") + "   " + Fmt(v.t) + "   " + L.T("não conta")
                           : (v.lost ? "✗" : L.F("Volta {0}", n)) + "   " + Fmt(v.t) + (v.lost ? "   " + L.T("perdida · saída de pista") : "");
                var lab = Text(txt, "small d-lap", dLapsBox);
                lab.EnableInClassList("d-lap--warm", v.warm);
                lab.EnableInClassList("d-lap--lost", v.lost);
                lab.EnableInClassList("d-lap--best", !v.lost && !v.warm && v.t == best);
            }
        }

        // ---------- quadro a quadro ----------

        void DesafioKeys()
        {
            var kb = Keyboard.current;
            if (kb == null || IsTyping || keysOpen) return;
            if (dModal.style.display == DisplayStyle.Flex) { if (kb.escapeKey.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame) PremioFechar(); return; }
            if (!panel.DesafioMode) return;
            if (!kb.escapeKey.wasPressedThisFrame) return;
            if (dScreen == DScreen.Race) DesafioStop();
            else if (dHist) { if (dHistSel != null) dHistSel = null; else dHist = false; DrawDesafio(); }
            else DesafioExit();
        }

        // Sempre (Update): rede, prêmio e, no modo, a tela.
        void DesafioAlways()
        {
            DesafioBoard.Tick();
            if (!dPremioVisto && DesafioBoard.Available) { dPremioVisto = true; DesafioBoard.Premios(); DesafioBoard.AtualizarHistorico(); }
            if (dPremios.Count > 0 && dModal.style.display != DisplayStyle.Flex && (panel.MenuOpen || panel.DesafioMode && dScreen == DScreen.Week)) PremioMostrar();
            DesafioKeys();
            Casas = panel.DesafioMode ? 3 : 2;
            if (!panel.DesafioMode) return;
            if (dScreen == DScreen.Race && dDia != null)
            {
                DesafioHud();
                DesafioVoltas();
                // Fim da bateria: as 5 voltas acabaram; um respiro e volta para a pista.
                if (dOficial && sim.phase == RaceSim.Phase.Done)
                {
                    if (dFimT < 0f) { dFimT = Time.unscaledTime; var m = GhostStore.Load(dDia.GhostKey); panel.Toast(L.F("Bateria encerrada · seu melhor nesta pista: {0}", m != null ? Fmt(m.lap) : "—")); }
                    else if (Time.unscaledTime - dFimT > 2.5f) DesafioStop();
                }
                return;
            }
            // Virada de dia ou de semana com a tela aberta; contagem a cada segundo; redesenho quando chega algo.
            if (Time.unscaledTime - dClockT > 1f)
            {
                dClockT = Time.unscaledTime;
                var agora = Desafios.Agora();
                if (SemanaDe(agora) != dSemana || AbertosDe(agora) != dAbertos) { DesafioSemana(); DrawDesafio(); }
                else
                {
                    DesafioServidor.Garantir();        // a conta não saiu (sem rede, servidor dormindo): tenta de novo (espera 20 s entre tentativas)
                    DrawSub();
                    // Placar aberto: pede de novo à Steam quando passou o Fresco; quando chega, o Version redesenha a tela.
                    if (DesafioBoard.Available && dScreen == DScreen.Week && !dHist)
                    {
                        if (dTab < 0) DesafioBoard.Geral(dSemana, ScopeG);
                        else if (dTab < dAbertos) DesafioBoard.Pista(dDias[dTab], ScopeG);
                    }
                }
            }
            if (DesafioBoard.Version != dSeenBoard || DesafioEntrega.Version != dSeenEntrega || DesafioServidor.Version != dSeenSrv)
            {
                if (DesafioServidor.Version != dSeenSrv && DesafioBoard.Available) DesafioBoard.Pendentes(dSemana);   // a conta chegou: manda as voltas guardadas
                if (DesafioEntrega.Version != dSeenEntrega || DesafioServidor.Version != dSeenSrv) DesafioSemana();
                DrawDesafio();
            }
        }

        // ---------- telas ----------

        void DrawSub()
        {
            var agora = Desafios.Agora();
            var fim = Desafios.Inicio(dSemana).AddDays(Desafios.Dias);
            string rede = !DesafioBoard.Available ? "  ·  " + (!DesafioServidor.Ativo ? L.T("sem Steam: tempos só neste computador")
                                                              : DesafioServidor.Criando ? L.T("conectando ao servidor…") : L.T("sem conexão com o servidor: tempos só neste aparelho"))
                        : DesafioEntrega.Baixando ? "  ·  " + L.T("buscando as pistas…") : "";
            dSub.text = L.F("{0} · termina em {1} · base da partida rápida · sem turbo · ajuste livre", Desafios.Mostra(dSemana), Desafios.Falta(fim - agora)) + rede;
            if (dTab >= dAbertos && dTab < Desafios.Dias)
            {
                var lab = dBody.Q<Label>("d-lock-time");
                if (lab != null) lab.text = L.F("abre em {0}", Desafios.Falta(dDias[dTab].abre - agora));
            }
        }

        void DrawDesafio()
        {
            if (dBody == null || dDias == null) return;
            dSeenBoard = DesafioBoard.Version; dSeenEntrega = DesafioEntrega.Version; dSeenSrv = DesafioServidor.Version;
            DrawSub();
            dTabsRow.Clear();
            dTabsRow.style.display = dHist ? DisplayStyle.None : DisplayStyle.Flex;
            var nomes = Desafios.DiaCurto;
            for (int i = -1; i < Desafios.Dias; i++)
            {
                int ii = i;
                string txt = i < 0 ? L.T("Geral") : nomes[i] + (i >= dAbertos ? " 🔒" : GhostStore.Load(dDias[i].GhostKey ?? "") != null && dDias[i].pista != null ? " ✓" : i == dAbertos - 1 ? " ●" : "");
                var b = Btn(txt, () => { dTab = ii; DesafioScreen(DScreen.Week); }, "tab d-day", dTabsRow);
                b.EnableInClassList("tab--on", dTab == i);
                b.EnableInClassList("d-lock", i >= dAbertos);
            }
            if (DEditor && !dHist)
            {
                Btn("◀", () => { dEdDesloc--; DesafioSemana(); DrawDesafio(); }, "tab d-day", dTabsRow);
                Btn("▶", () => { dEdDesloc++; DesafioSemana(); DrawDesafio(); }, "tab d-day", dTabsRow);
            }
            dBody.Clear();
            if (dHist) { DrawHist(); return; }
            if (dTab < 0) DrawGeral();
            else if (dTab >= dAbertos) DrawLock(dDias[dTab]);
            else DrawPista(dDias[dTab]);
        }

        VisualElement ScopeTabs(VisualElement parent)
        {
            var t = El("tabs d-scope", parent);
            foreach (var (s, name) in new[] { (DesafioBoard.Scope.Global, L.T("Global")), (DesafioBoard.Scope.Amigos, L.T("Amigos")) })
            {
                var b = Btn(name, () => { ScopeG = s; DrawDesafio(); }, "tab", t);
                b.EnableInClassList("tab--on", ScopeG == s);
                b.SetEnabled(DesafioBoard.Available && (s == DesafioBoard.Scope.Global || DesafioBoard.TemAmigos));
            }
            return t;
        }

        static VisualElement DRow(VisualElement parent, string cls = "d-row") => El(cls, parent);
        static Label DCell(VisualElement row, string text, string cls) => Text(text, "d-cell " + cls, row);

        // Geral: posição · nome · média · os 7 tempos.
        void DrawGeral()
        {
            var head = El("d-head", dBody);
            var tl = El(null, head);
            Text(L.T("GERAL · média das melhores voltas"), "k-sub", tl);
            var info = Text("", "small", tl);
            ScopeTabs(head);
            var meus = DesafioBoard.MeusTempos(dSemana);
            var (np, media) = Desafios.DePontos(Desafios.Pontos(meus));
            var scope = ScopeG;
            var tab = DesafioBoard.Available ? DesafioBoard.Geral(dSemana, scope) : null;

            var hr = DRow(dBody, "d-row d-row--head");
            DCell(hr, "#", "d-pos"); DCell(hr, L.T("Piloto"), "d-name"); DCell(hr, L.T("Média"), "d-num");
            for (int d = 0; d < Desafios.Dias; d++) DCell(hr, Desafios.DiaCurto[d], "d-num d-day-col");

            var linhas = new List<DesafioBoard.Linha>();
            if (tab != null) foreach (var l in tab.Validas()) linhas.Add(l);
            var best = new int[Desafios.Dias];
            // A minha linha usa os meus tempos daqui (os fantasmas), que podem estar à frente do que a Steam tem no geral.
            int meusPontos = Desafios.Pontos(meus);
            foreach (var l in linhas) for (int d = 0; d < Desafios.Dias; d++)
            {
                int td = l.eu ? meus[d] : l.tempos[d];
                if (td > 0 && (best[d] == 0 || td < best[d])) best[d] = td;
            }
            for (int d = 0; d < Desafios.Dias; d++) if (meus[d] > 0 && (best[d] == 0 || meus[d] < best[d])) best[d] = meus[d];
            // O geral da Steam ficou para trás (envio que se perdeu): manda de novo, uma vez por pontuação.
            var euSteam = tab?.eu;
            if (DesafioBoard.Available && scope == DesafioBoard.Scope.Global && meusPontos > 0 && tab != null && !tab.carregando && tab.lida > 0f && (euSteam == null || euSteam.score != meusPontos) && dGeralReenvio.Add(dSemana + ":" + meusPontos))
                DesafioBoard.EnviarGeral(dSemana);

            void Linha(int pos, string nome, int pontos, int[] t, bool eu, bool premio)
            {
                var r = DRow(dBody);
                r.EnableInClassList("d-me", eu);
                var (n, m) = Desafios.DePontos(pontos);
                DCell(r, pos > 0 ? pos.ToString() : "—", "d-pos");
                var nm = DCell(r, nome, "d-name");
                if (premio && pos >= 1 && pos <= Desafios.Premio.Length) DCell(r, "◎ " + Desafios.Premio[pos - 1], "d-coin");
                var mc = DCell(r, pontos > 0 ? Desafios.Ms(m) + (n < dAbertos ? "  " + L.F("{0} de {1}", n, dAbertos) : "") : "—", "d-num d-avg");
                mc.EnableInClassList("d-gray", n < dAbertos);
                for (int d = 0; d < Desafios.Dias; d++)
                {
                    int dd = d;
                    var c = DCell(r, Desafios.Ms(t[d]), "d-num d-day-col d-click");
                    c.EnableInClassList("d-best", t[d] > 0 && t[d] == best[d]);
                    if (d < dAbertos) c.RegisterCallback<ClickEvent>(_ => { dTab = dd; DesafioScreen(DScreen.Week); });
                }
            }

            bool euNaLista = false;
            int pos0 = 0;
            foreach (var l in linhas)
            {
                pos0++;
                if (scope == DesafioBoard.Scope.Global && pos0 > 10) break;
                if (l.eu) euNaLista = true;
                Linha(pos0, l.Nome, l.eu ? meusPontos : l.score, l.eu ? meus : l.tempos, l.eu, scope == DesafioBoard.Scope.Global);
            }
            if (tab != null && tab.carregando && linhas.Count == 0) Text(L.T("Carregando o placar…"), "small d-empty", dBody);
            else if (tab != null && linhas.Count == 0 && scope == DesafioBoard.Scope.Amigos) Text(L.T("Nenhum amigo correu esta semana ainda."), "small d-empty", dBody);
            if (!euNaLista)
            {
                if (linhas.Count > 0) Text("· · ·", "d-sep", dBody);
                var eu = tab?.eu;
                Linha(eu != null && eu.valida ? eu.global : 0, DesafioBoard.Available ? DesafioBoard.MeuNome : L.T("Você"), Desafios.Pontos(meus), meus, true, false);
            }
            info.text = np > 0
                ? (tab?.eu != null ? L.F("Seu lugar: {0}º de {1} · ", tab.eu.global, tab.total) : "") + L.F("média {0} · {1} de {2} pistas abertas", Desafios.Ms(media), np, dAbertos)
                : L.T("Corra as pistas abertas: a média das suas melhores voltas entra no placar geral.");
            if (scope == DesafioBoard.Scope.Global) Text(L.T("◎ moedas: o prêmio de cada posição se a semana fechasse agora. Clique num tempo para abrir a pista."), "small d-foot", dBody);
        }

        void DrawLock(DesafioDia d)
        {
            var b = El("d-lockbox", dBody);
            Text("🔒", "d-lock-icon", b);
            Text(Desafios.DiaCurto[d.dia].ToUpperInvariant(), "k-sub", b);
            Text("", "k-goal", b).name = "d-lock-time";
            Text(L.T("A pista aparece quando abre e fica aberta até o fim da semana."), "small", b);
            DrawSub();
        }

        void DrawPista(DesafioDia d)
        {
            if (d.pista == null) { Text(L.T("Esta pista não abriu (arquivo faltando). Tente de novo mais tarde."), "small d-empty", dBody); return; }
            var cols = El("d-cols", dBody);
            var card = El("d-card", cols);
            var thumb = new TrackThumb(d.pista);
            thumb.style.width = Length.Percent(100); thumb.style.height = 150;
            card.Add(thumb);
            Text($"{Desafios.DiaCurto[d.dia].ToUpperInvariant()} · {d.Nome}", "k-sub", card);
            int cruz = Champ.CrossCount(d.pista);
            Text((string.IsNullOrEmpty(d.pista.autor) ? "" : L.F("por {0} · ", d.pista.autor)) + L.F("largada no trilho {0}", d.trilho + 1)
                 + (d.odd ? " · " + L.T("cruzamento: as voltas alternam o trilho") : cruz > 0 ? " · " + L.F("{0} cruzamentos", cruz) : ""), "small", card);
            var mine = GhostStore.Load(d.GhostKey);
            var scope = ScopeG;
            var tab = DesafioBoard.Available ? DesafioBoard.Pista(d, scope) : null;
            var tg = DesafioBoard.Available ? DesafioBoard.Pista(d, DesafioBoard.Scope.Global) : null;
            Text(mine != null ? L.F("Seu melhor: {0}", Fmt(mine.lap)) + (tg?.eu != null ? L.F(" · {0}º de {1}", tg.eu.global, tg.total) : "") + (!mine.enviado && DesafioBoard.Available ? " · " + L.T("enviando…") : "")
                              : L.T("Você ainda não tem tempo nesta pista."), "small", card);

            DesafioBoard.Linha first = null;
            // O 1º do placar, com fantasma ou não (sem, a corrida monta um no tempo dele); se for eu, o meu.
            if (tg != null) foreach (var l in tg.Validas()) { first = l; break; }
            // O meu tempo está no placar sem fantasma (FileShare recusado): tenta anexar de novo, uma vez por sessão.
            if (tg?.eu != null && !tg.eu.TemFantasma && mine != null && mine.enviado && DesafioBoard.Ms(mine.lap) == tg.eu.score && dReanexo.Add(d.Board))
                { mine.semFantasma = true; GhostStore.Save(d.GhostKey, mine); DesafioBoard.EnviarVolta(d, mine, true); }
            // Rival: o escolhido no placar (padrão: o 1º), o meu melhor ou nenhum.
            var rl = dRivalModo == 0 ? dRivalLinha ?? first : null;
            string rival = dRivalModo == 1 ? (mine != null ? L.F("o seu melhor ({0})", Fmt(mine.lap)) : L.T("sem fantasma"))
                         : rl != null ? L.F("{0} ({1})", rl.Nome, Desafios.Ms(rl.score)) + (rl.TemFantasma || rl.eu ? "" : " · " + L.T("fantasma montado no tempo dele"))
                         : L.T("sem fantasma");
            var rr = El("row d-rival", card);
            Text(L.F("Rival: {0}", rival), "small", rr);
            Btn(L.T("1º"), () => { dRivalModo = 0; dRivalLinha = null; DrawDesafio(); }, dRivalModo == 0 && dRivalLinha == null ? "btn btn--on d-run" : "btn d-run", rr);
            if (mine != null) Btn(L.T("Meu melhor"), () => { dRivalModo = 1; DrawDesafio(); }, dRivalModo == 1 ? "btn btn--on d-run" : "btn d-run", rr);
            Btn(L.T("Nenhum"), () => { dRivalModo = 2; DrawDesafio(); }, dRivalModo == 2 ? "btn btn--on d-run" : "btn d-run", rr);

            int usadas = Usadas(d), custo = Desafios.CustoBateria(usadas);
            string rot = custo == 0 ? L.F("BATERIA OFICIAL · {0} de {1} grátis", Desafios.BateriasGratis - usadas, Desafios.BateriasGratis)
                       : dPagarArmado ? L.F("CONFIRMAR: PAGAR {0} MOEDAS", custo)
                       : L.F("BATERIA EXTRA · ◎ {0}", custo);
            var go = Btn(rot, () =>
            {
                if (custo > 0 && !dPagarArmado) { dPagarArmado = true; DrawDesafio(); return; }
                dPagarArmado = false;
                Largar(d, true, first);
            }, "btn btn--primary d-go", card);
            go.SetEnabled(custo == 0 || Carteira.D.moedas >= custo);
            Text(L.F("{0} voltas · vale a melhor volta · Esc encerra a bateria (ela conta)", d.voltas)
                 + (custo > 0 ? " · " + L.F("você tem ◎ {0}", Carteira.D.moedas) : ""), "small", card);
            Btn(L.T("Treino (não vale para o placar)"), () => { dPagarArmado = false; Largar(d, false, first); }, "btn d-go2", card);
            Text(L.T("SEU CARRO NESTA PISTA"), "k-sub d-carhead", card);
            DrawCarCard(card, CarroDe(d), c => SalvaCarro(d, c), false);
            // Sem turbo no desafio: a linha e a explicação do tipo de turbo saem do cartão.
            card.Query<Label>(className: "seg-label").ForEach(l => { if (l.text == L.T("Turbo")) l.parent.style.display = DisplayStyle.None; });
            card.Query<Label>(className: "small").ForEach(l => { if (l.text.StartsWith(L.T("Turbo") + " ")) l.style.display = DisplayStyle.None; });

            var board = El("d-board", cols);
            var head = El("d-head", board);
            Text(L.T("PLACAR DA PISTA · melhor volta"), "k-sub", head);
            ScopeTabs(head);
            if (tab == null)
            {
                Text(!DesafioServidor.Ativo ? L.T("Sem a Steam, o placar não aparece. Seus tempos ficam guardados e vão quando a Steam voltar.")
                     : DesafioServidor.Criando ? L.T("conectando ao servidor…")
                     : L.T("Sem conexão com o servidor, o placar não aparece. Seus tempos ficam guardados e vão quando a conexão voltar."), "small d-empty", board);
                return;
            }
            var hr = DRow(board, "d-row d-row--head");
            DCell(hr, "#", "d-pos"); DCell(hr, L.T("Piloto"), "d-name"); DCell(hr, L.T("Melhor volta"), "d-num"); DCell(hr, "", "d-act");
            bool euNaLista = false;
            int pos = 0;
            void Linha(DesafioBoard.Linha l, int p)
            {
                var r = DRow(board);
                r.EnableInClassList("d-me", l.eu);
                DCell(r, p > 0 ? p.ToString() : "—", "d-pos");
                var nm = DCell(r, l.Nome + (scope == DesafioBoard.Scope.Amigos && !l.eu ? "   " + L.F("global {0}º", l.global) : ""), "d-name");
                nm.tooltip = CarTip(l.carro);
                DCell(r, Desafios.Ms(l.score), "d-num");
                var act = El("d-act", r);
                if (!l.eu)
                {
                    bool sel = dRivalModo == 0 && (dRivalLinha != null ? dRivalLinha.id == l.id : first != null && first.id == l.id);
                    var b = Btn(sel ? L.T("rival ✓") : L.T("escolher rival"), () => { dRivalModo = 0; dRivalLinha = l; DrawDesafio(); }, sel ? "btn btn--on d-run" : "btn d-run", act);
                    if (!l.TemFantasma) b.tooltip = L.T("fantasma montado no tempo dele");
                }
            }
            foreach (var l in tab.Validas())
            {
                pos++;
                if (scope == DesafioBoard.Scope.Global && pos > 10) break;
                if (l.eu) euNaLista = true;
                Linha(l, pos);
            }
            if (tab.carregando && pos == 0) Text(L.T("Carregando o placar…"), "small d-empty", board);
            else if (pos == 0) Text(scope == DesafioBoard.Scope.Amigos ? L.T("Nenhum amigo correu esta pista ainda.") : L.T("Ninguém correu esta pista ainda. Seja o primeiro!"), "small d-empty", board);
            if (!euNaLista && scope == DesafioBoard.Scope.Global)
            {
                if (pos > 0) Text("· · ·", "d-sep", board);
                if (tab.eu != null && tab.eu.valida) Linha(tab.eu, tab.eu.global);
                else { var r = DRow(board, "d-row d-me"); DCell(r, "—", "d-pos"); DCell(r, DesafioBoard.Available ? DesafioBoard.MeuNome : L.T("Você"), "d-name"); DCell(r, mine != null ? Fmt(mine.lap) : L.T("sem tempo"), "d-num"); El("d-act", r); }
            }
            Text(L.T("Passe o mouse no nome para ver o carro do piloto."), "small d-foot", board);
        }

        static string CarTip(CarSetup c) =>
            $"{L.T("Motor")}: {CarSetup.MotorNames[c.motor]} · {L.T("Pneu")}: {CarSetup.PneuNames[c.pneu]} · {L.T("Bolha")}: {CarSetup.BolhaNames[c.bolha]} · {L.T("Chassi")}: {CarSetup.ChassiNames[c.chassi]}";

        // ---------- histórico ----------

        void DrawHist()
        {
            DesafioBoard.AtualizarHistorico();
            var hist = DesafioBoard.Historico;
            if (dHistSel != null)
            {
                var h = DesafioBoard.HistDe(dHistSel);
                if (h != null) { DrawHistSemana(h); return; }
                dHistSel = null;
            }
            var cols = El("d-cols", dBody);
            var left = El("d-board", cols);
            Text(L.T("HISTÓRICO"), "k-sub", left);
            if (!DesafioBoard.Available) Text(DesafioServidor.Ativo ? L.T("O histórico vem do servidor.") : L.T("O histórico vem da Steam."), "small d-empty", left);
            var hr = DRow(left, "d-row d-row--head");
            DCell(hr, L.T("Semana"), "d-week"); DCell(hr, L.T("Campeão"), "d-name"); DCell(hr, L.T("Média"), "d-num"); DCell(hr, L.T("Pilotos"), "d-num");
            string me = DesafioBoard.Available ? DesafioBoard.MeuId.ToString() : "";
            var vitorias = new Dictionary<string, (string nome, int n)>();
            foreach (var h in hist)
            {
                var r = DRow(left, "d-row d-click");
                var c = h.top.Count > 0 ? h.top[0] : null;
                r.EnableInClassList("d-me", c != null && c.id == me);
                DCell(r, Desafios.Mostra(h.semana), "d-week");
                DCell(r, c != null ? DesafioBoard.NomeHist(c) : L.T("ninguém correu"), "d-name");
                DCell(r, c != null ? Desafios.Ms(Desafios.DePontos(c.pontos).media) : "—", "d-num");
                DCell(r, h.pilotos.ToString("N0"), "d-num");
                string s = h.semana;
                r.RegisterCallback<ClickEvent>(_ => { dHistSel = s; DrawDesafio(); });
                if (c != null) vitorias[c.id] = (DesafioBoard.NomeHist(c), (vitorias.TryGetValue(c.id, out var v2) ? v2.n : 0) + 1);
            }
            if (hist.Count == 0) Text(L.T("Nenhuma semana fechou ainda."), "small d-empty", left);
            var right = El("d-card", cols);
            Text(L.T("MAIS VITÓRIAS"), "k-sub", right);
            var list = new List<KeyValuePair<string, (string nome, int n)>>(vitorias);
            list.Sort((a, b) => b.Value.n.CompareTo(a.Value.n));
            int p = 0;
            foreach (var kv in list)
            {
                var r = DRow(right);
                r.EnableInClassList("d-me", kv.Key == me);
                DCell(r, (++p).ToString(), "d-pos"); DCell(r, kv.Value.nome, "d-name"); DCell(r, kv.Value.n.ToString(), "d-num");
            }
            if (list.Count == 0) Text("—", "small", right);
        }

        void DrawHistSemana(DesafioHist h)
        {
            var head = El("d-head", dBody);
            Btn(L.T("◀ Histórico"), () => { dHistSel = null; DrawDesafio(); }, "btn", head);
            Text(L.F("{0} · placar final · {1} pilotos", Desafios.Mostra(h.semana), h.pilotos.ToString("N0")), "k-sub", head);
            var dias = Desafios.DaSemana(h.semana);
            var hr = DRow(dBody, "d-row d-row--head");
            DCell(hr, "#", "d-pos"); DCell(hr, L.T("Piloto"), "d-name"); DCell(hr, L.T("Média"), "d-num");
            for (int d = 0; d < Desafios.Dias; d++) { var c = DCell(hr, Desafios.DiaCurto[d], "d-num d-day-col"); c.tooltip = dias[d].Nome; }
            var best = new int[Desafios.Dias];
            foreach (var l in h.top) for (int d = 0; d < Desafios.Dias; d++) if (l.tempos != null && l.tempos[d] > 0 && (best[d] == 0 || l.tempos[d] < best[d])) best[d] = l.tempos[d];
            string me = DesafioBoard.Available ? DesafioBoard.MeuId.ToString() : "";
            for (int i = 0; i < h.top.Count; i++)
            {
                var l = h.top[i];
                var r = DRow(dBody);
                r.EnableInClassList("d-me", l.id == me);
                DCell(r, (i + 1).ToString(), "d-pos");
                DCell(r, DesafioBoard.NomeHist(l), "d-name");
                if (i < Desafios.Premio.Length) DCell(r, "◎ " + Desafios.Premio[i], "d-coin");
                DCell(r, Desafios.Ms(Desafios.DePontos(l.pontos).media), "d-num d-avg");
                for (int d = 0; d < Desafios.Dias; d++) { var c = DCell(r, Desafios.Ms(l.tempos?[d] ?? 0), "d-num d-day-col"); c.EnableInClassList("d-best", l.tempos != null && l.tempos[d] > 0 && l.tempos[d] == best[d]); }
            }
            if (h.top.Count == 0) Text(L.T("Ninguém correu esta semana."), "small d-empty", dBody);
        }

        // ---------- prêmio ----------

        void PremioMostrar()
        {
            var (s, pos, moedas) = dPremios.Dequeue();
            dModalBox.Clear();
            Text(L.F("DESAFIO {0} FECHOU", Desafios.Mostra(s)), "k-sub", dModalBox);
            Text(L.F("{0}º lugar", pos), "d-prize", dModalBox);
            var h = DesafioBoard.HistDe(s);
            if (h != null && h.pilotos > 0) Text(L.F("{0} pilotos na semana", h.pilotos.ToString("N0")), "small", dModalBox);
            Text(L.F("+{0} moedas", moedas), "d-coins", dModalBox);
            var row = El("row", dModalBox);
            Btn(L.T("Ver o placar final"), () => { PremioFechar(); if (!panel.DesafioMode) panel.SetMode(Mode.Desafio); dHist = true; dHistSel = s; DrawDesafio(); }, "btn btn--primary", row);
            Btn(L.T("Ok"), PremioFechar, "btn", row);
            dModal.style.display = DisplayStyle.Flex;
            dModal.BringToFront();
        }

        void PremioFechar() => dModal.style.display = DisplayStyle.None;
    }
}
