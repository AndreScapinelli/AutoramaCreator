using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Autorama
{
    // Painel do construtor em UI Toolkit: paleta com ícones e prévia fantasma, peça selecionada, resumo,
    // sequência, "Minhas pistas" com miniaturas, réguas da mesa (1, 2, 3… / A, B, C…) e célula sob o mouse.
    [RequireComponent(typeof(UIDocument))]
    public class BuilderPanel : MonoBehaviour
    {
        public TrackBuilder builder;
        public TopDownCamera cam;
        public StyleSheet styles;

        static BuilderPanel instance;

        // O mouse está em cima de algo do painel? (posição do Input System, y para cima)
        public static bool PointerOverUI(Vector2 screen)
        {
            var root = instance ? instance.root : null;
            if (root?.panel == null) return false;
            var p = RuntimePanelUtils.ScreenToPanel(root.panel, new Vector2(screen.x, Screen.height - screen.y));
            return root.panel.Pick(p) != null;
        }

        // Algum campo de texto está recebendo o teclado? Aí os atalhos ficam desligados.
        public static bool IsTyping
        {
            get
            {
                var fe = instance ? instance.root?.focusController?.focusedElement as VisualElement : null;
                return fe != null && (fe is TextField || fe.GetFirstAncestorOfType<TextField>() != null);
            }
        }

        // ---------- Abas Construtor / Corrida / Campeonato / Online ----------

        public enum Mode { Build, Race, Champ, Online, Career, Desafio }
        public Mode CurrentMode { get; private set; }
        public bool RaceMode => CurrentMode == Mode.Race || CurrentMode == Mode.Champ || CurrentMode == Mode.Career || CurrentMode == Mode.Desafio || (CurrentMode == Mode.Online && OnlineRacing);        // corrida ou campeonato: os carrinhos andam
        public bool OnlineRacing { get; private set; }            // campeonato online em andamento: a aba Online vira a tela de corrida
        public void SetOnlineRacing(bool on) { OnlineRacing = on; Refresh(); }
        public bool ChampMode => CurrentMode == Mode.Champ;
        public bool OnlineMode => CurrentMode == Mode.Online;
        public bool CareerMode => CurrentMode == Mode.Career;
        public bool DesafioMode => CurrentMode == Mode.Desafio;      // desafio semanal (seção 107)
        public bool Locked => CurrentMode != Mode.Build;          // fora do construtor a pista não se edita
        public static bool EditLocked => instance && (instance.Locked || instance.MenuOpen);
        // Tela inicial: aparece ao abrir o jogo; escolher um modo (ou um convite da Steam) fecha.
        public bool MenuOpen { get; private set; }
        VisualElement startMenu;
        public event System.Action<Mode> ModeChanged;
        public VisualElement RaceBox => raceBox;          // conteúdo da aba Corrida na barra lateral
        public VisualElement ChampBox => champBox;        // conteúdo da aba Campeonato
        public VisualElement OnlineBox => onlineBox;      // conteúdo da aba Online
        public VisualElement CareerBox => careerBox;      // conteúdo da aba Carreira (seção 68)
        public VisualElement Root => root;                // camada por cima da mesa (controles dos jogadores, luzes)
        public float SideWidth => sideVisible && side != null && !Plataforma.Mobile ? side.layout.width : 0f;     // no celular a gaveta fica embaixo

        public void SetMode(Mode m)
        {
            if (MenuOpen && !(OnlineRacing && m != Mode.Online)) ShowMenu(false);
            if (m == CurrentMode) return;
            if (OnlineRacing && m != Mode.Online) { Say(L.T("Termine o campeonato online (ou saia da sala) antes de trocar de aba.")); return; }
            CurrentMode = m;
            panelTitle.text = m switch { Mode.Race => L.T("CORRIDA"), Mode.Champ => L.T("CAMPEONATO"), Mode.Online => L.T("ONLINE"), Mode.Career => L.T("CARREIRA"), Mode.Desafio => L.T("DESAFIO"), _ => L.T("CONSTRUTOR") };
            buildBox.style.display = m == Mode.Build ? DisplayStyle.Flex : DisplayStyle.None;
            raceBox.style.display = m == Mode.Race ? DisplayStyle.Flex : DisplayStyle.None;
            champBox.style.display = m == Mode.Champ ? DisplayStyle.Flex : DisplayStyle.None;
            onlineBox.style.display = m == Mode.Online ? DisplayStyle.Flex : DisplayStyle.None;
            careerBox.style.display = m == Mode.Career ? DisplayStyle.Flex : DisplayStyle.None;
            if (m != Mode.Build) closeBtn.style.display = DisplayStyle.None;      // "Fechar circuito" é do Construtor: fora dele, pista aberta nem aparece
            if (Locked) { builder.CancelAutoClose(); builder.HideGhost(); builder.SetHoverCell(null); hover = null; }
            root.focusController?.focusedElement?.Blur();
            ModeChanged?.Invoke(m);
            if (Plataforma.Mobile && (m == Mode.Race || m == Mode.Champ) && !sideVisible) SetSide(true);     // celular: a gaveta já abre com o que montar
            Refresh();
        }

        public void SetStatus(string text, string cls)
        {
            statusBox.RemoveFromClassList("status--ok"); statusBox.RemoveFromClassList("status--warn");
            if (!string.IsNullOrEmpty(cls)) statusBox.AddToClassList(cls);
            statusText.text = text;
        }

        public void Toast(string text) => Say(text);

        UIDocument doc;
        VisualElement buildBox, raceBox, champBox, onlineBox, careerBox;
        Label panelTitle;
        VisualElement root, side, content, showTab, topRuler, leftRuler, info, scaleBar;
        VisualElement statusBox, statusDot, selectedBox, summaryBox, seqBox, libList;
        Label statusText, hint, cellLabel, scaleText, toast, viewBadge;
        // Sobre a mesa, no construtor: o selo de status (com a ação que resolve) e a barra de ações.
        VisualElement tableWrap, tableStatus, tableDot, actionBar, palBar;
        Label tableText, tableEst;
        // Duração estimada (seção 91): refeita só quando a pista muda (Segments é uma lista nova a cada mudança).
        List<Segment> estSegs; float estVmax;
        Button tableClose, tableShow, tableRace, barUndo, barRedo, barFlip, barRemove, bar3D;
        TextField nameField;
        Button undoBtn, redoBtn, viewBtn, saveAsBtn, closeBtn, endFrontBtn, endBackBtn;

        VisualElement closeBox, closeFill;
        Label closeLabel;
        bool wasClosing;

        // A busca roda aos poucos, quadro a quadro (PumpClose), com barra de progresso e botão de cancelar.
        void AutoClose()
        {
            string msg = builder.BeginAutoClose();
            if (!string.IsNullOrEmpty(msg)) Say(msg);
            UpdateCloseBox();
        }

        void PumpClose()
        {
            if (builder.Closing)
            {
                if (builder.PumpAutoClose(8) && builder.Info != null && builder.Info.closed) FrameTrack();
            }
            UpdateCloseBox();
        }

        void UpdateCloseBox()
        {
            var job = builder.CloseJob;
            bool on = job != null;
            closeBox.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            if (on)
            {
                closeBtn.style.display = DisplayStyle.None;
                closeLabel.text = L.F("{0}  ({1:0} s)", L.T(job.Status), job.Elapsed);
                closeFill.style.width = Length.Percent(Mathf.Clamp01(job.Progress) * 100f);
            }
            if (wasClosing && !on) Refresh();                 // volta o botão de fechar
            wasClosing = on;
        }
        readonly List<Label> colLabels = new List<Label>(), rowLabels = new List<Label>();
        List<TrackLibrary.Entry> library = new List<TrackLibrary.Entry>();
        int libRatings; float libRatingsAt;
        string armed;
        float armedUntil, toastUntil;
        bool sideVisible = true, framed;
        Vector2Int? hover;


        // ---------- Montagem ----------

        // Celular em pé (docs/MOBILE.md): uma cópia do PanelSettings que casa a largura (430 de referência), sem mexer no asset.
        void Awake()
        {
            if (!Plataforma.Mobile) return;
            var d = GetComponent<UIDocument>();
            if (d.panelSettings == null) return;
            var ps = Instantiate(d.panelSettings);
            ps.referenceResolution = new Vector2Int(430, 932);
            ps.match = Screen.height > Screen.width ? 0f : 1f;
            d.panelSettings = ps;
        }

        void OnEnable()
        {
            instance = this;
            doc = GetComponent<UIDocument>();
            root = doc.rootVisualElement;
            root.Clear();
            if (styles) root.styleSheets.Add(styles);
            root.AddToClassList("root");
            root.EnableInClassList("mobile", Plataforma.Mobile);
            root.pickingMode = PickingMode.Ignore;
            L.AplicaFonte(root);                      // japonês: fonte com kanji (seção 88)
            BuildLayout();
            builder.Changed += Refresh;
            builder.Notice += Say;
            builder.Shifted += cam.Nudge;
            RefreshLibrary();
            Refresh();
            root.RegisterCallback<GeometryChangedEvent>(OnFirstLayout);
        }

        void OnDisable()
        {
            if (builder) { builder.Changed -= Refresh; builder.Notice -= Say; builder.Shifted -= cam.Nudge; }
            Carteira.Changed -= RefreshWallet;
            if (instance == this) instance = null;
        }

        // Na primeira vez que o painel tem tamanho: em tela estreita começa escondido; depois enquadra a pista.
        void OnFirstLayout(GeometryChangedEvent e)
        {
            if (root.layout.width <= 0) return;
            root.UnregisterCallback<GeometryChangedEvent>(OnFirstLayout);
            L.AplicaFonte(root.panel?.visualTree);    // as listas suspensas abrem na raiz do painel
            if (root.layout.width < 760f) SetSide(false);
            root.schedule.Execute(FrameTrack).ExecuteLater(30);
        }

        // Lista de pistas com altura máxima (.lista-pistas): passa disso, rola.
        internal static ScrollView Caixa(VisualElement parent)
        {
            var s = new ScrollView(ScrollViewMode.Vertical);
            s.AddToClassList("lista-pistas");
            s.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            parent?.Add(s);
            return s;
        }

        internal static VisualElement El(string cls, VisualElement parent = null)
        {
            var e = new VisualElement();
            if (cls != null) foreach (var c in cls.Split(' ')) e.AddToClassList(c);
            parent?.Add(e);
            return e;
        }

        internal static Label Text(string text, string cls, VisualElement parent = null)
        {
            var l = new Label(Plataforma.SemTecla(text));
            if (cls != null) foreach (var c in cls.Split(' ')) l.AddToClassList(c);
            parent?.Add(l);
            return l;
        }

        internal static Button Btn(string text, System.Action onClick, string cls = "btn", VisualElement parent = null)
        {
            var b = new Button(onClick) { text = Plataforma.SemTecla(text) };
            foreach (var c in cls.Split(' ')) b.AddToClassList(c);
            parent?.Add(b);
            return b;
        }

        // Dica própria (proposta D): o UI Toolkit não desenha o tooltip no jogo. Parou o mouse 0,4 s em cima de algo
        // que tem tooltip (ou dentro dele), aparece um balão perto do ponteiro; mexeu para fora ou clicou, some.
        Label tip;
        VisualElement tipOwner;
        IVisualElementScheduledItem tipJob;
        Vector2 tipAt;
        void BuildTip()
        {
            tip = Text("", "tip", root);
            tip.pickingMode = PickingMode.Ignore;
            tip.style.display = DisplayStyle.None;
            root.RegisterCallback<PointerMoveEvent>(e =>
            {
                tipAt = e.localPosition;
                VisualElement t = e.target as VisualElement;
                while (t != null && string.IsNullOrEmpty(t.tooltip)) t = t.parent;
                if (t == tipOwner) return;
                tipOwner = t;
                tip.style.display = DisplayStyle.None;
                tipJob?.Pause();
                if (t != null) tipJob = root.schedule.Execute(ShowTip).StartingIn(400);
            }, TrickleDown.TrickleDown);
            root.RegisterCallback<PointerDownEvent>(_ => { tipJob?.Pause(); tip.style.display = DisplayStyle.None; }, TrickleDown.TrickleDown);
            // Tutorial (seção 102.5): clique fora do que o passo deixa (e das abas da paleta) não chega a ninguém; o destaque pulsa.
            root.RegisterCallback<PointerDownEvent>(e => { if (ClickGate != null && !ClickGate(e.target as VisualElement)) e.StopImmediatePropagation(); }, TrickleDown.TrickleDown);
            root.schedule.Execute(() => root.ToggleInClassList("tut-pulse")).Every(450);
        }

        void ShowTip()
        {
            if (tipOwner == null || tipOwner.panel == null || string.IsNullOrEmpty(tipOwner.tooltip) || tipOwner.resolvedStyle.display == DisplayStyle.None) return;
            tip.text = tipOwner.tooltip;
            tip.style.display = DisplayStyle.Flex;
            tip.BringToFront();
            float w = root.layout.width, h = root.layout.height;
            tip.style.left = Mathf.Min(tipAt.x + 14f, w - 340f);
            tip.style.top = tipAt.y + 22f > h - 60f ? tipAt.y - 44f : tipAt.y + 22f;
        }

        // "?" nas seções (proposta D): os parágrafos fixos de explicação (.hint com texto já na montagem) ficam
        // escondidos e um botão "?" no título mostra e esconde. Os .hint que nascem vazios são avisos que mudam
        // com o jogo (ex.: "feche o circuito") e continuam sempre à mostra.
        internal static void FoldHints(VisualElement root)
        {
            root.Query(className: "section").ForEach(sec =>
            {
                var title = sec.Q<Label>(className: "h2");
                if (title == null || title.parent != sec || sec.Q(className: "sec-head") != null) return;
                var fixos = new List<VisualElement>();
                foreach (var c in sec.Children())
                    if (c is Label l && l.ClassListContains("hint") && !string.IsNullOrEmpty(l.text)) fixos.Add(c);
                if (fixos.Count == 0) return;
                var head = El("sec-head");
                sec.Insert(sec.IndexOf(title), head);
                head.Add(title);
                bool open = false;
                Button q = null;
                q = Btn("?", () =>
                {
                    open = !open;
                    foreach (var f in fixos) f.style.display = open ? DisplayStyle.Flex : DisplayStyle.None;
                    q.EnableInClassList("sec-q--on", open);
                }, "btn sec-q", head);
                q.tooltip = L.T("Como funciona");
                foreach (var f in fixos) f.style.display = DisplayStyle.None;
            });
        }

        // Botão com ícone desenhado (UiIcon) e texto; sem texto, só o ícone.
        internal static Button IconBtn(string text, string icon, System.Action onClick, string cls = "btn", VisualElement parent = null)
        {
            var b = Btn("", onClick, cls + " btn--icon", parent);
            b.Add(new UiIcon(icon, "btn-ico"));
            if (!string.IsNullOrEmpty(text)) Text(text, "btn-label", b).pickingMode = PickingMode.Ignore;
            return b;
        }

        VisualElement Section(string title)
        {
            var s = El("section", buildBox);
            Text(title, "h2", s);
            return s;
        }

        Image Icon(string name, string cls)
        {
            var img = new Image { image = IconTex(name), scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore };
            img.AddToClassList(cls);
            return img;
        }

        // Na pista de 4 carros, o ícone da peça larga ("icone4-…"); se ainda não existir, o de 2 trilhos.
        Texture2D IconTex(string name)
        {
            if (builder.Faixas >= 4 && name.StartsWith("icone-"))
            {
                // Pista de 6: "icone6-…", e se faltar, o de 4.
                Texture2D t = builder.Faixas >= 6 ? builder.theme.Icon($"icone{builder.Faixas}-" + name.Substring(6)) : null;
                t = t != null ? t : builder.theme.Icon("icone4-" + name.Substring(6));
                if (t != null) return t;
            }
            return builder.theme.Icon(name);
        }

        readonly List<(Image img, string name)> paletteIcons = new List<(Image, string)>();
        readonly List<(Button tile, PaletteEntry e)> paletteTiles = new List<(Button, PaletteEntry)>();
        readonly List<(Label label, PaletteEntry e)> palettePrices = new List<(Label, PaletteEntry)>();
        Button saveBig; Label saveCost, walletLabel; VisualElement saveBox;

        // Moedas da carteira (seção 94) no bloco de salvar do construtor.
        void RefreshWallet()
        {
            if (walletLabel != null) walletLabel.text = L.F("Suas moedas: {0}", PiecePrice.Money(Carteira.D.moedas));
            DrawMesa();
        }

        // Mesa (seção 94) no construtor: a sua e a próxima, com o botão de comprar.
        VisualElement mesaBox;
        void DrawMesa()
        {
            if (mesaBox == null) return;
            mesaBox.Clear();
            if (Progresso.All) Text(L.T("Desbloquear tudo ligado: mesa sem limite e peças de graça (teste)."), "small", mesaBox);
            else if (Progresso.Zerou) Text(L.T("Carreira zerada: mesa sem limite, peças e pistas de graça."), "small", mesaBox);
            int cur = Mathf.Clamp(Carteira.D.mesa, 0, Carteira.Mesas.Length - 1);
            var me = Carteira.Mesas[cur];
            Text(L.F("{0} · {1} × {1} células", L.T(me.nome), me.celulas), "stats-val", mesaBox);
            if (cur + 1 >= Carteira.Mesas.Length) return;
            int next = cur + 1;
            var nx = Carteira.Mesas[next];
            Text(L.F("Próxima: {0} · {1} × {1} células", L.T(nx.nome), nx.celulas), "hint", mesaBox);
            string why = Carteira.CanBuyMesa(next);
            var b = Btn(L.F("Comprar · ◎ {0}", nx.preco.ToString("N0", L.Cultura)), () =>
            {
                if (!Carteira.BuyMesa(next)) return;
                Progresso.ApplyGate();
                Say(L.F("{0} comprada.", L.T(nx.nome)));
                Refresh();
            }, "btn btn--accent", mesaBox);
            b.SetEnabled(why == "");
            if (why != "") Text(why, "small", mesaBox);
        }

        // Preço no cartão; peça que a carreira ainda não abriu: "×N" e o cartão marcado (seção 94).
        static void PriceLabel(Label label, PaletteEntry e)
        {
            int mult = PiecePrice.Mult(e.def.Id, e.rise);
            label.text = (mult > 1 ? $"×{mult} · " : "") + PiecePrice.Money(PiecePrice.Of(e.def.Id, e.rise));
            label.EnableInClassList("tile-price--caro", mult > 1);
            label.parent?.EnableInClassList("tile--caro", mult > 1);
        }

        // Tutorial (seção 102): a pista salva, e o destaque nos cartões da paleta e no botão Fechar circuito.
        public event System.Action<TrackSave> TrackSaved;
        public void HighlightTiles(System.Func<PaletteEntry, bool> on)
        {
            foreach (var (tile, e) in paletteTiles) tile.EnableInClassList("tut-hi", on != null && on(e));
        }
        public void HighlightClose(bool on) => tableClose.EnableInClassList("tut-hi", on);
        public void HighlightUndo(bool on) { barUndo.EnableInClassList("tut-hi", on); undoBtn.EnableInClassList("tut-hi", on); }
        public void HighlightRedo(bool on) { barRedo.EnableInClassList("tut-hi", on); redoBtn.EnableInClassList("tut-hi", on); }
        public void HighlightRemove(bool on) => barRemove.EnableInClassList("tut-hi", on);
        public void Highlight3D(bool on) => bar3D.EnableInClassList("tut-hi", on);
        public void HighlightSave(bool on) => saveBox.EnableInClassList("tut-hi", on);
        // null = livre. ClickGate: o elemento clicado pode receber o clique? WorldGate: clique na mesa vale?
        public static System.Func<VisualElement, bool> ClickGate;
        public static System.Func<bool> WorldGate;

        // Construtor da carreira (seção 72): apaga as peças que a prova não deixa usar.
        public void RefreshAllowed()
        {
            foreach (var (tile, e) in paletteTiles)
            {
                bool ok = TrackBuilder.AllowedEntry == null || TrackBuilder.AllowedEntry(e);
                tile.SetEnabled(ok);
                tile.tooltip = ok ? L.F("{0} · {1} (tecla {2})", L.T(e.label), L.T(e.sub), KeyName(e.key)) : (TrackBuilder.LockTip?.Invoke(e) ?? L.T("Não vale aqui."));
                int mult = PiecePrice.Mult(e.def.Id, e.rise);
                if (ok && mult > 1) tile.tooltip += " · " + L.F("{0} Até lá, custa {1}× o preço.", Progresso.LockText(e.def.Id), mult);
            }
            foreach (var (label, e) in palettePrices) PriceLabel(label, e);
        }
        Button kind2Btn, kind4Btn, kind6Btn, kind8Btn;
        Label subtitle;
        int iconsFor;

        // A paleta e o título acompanham o tipo da pista (2 ou 4 carros).
        void RefreshKind()
        {
            int f = builder.Faixas;
            kind2Btn.EnableInClassList("btn--on", f == 2);
            kind4Btn.EnableInClassList("btn--on", f == 4);
            kind6Btn.EnableInClassList("btn--on", f == 6);
            kind8Btn.EnableInClassList("btn--on", f == 8);
            subtitle.text = L.F("PISTA DE {0} TRILHOS", f);
            if (iconsFor == f) return;
            iconsFor = f;
            foreach (var (img, name) in paletteIcons) img.image = IconTex(name);
            foreach (var (label, e) in palettePrices) PriceLabel(label, e);
        }

        // Trocar o tipo adapta a pista aberta: a mesma forma, com a largura e os trilhos do tipo novo (Ctrl+Z desfaz).
        void ChooseKind(int faixas)
        {
            if (builder.Faixas == faixas) return;
            if (!Progresso.FaixasOk(faixas)) { Say(L.F("Pista de {0} trilhos: abre na carreira.", faixas)); return; }
            builder.AdaptTo(faixas);
            FrameTrack();
            Say(builder.pieces.Count > 1 ? L.F("Pista adaptada para {0} carros.", faixas) : L.F("Pista de {0} carros.", faixas));
        }

        void BuildLayout()
        {
            // Réguas primeiro (ficam embaixo do painel), sem capturar o mouse.
            topRuler = El("ruler-top", root); topRuler.pickingMode = PickingMode.Ignore;
            leftRuler = El("ruler-left", root); leftRuler.pickingMode = PickingMode.Ignore;
            info = El("info", root); info.pickingMode = PickingMode.Ignore;
            cellLabel = Text(L.T("Célula —"), "info-text", info);
            scaleBar = El("scale-bar", info);
            scaleText = Text(L.T("1 m"), "scale-text", info);
            viewBadge = Text(L.T("Vista 3D · V volta para a de cima · botão direito gira"), "view-badge", root);
            viewBadge.pickingMode = PickingMode.Ignore;

            side = El("side", root);
            var scroll = new ScrollView(ScrollViewMode.Vertical) { horizontalScrollerVisibility = ScrollerVisibility.Hidden };
            scroll.AddToClassList("side-scroll");
            side.Add(scroll);
            content = El("side-content", scroll.contentContainer);

            var titleRow = El("title-row", content);
            var titles = El("titles", titleRow);
            panelTitle = Text(L.T("CONSTRUTOR"), "title", titles);
            subtitle = Text(L.T("PISTA DE 2 TRILHOS"), "subtitle", titles);
            IconBtn(null, "inicio", () => { if (OnlineRacing) Say(L.T("Termine o campeonato online (ou saia da sala) antes de voltar ao menu.")); else ShowMenu(true); }, "btn icon-btn", titleRow).tooltip = L.T("Tela inicial");
            IconBtn(null, "esconder", () => SetSide(false), "btn icon-btn", titleRow).tooltip = L.T("Esconder o painel (Tab)");


            statusBox = El("status", content);
            statusDot = El("status-dot", statusBox);
            statusText = Text("", "status-text", statusBox);
            closeBtn = Btn(L.T("Fechar circuito (Q)"), AutoClose, "btn btn--accent close-btn", content);
            closeBtn.tooltip = L.T("Completa a pista da ponta até a largada com o mínimo de peças, sem passar por cima da pista. Ctrl+Z desfaz.");

            // Salvar em destaque (seção 95): o botão grande mostra quanto a pista custaria.
            saveBox = El("save-cta", content);
            walletLabel = Text("", "save-cta-wallet", saveBox);
            walletLabel.pickingMode = PickingMode.Ignore;
            Carteira.Changed += RefreshWallet;
            RefreshWallet();
            saveBig = Btn(L.T("Salvar pista"), SaveTrack, "btn btn--primary save-cta-btn", saveBox);
            saveBig.tooltip = L.T("Salva na biblioteca com o nome de Minhas pistas (Ctrl+S)");
            saveCost = Text("", "save-cta-cost", saveBox);
            saveCost.pickingMode = PickingMode.Ignore;

            closeBox = El("close-box", content);
            closeLabel = Text("", "meter-label", closeBox);
            closeFill = El("meter-fill", El("meter", closeBox));
            Btn(L.T("Cancelar (Esc)"), () => builder.CancelAutoClose(), "btn", closeBox).tooltip = L.T("Para a busca. A pista fica como estava.");
            closeBox.style.display = DisplayStyle.None;

            buildBox = El(null, content);
            buildBox.Add(saveBox);     // só no construtor
            mesaBox = El(null, Section(L.T("MESA")));
            DrawMesa();
            raceBox = El(null, content);
            raceBox.style.display = DisplayStyle.None;
            champBox = El(null, content);
            champBox.style.display = DisplayStyle.None;
            onlineBox = El(null, content);
            onlineBox.style.display = DisplayStyle.None;
            careerBox = El(null, content);
            careerBox.style.display = DisplayStyle.None;

            // Tipo da pista: 2, 4, 6 ou 8 carros. Trocar adapta a pista aberta, sem perder peças.
            var kind = Section(L.T("TAMANHO DA PISTA"));
            var kindRow = El("segmented", kind);
            kind2Btn = Btn(L.T("2 trilhos"), () => ChooseKind(2), "btn", kindRow);
            kind4Btn = Btn(L.T("4 trilhos"), () => ChooseKind(4), "btn", kindRow);
            kind6Btn = Btn(L.T("6 trilhos"), () => ChooseKind(6), "btn", kindRow);
            kind6Btn.tooltip = L.T("Pista muito larga, de 6 trilhos (1 célula = o triplo da largura). Campeonatos não misturam os tipos.");
            kind8Btn = Btn(L.T("8 trilhos"), () => ChooseKind(8), "btn", kindRow);
            kind8Btn.tooltip = L.T("Pista enorme, de 8 trilhos (1 célula = 4× a largura). Campeonatos não misturam os tipos.");
            kind2Btn.tooltip = L.T("Pista estreita, de 2 trilhos. Adapta a pista aberta (Ctrl+Z desfaz).");
            kind4Btn.tooltip = L.T("Pista larga, de 4 trilhos (1 célula = o dobro da largura). Campeonatos não misturam os dois tipos.");

            // Paleta
            var pal = Section(L.T("PEÇAS"));
            hint = Text("", "hint", pal);
            var endRow = El("row", pal);
            endFrontBtn = Btn(L.T("Frente ▸"), () => builder.SetBack(false), "btn", endRow);
            endBackBtn = Btn(L.T("◂ Trás"), () => builder.SetBack(true), "btn", endRow);
            endFrontBtn.tooltip = L.T("Encaixa no fim da pista, na seta amarela (E alterna)");
            endBackBtn.tooltip = L.T("Encaixa atrás da largada (E alterna)");
            // Paleta embaixo da mesa (proposta E): uma barra com os grupos em abas e as peças do grupo aberto.
            // As teclas 1–0 continuam valendo para todas as peças, com qualquer aba aberta.
            palBar = El("pal-bar", root);
            var palTabs = El("pal-tabs", palBar);
            var palTiles = El("pal-tiles", palBar);
            var groups = new Dictionary<string, VisualElement>();
            var groupTabs = new List<(Button tab, VisualElement grid)>();
            foreach (var g in new[] { L.T("RETAS"), L.T("CURVAS"), L.T("CURVAS INCLINADAS"), L.T("CRUZAMENTOS E RAMPAS"), L.T("LOOP E SALTO"), L.T("MURO, PARAFUSO E FECHADA"), L.T("COSMÉTICOS") })
            {
                var grid = groups[g] = El("palette", palTiles);
                Button tab = null;
                tab = Btn(g, () =>
                {
                    foreach (var (t, gr) in groupTabs) { t.EnableInClassList("pal-tab--on", t == tab); gr.style.display = t == tab ? DisplayStyle.Flex : DisplayStyle.None; }
                }, "pal-tab", palTabs);
                groupTabs.Add((tab, grid));
                bool first = groupTabs.Count == 1;
                tab.EnableInClassList("pal-tab--on", first);
                grid.style.display = first ? DisplayStyle.Flex : DisplayStyle.None;
            }
            foreach (var e in TrackBuilder.Palette)
            {
                var grid = groups[PaletteGroup(e)];
                var entry = e;
                var tile = new Button(() => { builder.Add(entry); builder.ShowGhost(entry); });
                tile.AddToClassList("tile");
                var tileIcon = Icon(e.icon, "tile-icon");
                paletteIcons.Add((tileIcon, e.icon));
                tile.Add(tileIcon);
                var texts = El("tile-texts", tile); texts.pickingMode = PickingMode.Ignore;
                Text(L.T(e.label), "tile-name", texts).pickingMode = PickingMode.Ignore;
                Text(L.T(e.sub), "tile-sub", texts).pickingMode = PickingMode.Ignore;
                Text(KeyName(e.key), "key", tile).pickingMode = PickingMode.Ignore;
                var price = Text("", "tile-price", tile);
                PriceLabel(price, e);
                price.pickingMode = PickingMode.Ignore;
                palettePrices.Add((price, entry));
                tile.tooltip = L.F("{0} · {1} (tecla {2})", L.T(e.label), L.T(e.sub), KeyName(e.key));
                paletteTiles.Add((tile, entry));
                tile.RegisterCallback<PointerEnterEvent>(_ => builder.ShowGhost(entry));
                tile.RegisterCallback<PointerLeaveEvent>(_ => builder.HideGhost());
                grid.Add(tile);
            }

            // Cosméticos (seção 97): um cartão por item do catálogo; o clique arma, e o clique na mesa põe.
            foreach (var d in EnfeiteCatalog.Itens)
            {
                var def = d;
                var tile = new Button(() => { builder.HideGhost(); builder.Arm(def.id); Say(L.T("Clique na mesa para pôr. R gira o selecionado · Del tira · Esc solta.")); });
                tile.AddToClassList("tile");
                var texts = El("tile-texts", tile); texts.pickingMode = PickingMode.Ignore;
                Text(L.T(def.nome), "tile-name", texts).pickingMode = PickingMode.Ignore;
                Text(L.T(def.grupo), "tile-sub", texts).pickingMode = PickingMode.Ignore;
                Text(PiecePrice.Money(def.preco), "tile-price", tile).pickingMode = PickingMode.Ignore;
                tile.tooltip = L.F("{0} · {1}", L.T(def.nome), L.T(def.grupo));
                groups[L.T("COSMÉTICOS")].Add(tile);
            }

            selectedBox = El(null, Section(L.T("PEÇA SELECIONADA")));
            summaryBox = El(null, Section(L.T("RESUMO")));

            var seq = Section(L.T("SEQUÊNCIA"));
            Text(L.T("Da largada até a ponta, no sentido em que os carrinhos correm."), "hint", seq);
            seqBox = El("seq", seq);

            // Minhas pistas
            var lib = Section(L.T("MINHAS PISTAS"));
            nameField = new TextField { maxLength = 60 };
            nameField.AddToClassList("name-field");
            nameField.RegisterValueChangedCallback(ev => { builder.TrackName = ev.newValue; if (!string.IsNullOrWhiteSpace(ev.newValue)) nameField.RemoveFromClassList("name-field--falta"); });
            nameField.RegisterCallback<KeyDownEvent>(ev =>
            {
                if (ev.keyCode == KeyCode.Return || ev.keyCode == KeyCode.KeypadEnter) { SaveTrack(); nameField.Blur(); }
                if (ev.keyCode == KeyCode.Escape) nameField.Blur();
            }, TrickleDown.TrickleDown);
            nameField.textEdition.placeholder = L.T("Nome da pista");
            saveBox.Insert(1, nameField);      // no bloco de salvar, entre a carteira e o botão
            // Nova pista: a primeira coisa do construtor, em cima do bloco de salvar.
            var newBtn = Btn(L.T("Nova pista"), () => builder.NewTrack(), "btn btn--danger new-track-btn", buildBox);     // do mesmo tipo da atual
            buildBox.Insert(0, newBtn);
            libFilter = new TrackFilter(lib, DrawLibrary);
            libList = El(null, Caixa(lib));
            Text(L.F("Pasta: {0}", TrackLibrary.Folder), "small", lib);

            // Vista e edição
            var view = Section(L.T("VISTA E EDIÇÃO"));
            var viewRow = El("row", view);
            Btn(L.T("Enquadrar (C)"), FrameTrack, "btn", viewRow);
            viewBtn = Btn(L.T("Vista 3D (V)"), () => cam.ToggleTilt(), "btn", viewRow);
            undoBtn = Btn(L.T("Desfazer"), () => builder.Undo(), "btn", viewRow);
            redoBtn = Btn(L.T("Refazer"), () => builder.Redo(), "btn", viewRow);

            var keys = new Foldout { text = L.T("ATALHOS"), value = false };     // recolhido: a lista completa fica em Opções
            keys.AddToClassList("section"); keys.AddToClassList("fold");
            buildBox.Add(keys);
            Text(L.T("<b>1–0, T</b> peças · <b>X/B</b> cruzamento · <b>U/D</b> rampa\n<b>Clique</b> seleciona · <b>F</b> inverte a curva · <b>R</b> gira a largada · <b>E</b> ponta: frente/trás\n<b>Del</b> remove a selecionada · <b>⌫</b> remove a última · <b>Esc</b> solta\n<b>Q</b> fecha o circuito · <b>Ctrl+Z / Ctrl+Y</b> desfazer / refazer\n<b>C</b> enquadra · <b>V</b> vista 3D\n<b>Botão direito</b> move a vista (gira na 3D) · <b>Roda</b> zoom · <b>Tab</b> painel\n<b>Arrastar a largada</b> move a pista inteira"), "small", keys);

            BuildTableTools();

            showTab = IconBtn(L.T("Painel (Tab)"), "painel", () => SetSide(true), "btn show-tab", root);
            showTab.style.display = DisplayStyle.None;

            BuildStartMenu();
            ApplyChrome();
            BuildTip();
            FoldHints(buildBox);

            toast = Text("", "toast", root);
            toast.pickingMode = PickingMode.Ignore;
            toast.style.display = DisplayStyle.None;
        }

        // ---------- Atualização ----------

        void BuildStartMenu()
        {
            // Tela cheia: o logo em cima (seção 85), os cinco modos numa faixa e, no pé, Peças · Opções · Sair.
            startMenu = El("start", root);
            MenuOpen = true;
            var card = El("start-card", startMenu);
            var hero = El("start-hero", card);
            El("start-halo", hero).pickingMode = PickingMode.Ignore;
            hero.Add(logo = new StartLogo());
            var grid = El("start-grid", card);
            void Opt(string title, string sub, string icon, Mode m, string extra = null)
            {
                var b = new Button(() => { ShowMenu(false); SetMode(m); });
                b.AddToClassList("start-opt");
                if (extra != null) b.AddToClassList(extra);
                b.Add(new UiIcon(icon, "start-icon"));
                var t = El("start-texts", b); t.pickingMode = PickingMode.Ignore;
                Text(title, "start-opt-title", t).pickingMode = PickingMode.Ignore;
                Text(sub, "start-opt-sub", t).pickingMode = PickingMode.Ignore;
                grid.Add(b);
            }
            Opt(L.T("Carreira"), L.T("Da garagem ao campeonato nacional"), "carreira", Mode.Career, "start-opt--big");
            Opt(L.T("Corrida"), Plataforma.Mobile ? L.T("Contra o robô ou o seu fantasma") : L.T("Contra amigos no mesmo PC ou contra o robô"), "correr", Mode.Race);
            Opt(L.T("Campeonato"), L.T("Pilotos, etapas, tabela e recordes"), "campeonato", Mode.Champ);
            if (!Plataforma.Mobile)        // celular: sem online por enquanto (docs/MOBILE.md)
            {
                Opt(L.T("Online"), L.T("Partida rápida ou sala com amigos"), "online", Mode.Online);
                Opt(L.T("Desafios"), L.T("Uma pista por dia contra o fantasma do melhor"), "desafio", Mode.Desafio);
            }
            Opt(L.T("Construtor"), L.T("Encaixe as peças e feche o circuito"), "construir", Mode.Build);
            var extra = El("start-extra", startMenu);
            IconBtn(L.T("Peças"), "pecas", () => ShopRequested?.Invoke(), "btn start-btn", extra);
            IconBtn(L.T("Opções"), "opcoes", () => OptionsRequested?.Invoke(), "btn start-btn", extra);
            if (!Plataforma.Mobile) IconBtn(L.T("Sair"), "sair", QuitGame, "btn start-btn", extra);
        }

        // Pedido do botão Opções da tela inicial: quem tem as opções (a RaceController, com as teclas) abre a tela.
        StartLogo logo;
        public event System.Action OptionsRequested;
        // Peças (seção 78): o RaceController abre a tela com o que a carreira já abriu.
        public event System.Action ShopRequested;
        // Testar a pista no construtor (seção 61): o RaceController liga e desliga o carro IA de teste.
        public event System.Action TestRequested;
        public event System.Action RaceHereRequested;
        Button barTest;
        public void SetTestOn(bool on)
        {
            barTest.Q<UiIcon>().Set(on ? "parar" : "correr");
            barTest.tooltip = on ? L.T("Parar o teste") : L.T("Testar a pista com um carro IA (anda mesmo com a pista aberta)");
            barTest.EnableInClassList("btn--accent", on);
        }

        // Sair: fecha o jogo (no Editor, para o Play mode).
        static void QuitGame()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        public void ShowMenu(bool open)
        {
            if (startMenu == null) return;
            // Voltar ao menu encerra o que estava aberto (corrida, campeonato, carreira, lobby): volta ao construtor,
            // que para a simulação, apaga a interface da corrida e a tela dividida. Só a corrida online não larga.
            if (open && CurrentMode != Mode.Build && !OnlineRacing) { MenuOpen = false; SetMode(Mode.Build); }
            MenuOpen = open;
            startMenu.style.display = open ? DisplayStyle.Flex : DisplayStyle.None;
            if (open) logo.Play(); else logo.Stop();
            if (side != null) { ApplyChrome(); root.schedule.Execute(FrameTrack).ExecuteLater(20); }
            if (open) { builder.CancelAutoClose(); builder.HideGhost(); builder.SetHoverCell(null); hover = null; }
            root.focusController?.focusedElement?.Blur();
        }

        static string PaletteGroup(PaletteEntry e)
        {
            if (e.def.IsTwist || e.def.IsFunnel) return L.T("MURO, PARAFUSO E FECHADA");
            if (e.def.GroundOnly) return L.T("LOOP E SALTO");
            if (e.rise != 0 || e.def == PieceCatalog.Cross || e.def == PieceCatalog.CrossS) return L.T("CRUZAMENTOS E RAMPAS");
            if (e.def == PieceCatalog.CurveB || e.def == PieceCatalog.HalfB || e.def == PieceCatalog.HairpinB || e.def == PieceCatalog.HalfCB) return L.T("CURVAS INCLINADAS");
            if (e.def == PieceCatalog.Curve || e.def == PieceCatalog.Half || e.def == PieceCatalog.Hairpin || e.def == PieceCatalog.HalfC) return L.T("CURVAS");
            return L.T("RETAS");
        }

        void BuildTableTools()
        {
            // Selo no topo da mesa: o mesmo status do painel, com o botão que resolve (fechar ou mostrar a sobreposta).
            tableWrap = El("table-status-wrap", root); tableWrap.pickingMode = PickingMode.Ignore;
            tableStatus = El("table-status", tableWrap);
            tableDot = El("status-dot", tableStatus);
            tableText = Text("", "table-status-text", tableStatus);
            tableClose = Btn(L.T("Fechar circuito (Q)"), AutoClose, "btn btn--accent table-btn", tableStatus);
            tableShow = Btn(L.T("Mostrar"), ShowOverlap, "btn table-btn", tableStatus);
            tableShow.tooltip = L.T("Seleciona uma das peças sobrepostas");
            tableRace = IconBtn(L.T("Correr nesta pista"), "correr", () => RaceHereRequested?.Invoke(), "btn btn--accent table-btn", tableStatus);
            tableEst = Text("", "table-est", tableWrap);

            // Barra de ações, no canto de baixo à direita da mesa.
            actionBar = El("action-bar", root);
            Button B(string icon, string tip, System.Action a) { var b = IconBtn(null, icon, a, "btn bar-btn", actionBar); b.tooltip = tip; return b; }
            void Gap() => El("bar-gap", actionBar);
            barTest = B("correr", "", () => TestRequested?.Invoke());
            SetTestOn(false);
            Gap();
            barUndo = B("desfazer", L.T("Desfazer (Ctrl+Z)"), () => builder.Undo());
            barRedo = B("refazer", L.T("Refazer (Ctrl+Y)"), () => builder.Redo());
            Gap();
            barFlip = B("inverter", L.T("Inverter a curva selecionada (F)"), () => builder.FlipSelected());
            B("girar", L.T("Girar a largada (R)"), () => builder.RotateStart());
            barRemove = B("apagar", L.T("Remover a selecionada (Del) ou a última (⌫)"), () => { if (builder.Selected >= 0) builder.RemoveSelected(); else builder.RemoveLast(); });
            Gap();
            B("enquadrar", L.T("Enquadrar a pista (C)"), FrameTrack);
            bar3D = Btn("3D", () => cam.ToggleTilt(), "btn bar-btn", actionBar); bar3D.tooltip = L.T("Vista 3D (V)");
            B("menos", L.T("Afastar"), () => cam.ZoomStep(1.25f));
            B("mais", L.T("Aproximar"), () => cam.ZoomStep(0.8f));
        }

        void ShowOverlap()
        {
            var o = builder.Info.overlaps;
            if (o.Count == 0) return;
            int first = int.MaxValue;
            foreach (int k in o) first = Mathf.Min(first, k);
            if (builder.Selected != first) builder.Select(first);
        }

        void RefreshTableTools(string txt, string cls)
        {
            var i = builder.Info;
            tableText.text = txt;
            tableStatus.RemoveFromClassList("status--ok"); tableStatus.RemoveFromClassList("status--warn");
            if (cls != "") tableStatus.AddToClassList(cls);
            tableClose.style.display = !i.closed && builder.pieces.Count > 1 && i.overlaps.Count == 0 ? DisplayStyle.Flex : DisplayStyle.None;
            tableShow.style.display = i.overlaps.Count > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            tableRace.style.display = i.closed && i.overlaps.Count == 0 && !chromeHidden && TrackBuilder.AllowedEntry == null && TrackBuilder.SaveGate == null ? DisplayStyle.Flex : DisplayStyle.None;
            barUndo.SetEnabled(builder.CanUndo);
            barRedo.SetEnabled(builder.CanRedo);
            bool sel = builder.Selected >= 0;
            barFlip.SetEnabled(sel);
            barRemove.SetEnabled(builder.pieces.Count > 1);
            RefreshEstimate();
        }

        void RefreshEstimate()
        {
            var set = RaceSettings.Load();
            if (builder.Segments == estSegs && set.vmax == estVmax) return;
            estSegs = builder.Segments; estVmax = set.vmax;
            string txt = "";
            if (builder.pieces.Count > 1 && LapEstimate.Run(builder.Segments, builder.Info.closed, builder.Faixas, set, out float first, out float lap))
            {
                if (!builder.Info.closed) txt = L.F("Até a ponta ≈ {0} s", Num(lap));
                else
                {
                    txt = L.F("Volta ≈ {0} s", Num(lap));
                    if (!set.byTime && set.laps > 1)
                    {
                        int tot = Mathf.RoundToInt(first + (set.laps - 1) * lap);
                        txt += L.F(" · {0} voltas ≈ {1}:{2:00}", set.laps, tot / 60, tot % 60);
                    }
                }
            }
            tableEst.text = txt;
            tableEst.style.display = txt != "" ? DisplayStyle.Flex : DisplayStyle.None;
        }

        void Refresh()
        {
            DrawMesa();     // o limite da mesa pode ter mudado (carreira, Desbloquear tudo)
            if (root == null || builder.Info == null) return;
            var i = builder.Info;
            if (Locked) return;              // fora do construtor, o status e a barra lateral são da aba em uso

            // Status
            string txt; string cls;
            if (i.overlaps.Count > 0) { txt = i.closed ? L.F("Circuito fechado, mas há {0} peças sobrepostas", i.overlaps.Count) : L.F("Há {0} peças sobrepostas", i.overlaps.Count); cls = "status--warn"; }
            else if (i.closed) { txt = L.T("Circuito fechado"); cls = "status--ok"; }
            else if (i.closedXY) { txt = L.F("A ponta chega na largada, mas no nível {0}. Desça até o chão", i.endZ); cls = "status--warn"; }
            else if (builder.pieces.Count == 1) { txt = L.T("Só a largada. Adicione peças"); cls = ""; }
            else { txt = L.F("Pista aberta · ponta a {0} cél. da largada", Num(i.gap)); cls = ""; }
            statusBox.RemoveFromClassList("status--ok"); statusBox.RemoveFromClassList("status--warn");
            if (cls != "") statusBox.AddToClassList(cls);
            statusText.text = txt;
            RefreshTableTools(txt, cls);
            // O botão de fechar aparece só quando há o que fechar.
            closeBtn.style.display = !i.closed && builder.pieces.Count > 1 ? DisplayStyle.Flex : DisplayStyle.None;

            hint.text = builder.Back
                ? L.T("Encaixando na <b>ponta de trás</b>, atrás da largada (seta amarela atrás dela). A largada não sai do lugar.")
                : builder.Selected < 0
                ? L.T("Clique para encaixar no <b>fim da pista</b>, onde está a seta amarela. Passe o mouse para ver a peça.")
                : L.F("Encaixando <b>depois da peça {0}</b> ({1}).", builder.Selected + 1, builder.pieces[builder.Selected].Describe().ToLowerInvariant());
            endFrontBtn.EnableInClassList("btn--on", !builder.Back);
            endBackBtn.EnableInClassList("btn--on", builder.Back);

            RefreshKind();
            DrawSelected();
            DrawSummary();
            DrawSequence();

            if (!IsTyping) nameField.SetValueWithoutNotify(builder.TrackName ?? "");
            undoBtn.SetEnabled(builder.CanUndo);
            redoBtn.SetEnabled(builder.CanRedo);
            DrawLibrary();
        }

        void DrawSelected()
        {
            selectedBox.Clear();
            int sel = builder.Selected;
            if (sel < 0)
            {
                Text(L.T("Nenhuma. Clique numa peça da mesa para inserir depois dela, trocar a altura ou remover."), "small", selectedBox);
                return;
            }
            var p = builder.pieces[sel];
            var seg = builder.Segments[sel];
            string height = seg.zIn == seg.zOut ? Level(seg.zIn) : $"{Level(seg.zIn)} → {Level(seg.zOut)}";
            var head = El("sel-head", selectedBox);
            head.Add(Icon(IconOf(p), "sel-icon"));
            var texts = El("sel-texts", head);
            Text(L.F("<b>Peça {0} · {1}</b>", sel + 1, p.Def.Name), "body", texts);
            Text(L.F("{0}{1} cél. · {2}", Side(p), Num(p.Def.CenterLength), height), "small", texts);

            var row = El("row", selectedBox);
            if (sel == 0)
            {
                Btn(L.T("Girar 90° (R)"), builder.RotateStart, "btn", row);
                Btn(L.T("Soltar (Esc)"), () => builder.Select(-1), "btn", row);
                var lv = El("segmented", selectedBox);
                Text(L.T("Altura"), "seg-label", lv);
                if (builder.StartZ > 0) Btn(L.T("Descer"), () => builder.MoveStartLevel(-1), "btn", lv);
                if (builder.StartZ < TrackMath.MaxLevel) Btn(L.T("Subir"), () => builder.MoveStartLevel(1), "btn", lv);
                Text(L.T("Arraste a largada na mesa para mover a pista inteira. Ela não pode ser removida."), "small", selectedBox);
                return;
            }
            if (p.Def.Sided) Btn(L.T("Inverter (F)"), builder.FlipSelected, "btn", row);
            Btn(L.T("Remover (Del)"), builder.RemoveSelected, "btn btn--danger", row);
            Btn(L.T("Soltar (Esc)"), () => builder.Select(-1), "btn", row);
            if (p.Def.IsJump)
            {
                var gv = El("segmented", selectedBox);
                Text(L.T("Vão"), "seg-label", gv);
                for (int v = 1; v <= PieceCatalog.MaxGap; v++)
                {
                    int vao = v;
                    Btn((v > 1 ? L.F("{0} células", v) : L.T("1 célula")), () => builder.SetGap(vao), p.vao == vao ? "btn btn--on" : "btn", gv);
                }
            }
            if (p.Def.IsHairpin)
            {
                var rv = El("segmented", selectedBox);
                Text(L.T("Tamanho"), "seg-label", rv);
                for (int v = 1; v <= PieceCatalog.MaxHairpin; v++)
                {
                    int raio = v;
                    Btn((v > 1 ? L.F("{0} fileiras", v) : L.T("1 fileira")), () => builder.SetHairpin(raio), p.raio == raio ? "btn btn--on" : "btn", rv);
                }
            }
            if (p.Def.Twist == 1)
            {
                var av = El("segmented", selectedBox);
                Text(L.T("Ângulo"), "seg-label", av);
                foreach (int g in PieceCatalog.MuroAngles)
                {
                    int deg = g;
                    Btn(L.F("{0}°", deg), () => builder.SetMuroAngle(deg), (int)p.MuroDeg == deg ? "btn btn--on" : "btn", av);
                }
            }
            if (p.Def.Banked)
            {
                var iv = El("segmented", selectedBox);
                Text(L.T("Inclinação"), "seg-label", iv);
                foreach (int g in PieceCatalog.BankAngles)
                {
                    int deg = g;
                    Btn(L.F("{0}°", deg), () => builder.SetBank(deg), (int)p.BankDeg == deg ? "btn btn--on" : "btn", iv);
                }
            }
            if (p.Def.GroundOnly) return;      // loop e salto não sobem nem descem: sem botões de altura

            var seg2 = El("segmented", selectedBox);
            Text(L.T("Altura"), "seg-label", seg2);
            foreach (var (r, t) in new[] { (1, L.T("Sobe")), (0, L.T("Plana")), (-1, L.T("Desce")) })
            {
                int rise = r;
                Btn(t, () => builder.SetRise(rise), p.rise == rise ? "btn btn--on" : "btn", seg2);
            }
        }

        void DrawSummary()
        {
            summaryBox.Clear();
            var i = builder.Info;
            float cm = builder.cellCm * builder.Scale;     // na pista de 4, a célula tem o dobro da largura
            string M(float cells) => Num(cells * cm / 100f, 2) + L.T(" m");
            var lens = i.laneLengths;
            int lo = 0, hi = 0;
            for (int l = 1; l < lens.Length; l++) { if (lens[l] < lens[lo]) lo = l; if (lens[l] > lens[hi]) hi = l; }
            float diff = lens[hi] - lens[lo];
            Stat(L.T("Peças"), builder.pieces.Count + (i.highCount > 0 ? L.F(" · {0} no alto", i.highCount) : ""));
            int cost = PiecePrice.Total(builder.pieces, builder.enfeites);
            Stat(L.T("Custo"), PiecePrice.Money(cost));
            string pkey = TrackLibrary.Key(builder.TrackName ?? "");
            int due = TrackBuilder.SaveGate != null ? Carteira.APagar(pkey, cost) : 0;
            int back = TrackBuilder.SaveGate != null ? Carteira.Devolve(pkey, cost) : 0;
            if (due > 0 && due != cost) Stat(L.T("A pagar ao salvar"), PiecePrice.Money(due));
            if (back > 0) Stat(L.T("Volta ao salvar"), PiecePrice.Money(back));
            if (saveCost != null) saveCost.text = TrackBuilder.SaveGate == null ? L.F("Custo da pista: {0}", PiecePrice.Money(cost))
                : due > 0 ? L.F("Salvar custa {0} (você tem {1}).", PiecePrice.Money(due), PiecePrice.Money(Carteira.D.moedas))
                : back > 0 ? L.F("Salvar devolve {0}.", PiecePrice.Money(back)) : L.T("Já paga: salvar não custa nada.");
            Stat(L.T("Linha central"), M(i.centerLength));
            for (int l = 0; l < lens.Length; l++) Stat(L.F("Trilho {0}", l + 1), M(lens[l]), LaneSwatch(l));
            Stat(L.T("Mais longo"), diff < 0.01f ? L.T("iguais") : L.F("trilho {0} +{1} cm", hi + 1, Num(diff * cm, 0)) + (lens.Length > 2 ? L.F(" (sobre o {0})", lo + 1) : ""));
            Stat(L.T("Área ocupada"), L.F("{0} × {1} m", Num(i.bounds.width * cm / 100f, 2), Num(i.bounds.height * cm / 100f, 2)));
            bool fits = i.bounds.xMin >= -0.01f && i.bounds.yMin >= -0.01f && i.bounds.xMax <= builder.boardSize.x + 0.01f && i.bounds.yMax <= builder.boardSize.y + 0.01f;
            Stat(L.T("Na mesa"), (fits ? L.T("cabe") : L.T("passa da borda")) + L.F(" · {0} × {1} cél.", builder.boardSize.x, builder.boardSize.y));
            // Sua mesa (seção 94): quanto da mesa comprada a pista ocupa.
            if (TrackBuilder.BoardLimit > 0) Stat(L.T("Sua mesa"), L.F("{0} × {1} de {2} × {2} cél.", Mathf.CeilToInt(i.bounds.width - 0.01f), Mathf.CeilToInt(i.bounds.height - 0.01f), TrackBuilder.BoardLimit));
        }

        void Stat(string key, string value, string swatch = null)
        {
            var row = El("stats-row", summaryBox);
            var k = El("row", row);
            k.style.alignItems = Align.Center;
            if (swatch != null) El("swatch " + swatch, k);
            Text(key, "stats-key", k);
            Text(value, "stats-val", row);
        }

        void DrawSequence()
        {
            seqBox.Clear();
            for (int i = 0; i < builder.pieces.Count; i++)
            {
                int idx = i;
                var p = builder.pieces[i];
                var chip = new Button(() => builder.Select(idx));
                chip.AddToClassList("chip");
                if (i == builder.Selected) chip.AddToClassList("chip--on");
                if (builder.Info.overlaps.Contains(i)) chip.AddToClassList("chip--bad");
                chip.tooltip = $"{i + 1}. {p.Describe()}";
                chip.Add(Icon(IconOf(p), "chip-icon"));
                var s = builder.Segments[i];
                Text($"{i + 1}{(s.High ? "↑" : "")}", "chip-num", chip).pickingMode = PickingMode.Ignore;
                seqBox.Add(chip);
            }
        }

        TrackFilter libFilter;

        void DrawLibrary()
        {
            libList.Clear();
            int down = library.FindAll(e => TrackFilter.Downloaded(e.save)).Count;
            libFilter.Counts(library.Count - down, down);
            if (library.Count == 0) { Text(L.T("Nenhuma pista salva ainda. Dê um nome e salve."), "small", libList); return; }
            int shown = 0;
            foreach (var e in library)
            {
                if (!libFilter.Shows(e.save)) continue;
                shown++;
                var entry = e;
                var item = El("lib-item", libList);
                if (e.save.nome == builder.TrackName) item.AddToClassList("lib-item--on");
                item.Add(new TrackThumb(e.save));
                var texts = El("lib-texts", item);
                Text(e.save.nome, "lib-name", texts);
                Text(TrackLine(e.save), "small", texts);
                Btn(L.T("Abrir"), () => Open(entry.save), "btn", item);
                string key = "apagar:" + e.path;
                var del = Btn(IsArmed(key) ? L.T("Certeza?") : L.T("Apagar"), null, "btn btn--danger", item);
                del.clicked += () =>
                {
                    if (!Confirm(key)) { del.text = L.T("Certeza?"); return; }
                    TrackLibrary.Delete(entry.path);
                    RefreshLibrary();
                    Say(L.F("“{0}” apagada.", entry.save.nome));
                };
            }
            if (shown == 0) Text(libFilter.Mode == 2 ? L.T("Nenhuma pista baixada. As pistas das corridas online aparecem aqui.") : L.T("Nenhuma pista sua ainda."), "small", libList);
        }

        // ---------- Ações do painel ----------

        void SaveTrack()
        {
            // Nome obrigatório (seção 95): sem nome, não salva e o campo pede.
            if (string.IsNullOrWhiteSpace(builder.TrackName))
            {
                Say(L.T("Dê um nome à pista antes de salvar."));
                nameField.AddToClassList("name-field--falta");
                nameField.Focus();
                return;
            }
            nameField.RemoveFromClassList("name-field--falta");
            if (string.IsNullOrWhiteSpace(builder.Author)) builder.Author = LocalAuthor;      // a pista é de quem a salvou primeiro
            var save = builder.ToSave();
            int antes = Carteira.D.moedas;
            string why = TrackBuilder.SaveGate?.Invoke(save) ?? "";       // paga a pista (seção 94)
            if (why != "") { Say(why); return; }
            TrackLibrary.Save(save);
            TrackSaved?.Invoke(save);
            RefreshLibrary();
            int pago = antes - Carteira.D.moedas;
            Say(pago > 0 ? L.F("“{0}” salva · pagou {1}.", builder.TrackName, PiecePrice.Money(pago))
                : pago < 0 ? L.F("“{0}” salva · recebeu {1}.", builder.TrackName, PiecePrice.Money(-pago)) : L.F("“{0}” salva.", builder.TrackName));
            Refresh();
        }

        // Os exemplos abrem no tipo da pista atual (a forma em células é a mesma).
        TrackSave Kind(TrackSave s) { s.faixas = builder.Faixas; return s; }

        void Open(TrackSave s)
        {
            builder.Load(s);
            FrameTrack();
            Say(L.F("“{0}” aberta.", s.nome));
        }

        void RefreshLibrary()
        {
            library = TrackLibrary.List();
            if (root != null && builder.Info != null) DrawLibrary();
        }

        public void FrameTrack()
        {
            if (builder.Info == null) return;
            var r = builder.Info.bounds;        // em células; na pista de 4, o mundo é 2× maior
            float k = builder.Scale;
            var rect = new Rect(builder.transform.position.x + r.x * k, builder.transform.position.z + r.y * k, r.width * k, r.height * k);
            if (Plataforma.Mobile && CurrentMode == Mode.Career) { float m = rect.width * 0.18f; rect.xMin -= m; rect.xMax += m; }     // celular: os nomes das provas passam da pista
            if (Plataforma.Mobile) cam.Frame(rect, 0f, BottomPixels(), TopPixels());
            else cam.Frame(rect, SidePixels());
        }

        // Largura do painel em pixels de tela (0 se escondido).
        float SidePixels()
        {
            if (!sideVisible || side.style.display == DisplayStyle.None || root.layout.width <= 0) return 0f;
            return side.layout.width * Screen.width / root.layout.width;
        }

        // Celular: o que cobre a mesa embaixo (a gaveta aberta, ou a paleta) e em cima (ferramentas e selo), em pixels de tela.
        float BottomPixels()
        {
            if (root.layout.height <= 0) return 0f;
            bool open = sideVisible && side.style.display != DisplayStyle.None;
            float h = open ? side.layout.height : MenuOpen ? 0f : RaceMode ? 300f : Locked ? 0f : palBar.layout.height + 60f;     // corrida: o controle do jogador
            return float.IsNaN(h) ? 0f : h * Screen.height / root.layout.height;
        }
        float TopPixels()
        {
            if (root.layout.height <= 0 || MenuOpen) return 0f;
            float h = RaceMode ? 60f : Locked ? 0f : tableWrap.layout.yMax + 8f;
            return float.IsNaN(h) ? 0f : h * Screen.height / root.layout.height;
        }

        public bool SideVisible => sideVisible;

        // A corrida recolhe o painel na largada e devolve na chegada (só se foi ela quem recolheu).
        public void SetSideFromRace(bool visible) { if (visible != sideVisible) SetSide(visible); }

        // Carreira (seção 69): telas próprias; o painel e o botão de mostrá-lo somem. Ao sair, voltam como estavam.
        bool chromeHidden;
        public void HideChrome(bool hide)
        {
            chromeHidden = hide;
            ApplyChrome();
            root.schedule.Execute(FrameTrack).ExecuteLater(20);
        }

        // Com a carreira (HideChrome) ou o menu inicial na tela, o painel e o botão de mostrá-lo somem; o estado volta depois.
        void ApplyChrome()
        {
            bool off = chromeHidden || MenuOpen;
            side.style.display = sideVisible && !off ? DisplayStyle.Flex : DisplayStyle.None;
            showTab.style.display = !sideVisible && !off ? DisplayStyle.Flex : DisplayStyle.None;
        }

        void SetSide(bool visible)
        {
            sideVisible = visible;
            ApplyChrome();
            root.focusController?.focusedElement?.Blur();
            root.schedule.Execute(FrameTrack).ExecuteLater(20);
        }

        public bool ConfirmTwice(string key) => Confirm(key);     // ações que apagam pedem um segundo clique

        void Say(string text)
        {
            toast.text = text;
            toast.style.display = DisplayStyle.Flex;
            toastUntil = Time.unscaledTime + 3.5f;
        }

        bool Confirm(string key)
        {
            if (armed == key && Time.unscaledTime < armedUntil) { armed = null; return true; }
            armed = key; armedUntil = Time.unscaledTime + 3f;
            return false;
        }
        bool IsArmed(string key) => armed == key && Time.unscaledTime < armedUntil;

        // ---------- Por quadro: atalhos do painel, célula sob o mouse, réguas ----------

        void Update()
        {
            var kb = Keyboard.current;
            if (kb != null && kb.escapeKey.wasPressedThisFrame && builder.Closing) builder.CancelAutoClose();
            PumpClose();
            if (kb != null && !IsTyping)
            {
                if (kb.tabKey.wasPressedThisFrame && !chromeHidden) SetSide(!sideVisible);
                if (kb.cKey.wasPressedThisFrame && !kb.ctrlKey.isPressed) FrameTrack();
                if (kb.qKey.wasPressedThisFrame && !Locked) AutoClose();
                if (kb.sKey.wasPressedThisFrame && kb.ctrlKey.isPressed && !Locked && !builder.RaceMode) SaveTrack();
            }
            if (toast.style.display == DisplayStyle.Flex && Time.unscaledTime > toastUntil) toast.style.display = DisplayStyle.None;
            // Notas das pistas chegando da Steam (seção 83): redesenha a biblioteca, no máximo uma vez por segundo.
            if (libRatings != TrackRatings.Version && Time.unscaledTime - libRatingsAt > 1f && libList != null && builder.Info != null)
            { libRatings = TrackRatings.Version; libRatingsAt = Time.unscaledTime; DrawLibrary(); }

            // Célula sob o mouse (só sobre a mesa e fora do painel).
            Vector2Int? cell = null;
            var m = Mouse.current;
            if (m != null && !Locked && !PointerOverUI(m.position.ReadValue()))
            {
                var w = builder.WorldToCell(cam.MouseOnTable());
                var c = new Vector2Int(Mathf.FloorToInt(w.x), Mathf.FloorToInt(w.z));
                if (c.x >= 0 && c.y >= 0 && c.x < builder.boardSize.x && c.y < builder.boardSize.y) cell = c;
            }
            if (cell != hover) { hover = cell; builder.SetHoverCell(cell); }
        }

        void LateUpdate()
        {
            if (root?.panel == null || builder.Info == null) return;
            bool top = cam.IsTopView && !Locked && !MenuOpen;     // réguas e escala só no construtor
            float left = sideVisible && !Plataforma.Mobile ? side.layout.width : 0f;      // celular: a gaveta é embaixo
            topRuler.style.display = leftRuler.style.display = top && !chromeHidden && !Plataforma.Mobile ? DisplayStyle.Flex : DisplayStyle.None;
            viewBadge.style.display = cam.Tilted && !chromeHidden ? DisplayStyle.Flex : DisplayStyle.None;
            viewBtn.EnableInClassList("btn--on", cam.Tilted);
            info.style.left = Plataforma.Mobile ? 8f : left + 34f;
            // Na corrida o canto de baixo é dos controles dos jogadores.
            info.style.display = Locked || MenuOpen ? DisplayStyle.None : DisplayStyle.Flex;
            // Selo e barra só no construtor; o selo fica centrado na mesa (à direita do painel).
            var buildOnly = Locked || MenuOpen ? DisplayStyle.None : DisplayStyle.Flex;
            tableWrap.style.display = actionBar.style.display = palBar.style.display = buildOnly;
            if (Plataforma.Mobile && sideVisible) palBar.style.display = info.style.display = DisplayStyle.None;     // a gaveta cobre o pé da tela
            palBar.style.left = Plataforma.Mobile ? 0f : left + 34f;
            info.style.bottom = palBar.layout.height + 18f;
            tableWrap.style.left = left;
            bar3D.EnableInClassList("btn--on", cam.Tilted);
            cellLabel.text = hover.HasValue ? L.F("Célula {0}", CellName(hover.Value)) : L.T("Célula —");
            if (!top) { scaleBar.style.display = scaleText.style.display = DisplayStyle.None; return; }
            scaleBar.style.display = scaleText.style.display = DisplayStyle.Flex;

            topRuler.style.left = left;
            leftRuler.style.left = left;
            var b = builder.boardSize;

            // Pixels de painel por célula (vista de cima: escala igual nos dois eixos).
            Vector2 p0 = ToPanel(builder.CellToWorld(new Vector3(0, 0, 0))), p1 = ToPanel(builder.CellToWorld(new Vector3(1, 0, 0)));
            float cellPx = Mathf.Abs(p1.x - p0.x);
            int step = 1;
            while (step * cellPx < 18f && step < 64) step *= 2;

            EnsureLabels(colLabels, topRuler, b.x);
            for (int c = 0; c < colLabels.Count; c++)
            {
                var l = colLabels[c];
                float x = ToPanel(builder.CellToWorld(new Vector3(c + 0.5f, 0, 0))).x - left;
                bool on = hover.HasValue && hover.Value.x == c;
                bool show = c < b.x && (c % step == 0 || on) && x > 30f && x < root.layout.width - left - 12f;
                l.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
                if (!show) continue;
                l.text = (c + 1).ToString();
                l.style.left = x - 12f;
                l.EnableInClassList("ruler-label--on", on);
            }
            EnsureLabels(rowLabels, leftRuler, b.y);
            for (int r = 0; r < rowLabels.Count; r++)
            {
                // Linhas contadas de cima para baixo (A no topo), como no HTML.
                var l = rowLabels[r];
                float z = b.y - r - 0.5f;
                float y = ToPanel(builder.CellToWorld(new Vector3(0, 0, z))).y - 20f;
                bool on = hover.HasValue && b.y - 1 - hover.Value.y == r;
                bool show = r < b.y && (r % step == 0 || on) && y > 8f && y < root.layout.height - 28f;
                l.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
                if (!show) continue;
                l.text = RowName(r);
                l.style.top = y - 8f;
                l.EnableInClassList("ruler-label--on", on);
            }

            // Barra de escala: a maior medida redonda que cabe em ~120 px.
            float cm = builder.cellCm * builder.Scale;     // a célula da pista de 4 tem o dobro da largura
            int[] opts = { 5, 10, 20, 25, 50, 100, 200, 500, 1000 };
            int best = opts[0];
            foreach (int v in opts) if (v / cm * cellPx <= 120f) best = v;
            scaleBar.style.width = best / cm * cellPx;
            scaleText.text = best >= 100 ? Num(best / 100f, best % 100 == 0 ? 0 : 1) + L.T(" m") : best + L.T(" cm");
        }

        void EnsureLabels(List<Label> list, VisualElement parent, int count)
        {
            while (list.Count < count)
            {
                var l = Text("", "ruler-label", parent);
                l.pickingMode = PickingMode.Ignore;
                list.Add(l);
            }
            for (int i = count; i < list.Count; i++) list[i].style.display = DisplayStyle.None;
        }

        Vector2 ToPanel(Vector3 world)
        {
            Vector3 s = cam.Cam.WorldToScreenPoint(world);
            return RuntimePanelUtils.ScreenToPanel(root.panel, new Vector2(s.x, Screen.height - s.y));
        }

        // ---------- Textos ----------

        string CellName(Vector2Int c) => RowName(builder.boardSize.y - 1 - c.y) + (c.x + 1);

        static string RowName(int r)
        {
            string s = "";
            r += 1;
            while (r > 0) { int m = (r - 1) % 26; s = (char)('A' + m) + s; r = (r - 1) / 26; }
            return s;
        }

        internal static string TrackLine(TrackSave s)
        {
            try
            {
                var o = s.Origin;
                var segs = TrackLayout.Build(o, s.Pieces(), s.Tail, s.StartZ);
                var a = TrackLayout.Analyze(o, segs, s.Tail, s.Faixas);
                string by = string.IsNullOrWhiteSpace(s.autor) ? "" : L.F(" · de {0}", s.autor.Replace("<", "<​"));
                return L.F("{0} trilhos · {1} peças · {2} m · ", s.Faixas, segs.Count, Num(a.centerLength * s.escalaCm * TrackMath.Scale(s.Faixas) / 100f)) + (a.closed ? L.T("fechada") : "<color=#F07A3A>" + L.T("aberta") + "</color>") + by + TrackRatings.Line(s);
            }
            catch { return L.T("não deu para ler"); }
        }

        // O nome de quem está jogando aqui: o da Steam, ou o que foi digitado no online (seção 83).
        internal static string LocalAuthor
        {
            get
            {
                string n = SteamBoot.Ready ? SteamBoot.PersonaName : PlayerPrefs.GetString("autorama.online.nome", "");
                n = (n ?? "").Trim();
                return n.Length > 20 ? n.Substring(0, 20) : n;
            }
        }

        internal static string LaneSwatch(int l) => "swatch--" + (char)('a' + l);

        static string IconOf(TrackPiece p)
        {
            var d = p.Def;
            if (d.IsStart) return "icone-base-largada";
            if (p.rise != 0 && d == PieceCatalog.Long) return p.rise > 0 ? "icone-rampa-sobe" : "icone-rampa-desce";
            if (!d.Sided) return "icone-" + d.Id;
            string side = p.dir < 0 ? "esquerda" : "direita";
            return d == PieceCatalog.Half ? "icone-meia-curva-" + side : $"icone-{d.Id}-{side}";
        }

        static string Side(TrackPiece p) => p.Def.IsTwist ? L.F("Deita à {0} · ", (p.dir < 0 ? L.T("esquerda") : L.T("direita"))) : p.Def.IsFunnel ? L.T("Fechada · ") : p.Def.IsLoop ?L.F("Sai à {0} · ", (p.dir < 0 ? L.T("esquerda") : L.T("direita"))) : p.Def.IsJump ? L.T("Salto · ") : !p.Def.IsCurve ? L.T("Reta · ") : L.F("Vira à {0} · {1}° · ", p.dir < 0 ? L.T("esquerda") : L.T("direita"), p.Def.Angle);
        static string KeyName(Key k) { string s = k.ToString(); return s.StartsWith("Digit") ? s.Substring(5) : s; }
        static string Level(int z) => z == 0 ? L.T("chão") : L.F("nível {0}", z);
        internal static string Num(float v, int dec = 1) => v.ToString("N" + dec, L.Cultura);
    }

    // Miniatura de uma pista salva: a linha central desenhada com Painter2D (trecho no alto em amarelo).
    public class TrackThumb : VisualElement
    {
        readonly List<Vector2> pts = new List<Vector2>();
        readonly List<bool> high = new List<bool>();
        Rect box;

        public TrackThumb(TrackSave s)
        {
            AddToClassList("thumb");
            pickingMode = PickingMode.Ignore;
            try
            {
                var segs = TrackLayout.Build(s.Origin, s.Pieces(), s.Tail, s.StartZ);
                foreach (var sg in segs)
                {
                    int n = TrackMath.Steps(sg.def, 10f);
                    for (int k = pts.Count == 0 ? 0 : 1; k <= n; k++)
                    {
                        var q = TrackMath.PoseAt(sg.a, sg.def, sg.piece.dir, k / (float)n);
                        pts.Add(q.pos);
                        high.Add(sg.High);
                    }
                }
                float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
                foreach (var p in pts) { x0 = Mathf.Min(x0, p.x); y0 = Mathf.Min(y0, p.y); x1 = Mathf.Max(x1, p.x); y1 = Mathf.Max(y1, p.y); }
                box = Rect.MinMaxRect(x0 - 1f, y0 - 1f, x1 + 1f, y1 + 1f);
            }
            catch { pts.Clear(); }
            generateVisualContent += Draw;
        }

        void Draw(MeshGenerationContext ctx)
        {
            if (pts.Count < 2) return;
            var r = contentRect;
            float k = Mathf.Min(r.width / box.width, r.height / box.height);
            float ox = r.x + (r.width - box.width * k) / 2f, oy = r.y + (r.height - box.height * k) / 2f;
            // z da mesa cresce para cima; na tela do painel, y cresce para baixo.
            Vector2 P(Vector2 p) => new Vector2(ox + (p.x - box.xMin) * k, oy + (box.yMax - p.y) * k);

            var g = ctx.painter2D;
            g.lineWidth = 2.5f;
            g.lineJoin = LineJoin.Round;
            foreach (bool layer in new[] { false, true })
            {
                g.strokeColor = layer ? new Color32(0xF5, 0xC2, 0x1B, 0xFF) : new Color32(0xB8, 0xC1, 0xBA, 0xFF);
                bool open = false;
                for (int i = 1; i < pts.Count; i++)
                {
                    if (high[i] != layer) { if (open) { g.Stroke(); open = false; } continue; }
                    if (!open) { g.BeginPath(); g.MoveTo(P(pts[i - 1])); open = true; }
                    g.LineTo(P(pts[i]));
                }
                if (open) g.Stroke();
            }
            g.fillColor = new Color32(0xF0, 0x4A, 0x3F, 0xFF);
            g.BeginPath();
            g.Arc(P(pts[0]), 2.5f, 0f, 360f);
            g.Fill();
        }
    }
}
