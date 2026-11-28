using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using static Autorama.BuilderPanel;

namespace Autorama
{
    // Partida rápida (seção 62 do guia): fila por tamanho de pista no servidor Node. Cada um põe uma pista na disputa;
    // com a fila cheia o servidor sorteia uma, cria a sala e larga: uma bateria por tempo (4:00), regras padrão.
    public partial class RaceController
    {
        const string PrefMmSize = "autorama.mm.tamanho", PrefMmSizes = "autorama.mm.tamanhos", PrefMmTrack = "autorama.mm.pista";
        static readonly int[] MmSizes = { 2, 4, 6, 8 };
        const float MmCarWait = 20f;                    // escolha do carro na partida rápida

        VisualElement mmBox, mmSizes, mmQueueBox;
        readonly List<VisualElement> mmHide = new List<VisualElement>();   // as outras seções da entrada (somem na fila)
        DropdownField mmTrack;
        Label mmInfo, mmQueueTitle, mmQueueCount, mmQueueTracks, mmClock;
        Button mmGo;
        int mmMask = 2, mmIn;                           // mmMask: os tamanhos marcados (bit i = MmSizes[i]; seção 62.2) · mmIn: a fila mostrada (0: fora)
        List<int> mmInSizes = new List<int>();          // as filas em que estou
        float mmSince;
        int[] mmq = new int[4];                         // quantos esperam em cada fila (2, 4, 6, 8)
        List<Option> mmOpts = new List<Option>();
        VisualElement mmRoulette;

        bool MmRoom => room != null && room.mm;

        void BuildMatchUI(VisualElement entry)
        {
            int old = System.Array.IndexOf(MmSizes, PlayerPrefs.GetInt(PrefMmSize, 4));
            mmMask = PlayerPrefs.GetInt(PrefMmSizes, 1 << Mathf.Max(0, old)) & 15;
            if (mmMask == 0) mmMask = 2;
            mmBox = Section(entry, L.T("PARTIDA RÁPIDA"));
            EloInit(mmBox);
            Text(L.F("Uma corrida de {0} contra quem estiver na fila. Cada um põe uma pista na disputa e o servidor sorteia qual vale. Só larga com a fila cheia. Funciona pelo servidor e pela Steam.", RaceTimeText(240)), "hint", mmBox);
            Text(L.T("CARROS (MARQUE UM OU MAIS)"), "h3", mmBox);
            mmSizes = El("segmented", mmBox);
            mmTrack = new DropdownField(L.T("Sua pista"));
            mmTrack.AddToClassList("setting");
            mmTrack.style.marginTop = 6;
            mmTrack.RegisterValueChangedCallback(e => { int i = mmTrack.index; if (i >= 0 && i < mmOpts.Count) PlayerPrefs.SetString(PrefMmTrack, mmOpts[i].key); });
            mmBox.Add(mmTrack);
            mmInfo = Text("", "small", mmBox);
            mmInfo.style.marginTop = 4;
            mmGo = Btn(L.T("Procurar partida"), MatchJoin, "btn btn--primary", mmBox);
            mmGo.style.marginTop = 6;

            mmQueueBox = Section(entry, L.T("PROCURANDO PARTIDA"));
            mmQueueTitle = Text("", "lib-name", mmQueueBox);
            var row = El("row", mmQueueBox);
            row.style.alignItems = Align.Center;
            mmQueueCount = Text("", "clock", row);
            mmClock = Text("", "small", row);
            mmClock.style.marginLeft = 12;
            Text(L.T("PISTAS NA DISPUTA"), "h3", mmQueueBox);
            mmQueueTracks = Text("", "body", mmQueueBox);
            var sair = Btn(L.T("Sair da fila"), MatchLeave, "btn btn--danger", mmQueueBox);
            sair.style.marginTop = 8;
            mmQueueBox.schedule.Execute(MatchClock).Every(1000);
        }

        static string RaceTimeText(int secs) => $"{secs / 60}:{secs % 60:00}";

        // As pistas fechadas, adaptadas ao tamanho escolhido (qualquer pista serve em qualquer tamanho; seção 32).
        void DrawMatch()
        {
            if (mmBox == null) return;
            bool queued = mmIn > 0;
            mmBox.style.display = !queued ? DisplayStyle.Flex : DisplayStyle.None;
            mmQueueBox.style.display = queued ? DisplayStyle.Flex : DisplayStyle.None;
            foreach (var s in mmHide) s.style.display = queued ? DisplayStyle.None : DisplayStyle.Flex;
            if (queued) return;
            EloDraw();

            mmSizes.Clear();
            for (int i = 0; i < MmSizes.Length; i++)
            {
                int n = MmSizes[i];
                int bit = 1 << i;
                var b = Btn(mmq[i] > 0 ? L.F("{0} · {1} na fila", n, mmq[i]) : $"{n}", () =>
                {
                    if (mmMask != bit) mmMask ^= bit;                // pelo menos um marcado
                    PlayerPrefs.SetInt(PrefMmSizes, mmMask); DrawMatch();
                }, "btn", mmSizes);
                b.EnableInClassList("btn--on", (mmMask & bit) != 0);
            }
            mmOpts = Options().FindAll(o => o.closed);
            var names = mmOpts.ConvertAll(o => o.name + (o.sub != null && o.sub != "" ? " " + o.sub : ""));
            mmTrack.choices = names;
            string key = PlayerPrefs.GetString(PrefMmTrack, "");
            int sel = Mathf.Max(0, mmOpts.FindIndex(o => o.key == key));
            if (names.Count > 0) mmTrack.SetValueWithoutNotify(names[sel]); else mmTrack.SetValueWithoutNotify("");
            mmGo.SetEnabled(names.Count > 0);
            var on = MaskSizes();
            int waiting = 0; for (int i = 0; i < MmSizes.Length; i++) if ((mmMask & 1 << i) != 0) waiting += mmq[i];
            mmInfo.text = names.Count == 0 ? L.T("Nenhuma pista fechada. Monte uma no construtor.")
                : L.F("A pista entra adaptada para {0} carros. ", string.Join(", ", on)) + (waiting > 0 ? L.F("{0} na fila agora nesses tamanhos.", waiting) : L.T("Ninguém na fila agora: toque em Atualizar lista para ver de novo."))
                + (on.Count > 1 ? " " + L.T("Larga a primeira fila que encher.") : "");
        }

        void MatchJoin()
        {
            string name = RequireName(); if (name == null) return;
            int i = mmTrack.index;
            if (i < 0 || i >= mmOpts.Count) return;
            // Uma cópia da pista adaptada para cada tamanho marcado (seção 62.2).
            var opts = new List<NetStage>();
            foreach (int n in MaskSizes())
            {
                var data = Adapted(mmOpts[i].save, n);
                if (string.IsNullOrWhiteSpace(data.nome)) data.nome = mmOpts[i].name;
                string json = data.ToJson(false);
                if (json.Length > MaxTrackJson) { panel.Toast(L.T("Essa pista é grande demais para o servidor.")); return; }
                opts.Add(new NetStage { faixas = n, name = data.nome, hash = Champ.TrackHash(data), json = json });
            }
            WhenConnected(() => net.Send(new NetOut { t = "mm", on = true, name = name, uid = ChampFiles.PlayerUid(), opts = opts, elo = myElo, eloj = myEloJ }));
        }

        List<int> MaskSizes()
        {
            var l = new List<int>();
            for (int i = 0; i < MmSizes.Length; i++) if ((mmMask & 1 << i) != 0) l.Add(MmSizes[i]);
            return l;
        }

        void MatchLeave()
        {
            if (net.state == OnlineClient.State.Open) net.Send(new NetOut { t = "mm", on = false });
            mmIn = 0; DrawMatch();
        }

        // Do servidor: a fila em que estou (faixas 0: saí) e quantos esperam em cada uma.
        void OnMatchStatus(NetMsg m)
        {
            if (m.mmq != null && m.mmq.Count == 4) mmq = m.mmq.ToArray();
            if (room != null) return;
            if (m.faixas > 0 && mmIn == 0) mmSince = Time.realtimeSinceStartup;
            mmIn = m.faixas;
            mmInSizes = m.sizes != null && m.sizes.Count > 0 ? m.sizes : new List<int> { m.faixas };
            if (mmIn > 0)
            {
                mmQueueTitle.text = L.F("Partida rápida · {0} carros · {1}", m.need, RaceTimeText(240))
                    + (mmInSizes.Count > 1 ? "\n" + L.F("Na fila de {0} carros: larga a primeira que encher.", string.Join(", ", mmInSizes)) : "");
                mmQueueCount.text = L.F("{0} de {1}", m.n, m.need);
                var count = new Dictionary<string, int>();
                foreach (var t in m.tracks) count[t] = count.TryGetValue(t, out int c) ? c + 1 : 1;
                var parts = new List<string>();
                foreach (var kv in count) parts.Add(Safe(kv.Key) + (kv.Value > 1 ? L.F(" ×{0}", kv.Value) : ""));
                mmQueueTracks.text = string.Join(" · ", parts);
                MatchClock();
            }
            DrawMatch();
        }

        void MatchClock()
        {
            if (mmIn == 0 || mmClock == null) return;
            int s = Mathf.FloorToInt(Time.realtimeSinceStartup - mmSince);
            mmClock.text = L.F("{0:00}:{1:00} esperando", s / 60, s % 60);
        }

        // Fim da partida: jogar de novo (volta à fila com o mesmo tamanho e a mesma pista) ou sair.
        void MatchAgain() { LeaveRoom(); MatchJoin(); }

        // A roleta do sorteio por cima da mesa: os nomes passam e param na pista escolhida.
        void ShowSorteio(NetMM mm)
        {
            mmRoulette?.RemoveFromHierarchy();
            if (mm == null || mm.tracks.Count == 0 || mm.pick < 0 || mm.pick >= mm.tracks.Count) return;
            mmRoulette = El("mm-sorteio", panel.Root);
            mmRoulette.pickingMode = PickingMode.Ignore;
            Text(L.T("SORTEIO DA PISTA"), "h3", mmRoulette);
            var name = Text("", "mm-sorteio-nome", mmRoulette);
            var by = Text("", "small", mmRoulette);
            var box = mmRoulette;
            int n = mm.tracks.Count, steps = 18 + ((mm.pick - 18) % n + n) % n, step = 0;   // termina exatamente na escolhida
            void Tick()
            {
                if (box.parent == null) return;
                var t = mm.tracks[step % n];
                name.text = Safe(t.name);
                if (step >= steps)
                {
                    by.text = L.F("vai para {0} (de {1})", Safe(t.name), Safe(t.by));
                    box.schedule.Execute(() => box.RemoveFromHierarchy()).ExecuteLater(1800);
                    return;
                }
                step++;
                box.schedule.Execute(Tick).ExecuteLater(60 + step * step / 3);   // desacelera
            }
            Tick();
        }
    }
}
