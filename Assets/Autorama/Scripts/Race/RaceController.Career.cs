using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using static Autorama.BuilderPanel;

namespace Autorama
{
    // Carreira (seções 68 e 69 do guia): telas próprias por cima da mesa, fora do painel lateral.
    // Save → Mapa 3D (a maquete da região: uma pista com um pino por prova e o carrinho que anda até a escolhida)
    // → Cartão da prova → Corrida (objetivos ao vivo, Esc pausa) → Resultado → Mapa.
    // O jogador é sempre o carro 0; os adversários são a IA do nó.
    public partial class RaceController
    {
        enum KScreen { Saves, Map, Race, Result }
        KScreen kScreen;
        int kSlot = 1, kRegion, kSel;
        CareerSave kSave;
        bool kTurbo, kSaved, kCard, kPause, kTiltWas;
        float kCarS, kDoneT;
        int kFrame;
        int kGot, kNew;
        ResultadoCorrida kRes;

        VisualElement kLayer, kSaves, kMap, kCardBox, kObjBox, kPauseBox, kResBox;
        Label kRegionLabel, kStarsLabel;
        readonly List<Button> kPinLabels = new List<Button>();
        readonly List<GameObject> kPins = new List<GameObject>();
        readonly List<float> kPinS = new List<float>();
        GameObject kPinRoot;

        RegionDef KRegion => Career.Def.regioes[Mathf.Clamp(kRegion, 0, Career.Def.regioes.Length - 1)];
        NodeDef KNode => kSel >= 0 && kSel < KRegion.nos.Length ? KRegion.nos[kSel] : null;
        // Na carreira, o HUD da corrida (placar, controles, minimapa, câmera) só aparece na prova.
        // Interface da corrida (placar, painéis, minimapa, etiquetas): nunca com o menu inicial aberto por cima.
        bool RaceUI => !panel.MenuOpen && (!panel.CareerMode || kScreen == KScreen.Race || kScreen == KScreen.Result) && (!panel.DesafioMode || dScreen == DScreen.Race);
        // A simulação só anda na prova (e no resultado, com os carros terminando); no mapa o carrinho é posto à mão.
        bool CareerSteps => (!panel.CareerMode || (kScreen == KScreen.Race && !kPause) || kScreen == KScreen.Result) && (!panel.DesafioMode || dScreen == DScreen.Race);

        // ---------- montagem ----------

        void BuildCareerUI()
        {
            kLayer = El("k-layer", panel.Root);
            kLayer.pickingMode = PickingMode.Ignore;
            kLayer.style.display = DisplayStyle.None;

            // Save
            kSaves = El("k-full k-dim", kLayer);
            var sc = El("k-panel k-saves", kSaves);
            Text(L.T("CARREIRA"), "start-title", sc);
            Text(L.T("Da garagem ao Mundial."), "start-sub", sc);
            El("k-save-row", sc).name = "rows";
            Btn(L.T("Voltar ao menu (Esc)"), CareerExit, "btn start-btn", sc);

            // Mapa: barra de cima, cartão da prova e os rótulos dos pinos (criados com o mapa)
            kMap = El("k-full", kLayer);
            kMap.pickingMode = PickingMode.Ignore;
            var top = El("k-top", kMap);
            Btn(L.T("◀ Carreira"), () => CareerScreen(KScreen.Saves), "btn", top);
            var reg = El("k-top-mid", top);
            Btn("◀", () => CareerRegion(-1), "btn icon-btn", reg);
            kRegionLabel = Text("", "k-region", reg);
            Btn("▶", () => CareerRegion(1), "btn icon-btn", reg);
            var tr = El("k-top-right", top);
            Btn(L.T("Garagem do carro (G)"), () => ShowGarage(true), "btn", tr);
            kStarsLabel = Text("", "k-stars", tr);
            kCardBox = El("k-panel k-card", kMap);
            Text(L.T("← → escolhe a prova · Enter abre e corre · Esc volta"), "k-hint", kMap).pickingMode = PickingMode.Ignore;

            // Corrida: objetivos ao vivo e a pausa do Esc
            kObjBox = El("k-obj", kLayer);
            kObjBox.pickingMode = PickingMode.Ignore;
            kPauseBox = El("k-full k-dim", kLayer);
            var pc = El("k-panel k-small", kPauseBox);
            Text(L.T("PAUSA"), "k-title", pc);
            Btn(L.T("Continuar (Esc)"), () => CareerPause(false), "btn btn--primary k-wide", pc);
            Btn(L.T("Reiniciar"), () => { CareerPause(false); CareerRun(); }, "btn k-wide", pc);
            Btn(L.T("Voltar ao mapa"), () => { CareerPause(false); CareerScreen(KScreen.Map); }, "btn k-wide", pc);

            // Resultado
            kResBox = El("k-full k-dim", kLayer);
            El("k-panel k-result", kResBox).name = "res";

            // Construtor da carreira (seção 72): caixa por cima do construtor, fora da camada (que some no modo Construtor).
            kBuildBox = El("k-build", panel.Root);
            kBuildBox.style.display = DisplayStyle.None;
            kBuildTitle = Text("", "k-title", kBuildBox);
            kBuildRules = Text("", "k-sub", kBuildBox);
            kBuildInfo = Text("", "k-goal", kBuildBox);
            var brow = El("row", kBuildBox);
            Btn(L.T("Cancelar"), BuildCancel, "btn", brow);
            Btn(L.T("Correr nesta pista"), BuildDone, "btn btn--primary", brow);

            BuildCenaUI();
            TopDownCamera.Moved += CareerPlacePins;
        }

        void CareerDestroy() => TopDownCamera.Moved -= CareerPlacePins;

        // Entrar na aba (pelo menu inicial).
        void CareerEnterMode()
        {
            kTiltWas = cam.Tilted;
            panel.HideChrome(true);
            kLayer.style.display = DisplayStyle.Flex;
            kSave ??= Career.Load(kSlot);
            if (kRunBuilt) { kRunBuilt = false; kRunNext = true; kScreen = KScreen.Race; return; }   // larga no próximo quadro: o OnMode ainda dá Reset depois daqui
            if (kBackToMap) { kBackToMap = false; CareerScreen(KScreen.Map); kCard = true; DrawMapUI(); return; }
            CareerScreen(KScreen.Saves);
        }

        void CareerLeave()
        {
            if (kLayer == null || kLayer.style.display == DisplayStyle.None) return;
            kLayer.style.display = DisplayStyle.None;
            if (kCena != null) { kCena.style.display = DisplayStyle.None; kCenaDone = null; }
            kPause = false;
            System.Array.Clear(sim.aiStyle, 0, sim.aiStyle.Length);       // o jeito da IA é só da carreira
            ShowGarage(false);
            ClearPins();
            cam.SetTilted(kTiltWas);
            panel.HideChrome(false);
        }

        void CareerExit()
        {
            panel.SetMode(Mode.Build);
            panel.ShowMenu(true);
        }

        void CareerScreen(KScreen s)
        {
            if (s != KScreen.Map && GarageOpen) garLayer.style.display = DisplayStyle.None;
            kScreen = s;
            kCard = false;
            kPause = false;
            kSaves.style.display = s == KScreen.Saves ? DisplayStyle.Flex : DisplayStyle.None;
            kMap.style.display = s == KScreen.Map ? DisplayStyle.Flex : DisplayStyle.None;
            kObjBox.style.display = s == KScreen.Race ? DisplayStyle.Flex : DisplayStyle.None;
            kPauseBox.style.display = DisplayStyle.None;
            kResBox.style.display = s == KScreen.Result ? DisplayStyle.Flex : DisplayStyle.None;
            topBox.style.display = RaceUI ? DisplayStyle.Flex : DisplayStyle.None;
            if (s == KScreen.Saves) { ClearPins(); DrawSaves(); ShowMapTrack(); }
            else if (s == KScreen.Map) ShowMapTrack();
            DrawPadHeads();
            scoreDirty = true;
        }

        // ---------- save ----------

        bool kDelArmed;

        void DrawSaves()
        {
            var rows = kSaves.Q("rows");
            rows.Clear();
            rows.style.flexDirection = FlexDirection.Column;     // um save só: o cartão na largura toda e o Recomeçar embaixo
            for (int i = 1; i <= Career.Slots; i++)
            {
                int slot = i;
                var sv = Career.Load(slot);
                int stars = 0, total = 0, last = 0;
                for (int r = 0; r < Career.Def.regioes.Length; r++)
                {
                    stars += Career.RegionStars(sv, Career.Def.regioes[r]);
                    total += Career.Def.regioes[r].nos.Length * 3;
                    if (Career.RegionOpen(sv, r)) last = r;
                }
                var b = new Button(() => { kSlot = slot; kSave = Career.Load(slot); kRegion = last; kSel = FirstOpen(); CareerScreen(KScreen.Map); });
                b.AddToClassList("k-save");
                b.style.width = StyleKeyword.Auto;
                b.style.alignSelf = Align.Stretch;
                Text(sv.nos.Count == 0 ? L.T("Começar") : L.T("Continuar"), "k-save-title", b).pickingMode = PickingMode.Ignore;
                Text(sv.nos.Count == 0 ? L.T("Nova carreira") : Career.Def.regioes[last].nome, "k-save-sub", b).pickingMode = PickingMode.Ignore;
                Text($"★ {stars} / {total}  ·  ◎ {Carteira.D.moedas}", "k-save-stars", b).pickingMode = PickingMode.Ignore;
                rows.Add(b);
                // Recomeçar (seção 94): apaga o save; moedas, garagem, mesa e peças ficam. Dois cliques.
                if (sv.nos.Count == 0) continue;
                Button del = null;
                del = Btn(L.T("Recomeçar do zero"), () =>
                {
                    if (!kDelArmed) { kDelArmed = true; del.text = L.T("Clique de novo: apaga as estrelas (moedas, garagem e peças ficam)"); return; }
                    kDelArmed = false;
                    Career.Delete(slot);
                    kSave = null;
                    DrawSaves();
                }, "btn", rows);
                del.style.alignSelf = Align.FlexEnd;
                del.style.marginTop = 8;
            }
            kDelArmed = false;
        }

        // ---------- mapa ----------

        int FirstOpen()
        {
            var R = KRegion;
            int first = -1;
            for (int i = 0; i < R.nos.Length; i++)
            {
                if (!Career.NodeOpen(kSave, R, R.nos[i])) continue;
                if (first < 0) first = i;
                if (Career.Stars(kSave, R.nos[i].id) < 3) return i;
            }
            return Mathf.Max(0, first);
        }

        void CareerRegion(int d)
        {
            int n = Career.Def.regioes.Length, r = kRegion + d;
            if (r < 0 || r >= n) { panel.Toast(L.T("As outras regiões ainda não estão prontas.")); return; }
            if (!Career.RegionOpen(kSave, r))
            {
                bool champ = Career.RegionOpen(kSave, r - 1) && Career.StarsBefore(kSave, r) < Career.Def.regioes[r].estrelasAbrir && Career.Stars(kSave, Career.Def.regioes[r - 1].nos[Career.Def.regioes[r - 1].nos.Length - 1].id) >= 2;
                panel.Toast(champ ? L.F("{0} abre com {1} estrelas nas regiões anteriores (você tem {2}).", Career.Def.regioes[r].nome, Career.Def.regioes[r].estrelasAbrir, Career.StarsBefore(kSave, r))
                                  : L.T("Seja campeão desta região para abrir a próxima."));
                return;
            }
            kRegion = r;
            kSel = FirstOpen();
            kCard = false;
            ShowMapTrack();
        }

        // A maquete: a pista "mapa-<região>" na mesa, câmera parada de cima, o carrinho 0 sozinho e um pino por prova.
        void ShowMapTrack()
        {
            var t = Career.Track("mapa-" + KRegion.id);
            sim.set = new RaceSettings { laps = 1, turbo = false };
            sim.cutoff = null;
            for (int k = 0; k < RaceSim.MaxCars; k++) { sim.present[k] = k == 0; sim.aiSkill[k] = 0; sim.aiStyle[k] = 0; sim.setup[k] = default; }
            if (t != null) builder.ShowTrack(t);
            sim.Reset();
            cam.SetRaceViewMode(TopDownCamera.RaceViewMode.Atual);
            cam.SetTilted(true);                            // maquete vista inclinada
            cam.SetDistanceScale(1f);                       // sem o zoom da corrida (Opções)
            panel.FrameTrack();
            kFrame = 5;                                     // enquadra de novo nos próximos quadros: a mesa se monta depois
            if (kScreen != KScreen.Map) return;
            BuildPins();
            kCarS = kSel < kPinS.Count ? kPinS[kSel] : 0f;
            DrawMapUI();
        }

        void ClearPins()
        {
            if (kPinRoot != null) Destroy(kPinRoot);
            kPinRoot = null;
            kPins.Clear(); kPinS.Clear();
            foreach (var l in kPinLabels) l.RemoveFromHierarchy();
            kPinLabels.Clear();
        }

        void BuildPins()
        {
            ClearPins();
            if (!sim.Ready) return;
            var R = KRegion;
            var path = sim.PathOf(0);
            kPinRoot = new GameObject("Mapa da carreira");
            for (int i = 0; i < R.nos.Length; i++)
            {
                int idx = i;
                float s = path.Total * (i + 0.5f) / R.nos.Length;
                kPinS.Add(s);
                var pt = path.At(s);
                var side = TrackMath.Dir(pt.heading + 90f) * 1.1f;     // ao lado da pista, por dentro da volta
                bool big = R.nos[i].tipo == "rival" || R.nos[i].tipo == "campeonato";
                var pin = new GameObject("Prova " + R.nos[i].id);
                pin.transform.SetParent(kPinRoot.transform, false);
                pin.transform.position = new Vector3(pt.pos.x + side.x, pt.y, pt.pos.y + side.y);
                Part(PrimitiveType.Cylinder, pin.transform, new Vector3(0f, 0.25f, 0f), new Vector3(0.08f, 0.25f, 0.08f));
                Part(PrimitiveType.Cylinder, pin.transform, new Vector3(0f, 0.52f, 0f), big ? new Vector3(0.75f, 0.04f, 0.75f) : new Vector3(0.5f, 0.04f, 0.5f));
                kPins.Add(pin);
                var lb = new Button(() => CareerPick(idx));
                lb.AddToClassList("k-pin");
                kLayer.Add(lb);
                kPinLabels.Add(lb);
            }
            ColorPins();
        }

        void Part(PrimitiveType type, Transform parent, Vector3 pos, Vector3 scale)
        {
            var g = GameObject.CreatePrimitive(type);
            Destroy(g.GetComponent<Collider>());
            g.transform.SetParent(parent, false);
            g.transform.localPosition = pos;
            g.transform.localScale = scale;
            g.GetComponent<Renderer>().material = new Material(builder.theme.support);
        }

        static readonly Color PinDone = new Color(0.24f, 0.75f, 0.45f), PinGold = new Color(0.96f, 0.76f, 0.1f),
            PinOpen = new Color(0.92f, 0.94f, 0.9f), PinLocked = new Color(0.32f, 0.36f, 0.34f), PinRival = new Color(0.94f, 0.29f, 0.25f);

        void ColorPins()
        {
            var R = KRegion;
            for (int i = 0; i < kPins.Count; i++)
            {
                var n = R.nos[i];
                bool open = Career.NodeOpen(kSave, R, n);
                int st = Career.Stars(kSave, n.id);
                var c = !open ? PinLocked : st == 3 ? PinGold : st > 0 ? PinDone : n.tipo == "rival" ? PinRival : PinOpen;
                foreach (var r in kPins[i].GetComponentsInChildren<Renderer>()) r.material.color = c;
                kPinLabels[i].text = $"{(open ? "" : "🔒 ")}{n.nome}\n<size=85%>{Stars(st)}</size>";
                kPinLabels[i].EnableInClassList("k-pin--on", i == kSel);
                kPinLabels[i].EnableInClassList("k-pin--locked", !open);
            }
        }

        // Clicar num pino: escolhe a prova e abre o cartão; clicar de novo na mesma, com o cartão aberto, corre.
        void CareerPick(int i)
        {
            var R = KRegion;
            if (i < 0 || i >= R.nos.Length) return;
            if (!Career.NodeOpen(kSave, R, R.nos[i]))
            {
                var x = R.nos[i];
                panel.Toast(x.tipo == "rival" && Career.RegionStars(kSave, R) < R.estrelasRival ? L.F("Faça {0} estrelas na região para abrir.", R.estrelasRival)
                          : x.minEstrelas > 0 && Career.RegionStars(kSave, R) < x.minEstrelas ? L.F("Convite: faça {0} estrelas na região para abrir.", x.minEstrelas)
                          : L.T("Termine a prova anterior para abrir esta."));
                return;
            }
            if (i == kSel && kCard) { CareerRun(); return; }
            if (i != kSel) kBuilt = null;
            kSel = i;
            kCard = true;
            DrawMapUI();
        }

        // Anda para a prova aberta anterior ou seguinte (setas).
        void CareerStep(int d)
        {
            var R = KRegion;
            for (int i = kSel + d; i >= 0 && i < R.nos.Length; i += d)
                if (Career.NodeOpen(kSave, R, R.nos[i])) { kSel = i; kBuilt = null; DrawMapUI(); return; }
        }

        void DrawMapUI()
        {
            var R = KRegion;
            kRegionLabel.text = L.F("{0} · {1} faixas", R.nome, R.faixas);
            kStarsLabel.text = $"★ {Career.RegionStars(kSave, R)} / {R.nos.Length * 3}";
            ColorPins();
            CenaRegiao();
            kCardBox.Clear();
            var n = KNode;
            kCardBox.style.display = kCard && n != null ? DisplayStyle.Flex : DisplayStyle.None;
            if (!kCard || n == null) return;
            var t = Career.Track(n.pista);
            if (t != null) kCardBox.Add(new TrackThumb(t));
            Text($"{kSel + 1} · {n.nome}", "k-title", kCardBox);
            Text((n.Has("eliminacao") ? TipoNome(n.tipo) : L.F("{0} · {1} voltas", TipoNome(n.tipo), n.voltas)) + (n.tipo == "relogio" ? L.T(" · sem turbo") : L.F(" · contra {0} IA {1}", (n.adversarios == 1 ? L.T("1 piloto") : L.F("{0} pilotos", n.adversarios)), n.ia)), "k-sub", kCardBox);
            if (n.tipo == "rival") Text(L.F("{0} · melhor de {1}, trocando de trilho", n.rival, n.baterias) + (string.IsNullOrEmpty(n.rivalFrase) ? "" : $"\n“{n.rivalFrase}”"), "k-rival", kCardBox);
            if (n.regras != null) foreach (var g in n.regras) Text("⚠ " + Career.RegraTexto(n, g), "k-rule", kCardBox);
            if (n.tipo == "construtor") Text(BuildRules(n), "k-rule", kCardBox);
            if (KRegion.nivelIA > 0 && n.tipo != "relogio" && n.tipo != "campeonato") Text(L.F("Carros da IA no nível {0} da garagem", KRegion.nivelIA), "k-sub", kCardBox);
            if (n.tipo == "campeonato") Text(ChampCard(n), "k-rival", kCardBox);
            foreach (var i in Career.Itens)
                if (i.no == n.id) Text(L.F("Entrega: {0}", Career.ItemTexto(i)) + (i.estrelas > 1 ? L.T(" · sendo campeão") : "") + (Career.Has(kSave, i.id) ? " ✓" : ""), "k-open", kCardBox);
            if (n.tipo != "relogio" && n.tipo != "campeonato" && (n.turbo && !n.Has("turboLivre")) && !Career.Has(kSave, Career.ItemTurbo))
                Text(L.T("Sem turbo: você ainda não tem a lata de nitro."), "k-sub", kCardBox);
            for (int i = 0; i < n.estrelas.Length; i++) Text($"{new string('★', i + 1)}  {Career.Texto(Career.Meta(kSave, n, i))}", "k-goal", kCardBox);
            var ns = Career.Of(kSave, n.id);
            string prep = CarShop.LevelResumo(CarShop.RaceCar(kSave, n));
            Text(n.Has("carro") ? L.F("Carro imposto: {0}", n.carro.Resumo) + (prep != "" ? $" · {prep}" : "")
                                : L.F("Seu carro: {0}", CarShop.RaceCar(kSave, n).Resumo) + (prep != "" ? $" · {prep}" : "") + L.T(" · garagem no G"), "k-sub", kCardBox);
            Text(ns == null ? L.T("Ainda não correu aqui.") : L.F("Seu melhor: {0}", Stars(ns.estrelas)) + (ns.melhorPos > 0 && n.tipo != "relogio" ? $" · {ns.melhorPos}º" : "") + (ns.melhorVolta >= 0f ? L.F(" · volta {0}", Fmt(ns.melhorVolta)) : ""), "k-sub", kCardBox);
            var row = El("row", kCardBox);
            if (n.tipo == "construtor")
            {
                bool has = SavedBuilt(n) != null;
                Btn(has ? L.T("Remontar") : L.T("Montar pista (Enter)"), StartBuild, has ? "btn" : "btn btn--primary", row);
                if (has) Btn(L.T("Correr na minha pista (Enter)"), CareerRun, "btn btn--primary", row);
            }
            else if (n.tipo == "campeonato" && KChamp != null)
            {
                Btn(L.T("Recomeçar"), () => { kSave.campeonato = null; kSave.campNo = ""; Career.Save(kSlot, kSave); CareerRun(); }, "btn", row);
                Btn(L.T("Continuar (Enter)"), CareerRun, "btn btn--primary", row);
            }
            else Btn(L.T("Correr (Enter)"), CareerRun, "btn btn--primary", row);
            Btn(L.T("Fechar (Esc)"), () => { kCard = false; DrawMapUI(); }, "btn", row);
        }

        // Rótulos sobre os pinos (o selecionado pulsa).
        void CareerPlacePins()
        {
            if (kScreen != KScreen.Map || kPinLabels.Count == 0 || kLayer.panel == null || !panel.CareerMode) return;
            var c = cam.Cam;
            for (int i = 0; i < kPins.Count; i++)
            {
                var s = c.WorldToScreenPoint(kPins[i].transform.position + Vector3.up * 0.65f);
                var l = kPinLabels[i];
                l.style.display = s.z > 0f ? DisplayStyle.Flex : DisplayStyle.None;
                var p = RuntimePanelUtils.ScreenToPanel(kLayer.panel, new Vector2(s.x, Screen.height - s.y));
                l.style.left = p.x; l.style.top = p.y;
                float pulse = i == kSel ? 1f + 0.15f * Mathf.Sin(Time.unscaledTime * 5f) : 1f;
                kPins[i].transform.localScale = Vector3.one * pulse;
            }
        }

        // O carrinho anda pela maquete até o pino da prova escolhida, pelo lado mais curto.
        void MapCarTick()
        {
            if (kFrame > 0 && --kFrame >= 0) panel.FrameTrack();
            if (!sim.Ready || kSel >= kPinS.Count) return;
            float total = sim.PathOf(0).Total;
            float d = Mathf.Repeat(kPinS[kSel] - kCarS, total);
            if (d > total / 2f) d -= total;
            float step = Mathf.Sign(d) * Mathf.Min(Mathf.Abs(d), 10f * Time.deltaTime);
            kCarS = Mathf.Repeat(kCarS + step, total);
            var car = sim.cars[0];
            car.s = kCarS;
            car.v = Mathf.Abs(step) > 1e-4f ? 6f : 0f;
        }

        // ---------- prova ----------

        // Rival (seção 71): bateria atual, placar e o que vale na série inteira.
        int kHeat, kWins, kLosses, kSerOffs;
        float kSerBest;
        bool kSerTurbo, kInterim, kOut;
        bool IsRival => KNode != null && KNode.tipo == "rival";
        int HeatsToWin => KNode.baterias / 2 + 1;

        // Correr a prova (no rival, começa a série).
        void CareerRun()
        {
            if (CenaAntes()) return;
            if (KNode != null && KNode.tipo == "construtor" && (kBuilt ??= SavedBuilt(KNode)) == null) { StartBuild(); return; }
            if (IsChamp) { ChampGo(); return; }
            kHeat = kWins = kLosses = kSerOffs = 0; kSerBest = -1f; kSerTurbo = false;
            RunHeat();
        }

        void RunHeat()
        {
            if (IsChamp) { RunChampHeat(); return; }
            var n = KNode;
            if (n == null) return;
            bool clock = n.tipo == "relogio";
            CareerScreen(KScreen.Race);
            ClearPins();
            sim.set = new RaceSettings
            {
                laps = n.voltas, vmax = set.vmax, ramp = set.ramp, grip = set.grip * (n.Has("molhada") ? Career.Wet : 1f), collide = set.collide,
                turbo = !clock && (n.Has("turboLivre") || n.turbo && Career.Has(kSave, Career.ItemTurbo)), reslotTime = set.reslotTime, halfGas = set.halfGas,
            };
            sim.cutoff = null;
            int ais = clock ? 0 : n.adversarios;
            var t = n.tipo == "construtor" ? kBuilt : Career.Track(n.pista);
            Career.Grid(KRegion, n, ais, kGrid);
            for (int k = 0; k < RaceSim.MaxCars; k++)
            {
                sim.present[k] = k <= ais;
                sim.aiSkill[k] = k > 0 && k <= ais ? Mathf.Clamp(n.ia, 1, RaceSim.AiMaxSkill) : 0;
                // Seção 90: o rival com o carro e o jeito dele; os outros escolhem o carro pela pista e revezam o jeito.
                // Todos com os níveis da garagem da região.
                bool rival = k == 1 && IsRival;
                sim.setup[k] = k == 0 ? CarShop.RaceCar(kSave, n)
                             : k > ais ? default
                             : Career.AiCar(rival ? n.rivalCarro : t != null ? AiCar(t, SeedOf(n.id, k)) : default, KRegion, rival ? n.rivalNivel : 0);
                sim.aiStyle[k] = k == 0 || k > ais ? 0 : rival ? Career.Style(n.rivalEstilo) : Career.StyleOf(k);
            }
            kElimT = 0f; kElimPos = 0; kLeadT = 0f; kLastT = 0f;
            if (t != null) builder.ShowTrack(t);
            ApplyCameraSettings();
            sim.Reset();
            kTurbo = false; kSaved = false; kInterim = false; kOut = false; kObjSig = null;
            DrawPadHeads();
            StartRace();
            // Rival: a cada bateria os dois trocam de trilho (o jogador continua o carro 0, com as mesmas teclas).
            if (IsRival && kHeat % 2 == 1) { sim.cars[0].lane = 1; sim.cars[1].lane = 0; }
            else if (!IsRival && !clock && ais > 0) FairLanes(ais + 1);
        }

        // Trilhos de comprimentos diferentes (sem troca de faixa, o de fora chega a ser 14% mais longo): os carros vão
        // para um bloco de trilhos vizinhos no meio da pista e o jogador fica no MAIS CURTO do bloco. No mediano, quem
        // pegava os mais curtos ganhava sozinho: nas pistas de loop e salto a IA de 115 anda igual à de 150 e a ordem de
        // chegada era a do comprimento dos trilhos (seção 75.1). Os outros carros ocupam os demais trilhos do bloco.
        void FairLanes(int cars)
        {
            var len = builder.Info != null ? builder.Info.laneLengths : null;
            int N = sim.N;
            if (len == null || len.Length != N || cars > N) return;
            int start = (N - cars) / 2;
            var block = new List<int>();
            for (int l = start; l < start + cars; l++) block.Add(l);
            var byLen = new List<int>(block);
            byLen.Sort((a, b) => len[a].CompareTo(len[b]));
            int mine = byLen[0];
            sim.cars[0].lane = mine;
            int k = 1;
            foreach (int l in block) if (l != mine) sim.cars[k++].lane = l;
        }

        void CareerPause(bool on)
        {
            kPause = on;
            kPauseBox.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
        }

        // Quadro a quadro, só na aba Carreira: teclas, carrinho do mapa, regras, objetivos ao vivo e o fim da prova.
        void CareerTick()
        {
            if (kRunNext) { kRunNext = false; CareerRun(); return; }
            CareerKeys();
            if (kScreen == KScreen.Map) { MapCarTick(); return; }
            if (kScreen != KScreen.Race) return;
            var n = KNode;
            if (n == null) return;
            var me = sim.cars[0];
            if (sim.phase == RaceSim.Phase.Running)
            {
                if (me.boost) kTurbo = true;
                // Largada atrasada: preso no grid até passar o atraso.
                if (n.Has("atrasada") && sim.t < n.atraso && me.mode == CarMode.OnSlot) { me.v = 0f; me.s = sim.GridPos; }
                if (n.Has("turboLivre")) for (int k = 0; k < sim.N; k++) if (sim.present[k]) sim.cars[k].turbo = 1f;
                // Sobrevivência: passou do limite de saídas, está fora.
                if (n.Has("sobrevivencia") && me.offs > n.limite && !kSaved) kOut = true;
                // Liderança (objetivo "lider", seção 92): o tempo de prova com o jogador na frente.
                float dt = sim.t - kLastT;
                if (dt > 0f && !IsChamp && Order()[0] == 0) kLeadT += dt;
                if (n.Has("eliminacao") && !kSaved) EliminationTick(dt);
            }
            kLastT = sim.t;
            DrawObjectives();
            if (sim.phase != RaceSim.Phase.Done && !kOut) return;
            if (!kSaved)
            {
                kSaved = true;
                kDoneT = Time.unscaledTime;
                var r = Result();
                if (kOut && kElimPos > 0) { r.terminou = true; r.posicao = kElimPos; r.tempo = sim.t; }   // eliminação: conta a posição em que saiu
                else if (kOut) r.terminou = false;
                if (IsChamp) ChampHeatDone(); else if (IsRival) Tally(r); else Finish(r);
            }
            if (Time.unscaledTime - kDoneT > 1.2f) ShowResult();       // um respiro depois da bandeirada
        }

        // Eliminação (seção 92): a cada intervalo, o último da prova sai (o trilho fica vazio). Se é o jogador, a prova
        // acaba para ele na posição em que saiu; se sobra só ele, venceu.
        float kElimT, kLeadT, kLastT;
        int kElimPos;
        void EliminationTick(float dt)
        {
            var n = KNode;
            kElimT += Mathf.Max(0f, dt);
            if (kElimT < n.intervalo) return;
            kElimT -= n.intervalo;
            var ord = Order();
            int alive = ord.Count, last = ord[alive - 1];
            if (alive <= 1) return;
            if (last == 0) { kElimPos = alive; kOut = true; return; }
            sim.present[last] = false;
            panel.Toast(kGrid[last] != null ? L.F("{0} eliminado · sobram {1}", L.T(kGrid[last].nome), alive - 1) : L.F("Carro {0} eliminado · sobram {1}", last + 1, alive - 1));
            if (alive - 1 == 1) { kElimPos = 1; kOut = true; }
        }

        void Finish(ResultadoCorrida r)
        {
            kRes = r;
            int before = Career.Stars(kSave, KNode.id);
            kGot = Career.Avaliar(KNode, kRes, kSave);
            kNew = Career.Record(kSave, KNode, kRes);
            int after = Career.Stars(kSave, KNode.id);
            int paid = Mathf.Max(before, Carteira.Estrelas(KNode.id));     // recomeçou: estrela já paga não paga de novo (seção 94)
            kCoins = CareerCoins(KNode, paid, after, r.terminou ? Mathf.Max(0, r.carros - r.posicao) : 0);
            // Modelo de bolha novo (seção 80): só na primeira vez que o nó chega às estrelas que ele pede.
            kModelsNew.Clear();
            foreach (var x in Progresso.ModelsOf(KNode.id, after)) kModelsNew.Add(x);
            foreach (var x in Progresso.ModelsOf(KNode.id, paid)) kModelsNew.Remove(x);
            CenasDepois(before, after);
            kItemsNew.Clear();
            foreach (var i in Career.ItemsOf(KNode.id, after)) if (before < i.estrelas) kItemsNew.Add(i);
            if (KNode.tipo == "construtor" && kBuilt != null)
            {
                var ns = Career.Of(kSave, KNode.id);
                string json = kBuilt.ToJson(false);
                if (ns.pista != json) { ns.pista = json; try { TrackLibrary.Save(kBuilt); } catch { } }   // e na biblioteca, com o nome da prova
            }
            if (!Career.Save(kSlot, kSave)) panel.Toast(L.T("Não deu para salvar a carreira."));
        }

        // Rival: soma a bateria; a série acaba quando alguém faz a maioria ou acabam as baterias.
        void Tally(ResultadoCorrida r)
        {
            if (r.terminou && r.posicao == 1) kWins++; else kLosses++;
            kSerOffs += r.saidas;
            kSerTurbo |= r.turbo;
            if (r.melhorVolta >= 0f && (kSerBest < 0f || r.melhorVolta < kSerBest)) kSerBest = r.melhorVolta;
            kRes = r;
            kInterim = kWins < HeatsToWin && kLosses < HeatsToWin && kHeat + 1 < KNode.baterias;
            if (kInterim) return;
            Finish(new ResultadoCorrida
            {
                terminou = true, posicao = kWins > kLosses ? 1 : 2, carros = 2, saidas = kSerOffs, turbo = kSerTurbo,
                melhorVolta = kSerBest, vitorias = kWins, derrotas = kLosses,
            });
        }

        ResultadoCorrida Result()
        {
            var c = sim.cars[0];
            var ord = Order();
            return new ResultadoCorrida
            {
                terminou = c.finish.HasValue, posicao = ord.IndexOf(0) + 1, carros = ord.Count, saidas = c.offs,
                turbo = kTurbo, melhorVolta = c.best ?? -1f, tempo = c.finish ?? sim.t, vitorias = kWins, derrotas = kLosses, lider = kLeadT,
            };
        }

        // ✓ cumprido · ✗ perdido · ↑ cumprindo agora (posição) · … ainda em aberto. Embaixo, as regras que contam.
        string kObjSig;
        void DrawObjectives()
        {
            var n = KNode;
            var r = Result();
            if (IsRival) { r.saidas += kSerOffs; r.turbo |= kSerTurbo; }
            int need = IsRival ? HeatsToWin : 0;
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < n.estrelas.Length; i++)
            {
                var o = Career.Meta(kSave, n, i);
                string mark;
                if (IsChamp) mark = "…";        // vale a tabela final
                else switch (o.tipo)
                {
                    case "semSair": mark = r.saidas > o.valor ? "✗" : r.terminou && !IsRival ? "✓" : "…"; break;
                    case "semTurbo": mark = r.turbo ? "✗" : r.terminou && !IsRival ? "✓" : "…"; break;
                    case "volta": mark = r.melhorVolta >= 0f && r.melhorVolta <= o.valor ? "✓" : "…"; break;
                    case "posicao": mark = r.terminou ? (r.posicao <= o.valor ? "✓" : "✗") : sim.phase == RaceSim.Phase.Running && r.posicao <= o.valor ? "↑" : "…"; break;
                    case "serie": mark = kWins >= need ? "✓" : kLosses >= need ? "✗" : "…"; break;
                    case "invicto": mark = kLosses > 0 ? "✗" : kWins >= need ? "✓" : "…"; break;
                    case "lider": mark = kLeadT >= o.valor ? "✓" : r.terminou ? "✗" : "…"; break;
                    default: mark = r.terminou && Career.Cumpre(o, r) ? "✓" : "…"; break;
                }
                string color = mark == "✓" ? "#3DBE74" : mark == "✗" ? "#F07A3A" : "#94A197";
                sb.Append(i > 0 ? "\n" : "").Append(L.F("<color={0}>{1}</color>  {2}  {3}", color, mark, new string('★', i + 1), Career.Texto(o)));
            }
            if (IsChamp) sb.Append(ChampLiveLine());
            if (IsRival) sb.Append(L.F("\n<color=#F5C21B>Bateria {0} de {1} · você {2} × {3} {4}</color>", kHeat + 1, n.baterias, kWins, kLosses, n.rival));
            if (n.Has("sobrevivencia")) sb.Append(L.F("\n<color={0}>Saídas {1} de {2}</color>", (sim.cars[0].offs >= n.limite ? "#F07A3A" : "#94A197"), sim.cars[0].offs, n.limite));
            if (n.Has("atrasada") && sim.phase == RaceSim.Phase.Running && sim.t < n.atraso) sb.Append(L.F("\n<color=#F07A3A>Você sai em {0} s</color>", Num(n.atraso - sim.t, 1)));
            if (n.Has("molhada")) sb.Append(L.T("\n<color=#50A0F0>Pista molhada</color>"));
            if (n.Has("eliminacao") && sim.phase == RaceSim.Phase.Running && !kOut)
                sb.Append(L.F("\n<color=#F07A3A>Próxima eliminação em {0} s · {1} na pista</color>", Mathf.CeilToInt(n.intervalo - kElimT), Order().Count));
            foreach (var o in n.estrelas) if (o.tipo == "lider") { sb.Append(L.F("\n<color=#F5C21B>Na liderança: {0} s</color>", Mathf.FloorToInt(kLeadT))); break; }
            string sig = sb.ToString();
            if (sig == kObjSig) return;
            kObjSig = sig;
            kObjBox.Clear();
            Text(n.nome.ToUpperInvariant(), "k-obj-title", kObjBox);
            Text(sig, "k-obj-text", kObjBox);
        }

        // ---------- resultado ----------

        void ShowResult()
        {
            if (kScreen == KScreen.Result) return;
            CareerScreen(KScreen.Result);
            var box = kResBox.Q("res");
            box.Clear();
            var n = KNode;
            if (kInterim) { if (IsChamp) ShowChampHeat(box); else ShowHeat(box); return; }
            var stars = Text("☆☆☆", "k-res-stars", box);
            for (int i = 0; i < kGot; i++)
            {
                int k = i + 1;
                box.schedule.Execute(() => stars.text = Stars(k)).ExecuteLater(300 + 400 * i);   // uma estrela de cada vez
            }
            if (kGot == 3) box.schedule.Execute(Fogos).ExecuteLater(1500);
            string head = IsChamp ? (kRes.posicao == 1 ? L.F("Campeão da {0}!", KRegion.nome) : L.F("Você terminou em {0}º · {1}", kRes.posicao, n.nome))
                : IsRival ? (kWins > kLosses ? L.F("Você venceu a série · {0} × {1}", kWins, kLosses) : L.F("{0} venceu a série · {1} × {2}", n.rival, kLosses, kWins))
                : kOut && kElimPos == 1 ? L.T("Último de pé: você venceu!")
                : kOut && kElimPos > 1 ? L.F("Eliminado em {0}º lugar", kElimPos)
                : kOut ? L.F("Fora: mais de {0} {1}", n.limite, (n.limite == 1 ? L.T("saída") : L.T("saídas")))
                : n.tipo == "relogio" ? (kRes.melhorVolta >= 0f ? L.F("Melhor volta {0}", Fmt(kRes.melhorVolta)) : L.T("Nenhuma volta completa"))
                : !kRes.terminou ? L.T("Não terminou") : L.F("{0}º lugar · {1}", kRes.posicao, Fmt(kRes.tempo));
            Text(head, "k-title", box);
            if (IsRival)
            {
                string fala = kWins > kLosses ? n.rivalDerrota : n.rivalVitoria;   // a fala é do rival: ele perdeu ou ganhou
                if (!string.IsNullOrEmpty(fala)) Text($"{n.rival}: “{fala}”", "k-sub", box);
            }
            Text(kGot == 0 ? L.T("Não foi desta vez.") : kNew > 0 ? $"+{kNew} {(kNew == 1 ? L.T("estrela nova") : L.T("estrelas novas"))}" : L.T("Sem estrela nova."), "k-sub", box);
            if (kPurse > 0) Text(L.F("Prêmio do {0}º lugar: ◎ {1}", kRes.posicao, kPurse), "k-coins", box);
            Text(L.F("+{0} moedas  ·  ◎ {1}  ·  gaste na garagem do carro (G no mapa)", kCoins, Carteira.D.moedas), "k-coins", box);
            for (int i = 0; i < n.estrelas.Length; i++)
            {
                var o = Career.Meta(kSave, n, i);
                bool ok = kGot > 0 && Career.Cumpre(o, kRes);
                Text($"{(ok ? "<color=#3DBE74>✓</color>" : "<color=#F07A3A>✗</color>")}  {Career.Texto(o)}", "k-goal", box);
            }
            foreach (var x in NewlyOpened()) Text(L.F("Abriu: {0}", x), "k-open", box);
            foreach (var x in kModelsNew) Text(L.F("Modelo novo: {0}. Vale em todos os modos (cartão Carro).", x), "k-open", box);
            foreach (var i in kItemsNew) Text(L.F("Ganhou: {0}", Career.ItemTexto(i)), "k-open", box);
            if (IsChamp && kFinalTable != null)
            {
                ChampTable(box, kFinalChamp, kFinalTable);
                if (kRes.posicao == 1 && Career.IsFinal(KRegion, n))
                    Text(kRegion + 1 < Career.Def.regioes.Length && !Career.RegionOpen(kSave, kRegion + 1)
                        ? L.F("Para abrir {0}: {1} estrelas nas regiões anteriores (você tem {2}).", Career.Def.regioes[kRegion + 1].nome, Career.Def.regioes[kRegion + 1].estrelasAbrir, Career.StarsBefore(kSave, kRegion + 1))
                        : kRegion + 1 < Career.Def.regioes.Length ? L.F("Abriu: {0} ({1} faixas)", Career.Def.regioes[kRegion + 1].nome, Career.Def.regioes[kRegion + 1].faixas) : L.T("As próximas regiões ainda estão sendo construídas."), "k-open", box);
            }
            var row = El("row k-res-row", box);
            Btn(L.T("Correr de novo"), CareerRun, "btn", row);
            Btn(L.T("Mapa (Esc)"), () => CareerScreen(KScreen.Map), "btn", row);
            Btn(L.T("Próxima prova (Enter)"), CareerNext, "btn btn--primary", row);
            PlayCenas(kCenasNew, null);
        }

        // Rival, no meio da série: quem ganhou a bateria e o placar.
        void ShowHeat(VisualElement box)
        {
            var n = KNode;
            bool won = kRes.terminou && kRes.posicao == 1;
            Text(L.F("Bateria {0} de {1}", kHeat + 1, n.baterias), "k-sub", box);
            Text(won ? L.T("Você venceu a bateria") : L.F("{0} venceu a bateria", n.rival), "k-title", box);
            Text(L.F("Você {0} × {1} {2}", kWins, kLosses, n.rival), "k-res-score", box);
            Text(L.T("Na próxima, vocês trocam de trilho."), "k-sub", box);
            var row = El("row k-res-row", box);
            Btn(L.T("Desistir (Esc)"), () => CareerScreen(KScreen.Map), "btn", row);
            Btn(L.T("Próxima bateria (Enter)"), NextHeat, "btn btn--primary", row);
        }

        void NextHeat() { kHeat++; RunHeat(); }

        // Provas que esta corrida abriu: a 1ª estrela aqui (antes não tinha nenhuma) e nenhuma outra porta delas aberta.
        List<string> NewlyOpened()
        {
            var list = new List<string>();
            if (kGot == 0 || kNew != kGot) return list;
            foreach (var u in Progresso.Pecas) if (u.no == KNode.id) list.Add(L.F("peça nova no construtor: {0}", u.nome));
            foreach (var x in KRegion.nos)
            {
                if (x.depois == null || System.Array.IndexOf(x.depois, KNode.id) < 0) continue;
                bool other = false;
                foreach (var d in x.depois) if (d != KNode.id && Career.Stars(kSave, d) > 0) other = true;
                if (!other) list.Add(x.nome);
            }
            return list;
        }

        void CareerNext()
        {
            kSel = FirstOpen();
            CareerScreen(KScreen.Map);
            kCard = true;
            DrawMapUI();
        }

        // ---------- teclas ----------

        void CareerKeys()
        {
            var kb = Keyboard.current;
            if (kb == null || IsTyping || keysOpen) return;
            bool esc = kb.escapeKey.wasPressedThisFrame, enter = kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame || AnyPadStart();
            if (CenaOn) { if (esc) CenaClose(); else if (enter || kb.spaceKey.wasPressedThisFrame) CenaNext(); return; }
            if (GarageOpen) { if (esc || kb.gKey.wasPressedThisFrame) ShowGarage(false); return; }
            if (kScreen == KScreen.Map && kb.gKey.wasPressedThisFrame) { ShowGarage(true); return; }
            switch (kScreen)
            {
                case KScreen.Map:
                    if (kb.rightArrowKey.wasPressedThisFrame || kb.downArrowKey.wasPressedThisFrame) CareerStep(1);
                    if (kb.leftArrowKey.wasPressedThisFrame || kb.upArrowKey.wasPressedThisFrame) CareerStep(-1);
                    if (enter) { if (kCard) CareerRun(); else { kCard = true; DrawMapUI(); } }
                    else if (esc) { if (kCard) { kCard = false; DrawMapUI(); } else CareerScreen(KScreen.Saves); }
                    break;
                case KScreen.Saves:
                    if (esc) CareerExit();
                    break;
                case KScreen.Race:
                    if (esc && sim.phase != RaceSim.Phase.Done) CareerPause(!kPause);
                    break;
                case KScreen.Result:
                    if (enter) { if (kInterim) { if (IsChamp) ChampGo(); else NextHeat(); } else CareerNext(); }
                    else if (esc) CareerScreen(KScreen.Map);
                    break;
            }
        }

        static string Stars(int n) => new string('★', n) + new string('☆', 3 - n);
        static string TipoNome(string t) => t == "relogio" ? L.T("Contra o relógio") : t == "corrida" ? L.T("Corrida") : t == "desafio" ? L.T("Desafio") : t == "rival" ? L.T("Rival") : t == "construtor" ? L.T("Construtor") : t == "campeonato" ? L.T("Campeonato") : t;

        // ---------- construtor (seção 72) ----------

        bool kBuilding, kRunBuilt, kRunNext, kBackToMap;
        int kCoins, kPurse;
        readonly List<string> kModelsNew = new List<string>();
        readonly List<Career.ItemDef> kItemsNew = new List<Career.ItemDef>();
        TrackSave kUserTrack, kBuilt;
        VisualElement kBuildBox;
        Label kBuildTitle, kBuildRules, kBuildInfo;
        float kBuildT;

        TrackSave SavedBuilt(NodeDef n)
        {
            var ns = Career.Of(kSave, n.id);
            if (ns == null || string.IsNullOrEmpty(ns.pista)) return null;
            try { return TrackSave.FromJson(ns.pista); } catch { return null; }
        }

        static string BuildRules(NodeDef n)
        {
            var sb = new System.Text.StringBuilder(L.T("Monte a pista: "));
            sb.Append(string.Join(", ", System.Array.ConvertAll(n.pecas ?? new string[0], Career.PieceName)));
            sb.Append(L.T(" e as peças que você já abriu"));
            sb.Append(Career.RampasOk(n) ? L.T(" (com rampas)") : L.T(" (sem rampas)"));
            if (n.maxPecas > 0) sb.Append(L.F(" · no máximo {0} peças", n.maxPecas));
            if (n.exigir != null && n.exigir.Length > 0) sb.Append(L.T(" · use pelo menos: ") + string.Join(", ", System.Array.ConvertAll(n.exigir, Career.PieceName)));
            return sb.ToString();
        }

        // Vai para o Construtor com as regras da prova. A pista do jogador fica guardada e volta no fim.
        void StartBuild()
        {
            var n = KNode;
            if (n == null) return;
            kUserTrack = builderStash ?? builder.ToSave();
            kBuilding = true;
            // As peças da prova valem, mesmo sem ser suas, e as que o jogador já abriu também.
            TrackBuilder.AllowedEntry = e => Career.PieceOk(n, e.def.Id, e.rise);
            TrackBuilder.MaxPieces = n.maxPecas;
            TrackBuilder.RuleNotice = L.T("Esta peça não vale nesta prova.");
            TrackBuilder.GapOk = null;
            TrackBuilder.BoardLimit = 0;        // a prova tem as suas regras: sem mesa e sem pagar (seção 94)
            TrackBuilder.SaveGate = null;
            TrackBuilder.RiseOk = () => Career.RampasOk(n);
            TrackBuilder.LockTip = _ => L.T("Não vale nesta prova.");
            TrackCloser.Allowed = id => Career.PieceOk(n, id, 0);
            panel.SetMode(Mode.Build);
            var old = kBuilt ?? SavedBuilt(n);
            if (old != null) builder.Load(old); else builder.NewTrack(KRegion.faixas);
            builder.TrackName = L.F("Carreira · {0}", n.nome);
            panel.RefreshAllowed();
            panel.FrameTrack();
            kBuildTitle.text = L.F("{0} · monte a pista", n.nome);
            kBuildRules.text = BuildRules(n);
            kBuildBox.style.display = DisplayStyle.Flex;
            kBuildT = 0f;
        }

        // A cada 0,2 s: peças usadas e se a pista já vale.
        void BuildTick()
        {
            if ((kBuildT -= Time.unscaledDeltaTime) > 0f) return;
            kBuildT = 0.2f;
            var n = KNode;
            int used = builder.pieces.Count - 1;
            string why = Career.CheckBuild(n, builder.ToSave());
            kBuildInfo.text = L.F("Peças: {0}{1}\n", used, (n.maxPecas > 0 ? L.F(" de {0}", n.maxPecas) : "")) + (why == "" ? L.T("<color=#3DBE74>✓ A pista vale. Pode correr.</color>") : $"<color=#F07A3A>{why}</color>");
        }

        void EndBuild()
        {
            kBuilding = false;
            OnProfileChanged();                 // voltam as travas da Loja
            kBuildBox.style.display = DisplayStyle.None;
            builder.ShowTrack(kUserTrack);
            try { TrackLibrary.SaveDraft(kUserTrack); } catch { }       // o rascunho volta a ser a pista do jogador
        }

        void BuildDone()
        {
            var t = builder.ToSave();
            t.faixas = KRegion.faixas;
            t.nome = L.F("Carreira · {0}", KNode.nome);           // nome próprio: não sobrescreve uma pista do jogador na biblioteca
            string why = Career.CheckBuild(KNode, t);
            if (why != "") { panel.Toast(why); return; }
            kBuilt = t;
            EndBuild();
            kRunBuilt = true;
            panel.SetMode(Mode.Career);
        }

        void BuildCancel()
        {
            EndBuild();
            kBackToMap = true;
            panel.SetMode(Mode.Career);
        }

        // Na prova da carreira: o jogador é "VOCÊ" e o rival tem nome e cor (placar de cima, controles, etiquetas).
        bool CareerRacing => panel.CareerMode && kScreen != KScreen.Map && kScreen != KScreen.Saves;
        // O jogador (carro 0) na carreira sem o objeto que abre esse controle (seção 104).
        bool Locked(int k, string item) => k == 0 && CareerRacing && kSave != null && !Career.Has(kSave, item);
        // Os outros carros das provas comuns têm o nome e a cor de um piloto da região (kGrid, Career.Grid), nunca "robô".
        readonly PilotoDef[] kGrid = new PilotoDef[RaceSim.MaxCars];
        string CareerName(int k) => !CareerRacing ? null : k == 0 ? L.T("VOCÊ") : IsChamp ? ChampName(k) : k == 1 && IsRival ? KNode.rival.ToUpperInvariant()
                                  : kGrid[k] != null ? L.T(kGrid[k].nome).ToUpperInvariant() : null;
        Color? CareerColor(int k) => !CareerRacing ? null : IsChamp ? ChampColor(k) : k == 1 && IsRival && ColorUtility.TryParseHtmlString(KNode.rivalCor, out var c) ? c
                                   : kGrid[k] != null && ColorUtility.TryParseHtmlString(kGrid[k].cor, out var g) ? g : (Color?)null;
    }
}
