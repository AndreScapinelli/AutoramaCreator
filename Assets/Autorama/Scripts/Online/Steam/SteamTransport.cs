using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Autorama
{
    // O "servidor" do campeonato online feito dentro de cada cliente, em cima de um lobby (Steam, ou um mundo falso nos testes).
    // Fala a mesma língua do servidor Node (OnlineClient): recebe NetOut… e devolve NetMsg, então a aba Online não muda.
    // Mapa (seção 24 do guia):
    //   create/join/list/leave/visibility → lobby (dados do lobby escritos pelo dono; busca por código)
    //   color/ready → dados do membro · chat → chat do lobby · host → dono do lobby
    //   start/end → mensagens diretas do host aos outros (started, lobby) + dado "state" do lobby
    //   in → visitante → host · snap/ev → host → visitantes (mensagens diretas)
    // O que o servidor Node confere (host, prontos, limites, regras) é conferido aqui por quem manda; os outros só confiam em quem é o dono.
    public class SteamTransport : IOnlineTransport
    {
#if UNITY_IOS
        public static Func<ILobbyBackend> BackendFactory = () => null;     // iOS: sem Steam (seção 112); Prepare recusa
#else
        public static Func<ILobbyBackend> BackendFactory = () => new SteamBackend();
#endif

        const int MaxStages = 12, MaxTrackJson = 100 * 1024, MaxChat = 200, MaxReliable = 500 * 1024;

        [Serializable] class StageSummary { public List<NetStage> s = new List<NetStage>(); }

        readonly ILobbyBackend b;
        public OnlineClient.State state { get; private set; }
        public event Action Opened;
        public event Action<string> Closed;
        public event Action<NetMsg> Message;
        public event Action<ulong> JoinRequested;                    // um amigo convidou: a aba decide como entrar (JoinById)

        bool joined, racing;
        // Partida rápida (seção 62): na fila (queuing) o lobby ainda não é sala; o dono junta o JSON da pista de cada um.
        bool queuing, mmPending;                     // mmPending: procurando ou entrando no lobby da fila
        int mmSize;
        string mmLast;
        bool mmMerging;                              // sozinho no próprio lobby: procurando outra fila do mesmo tamanho
        int mmMergeAt;
        string mmTrack, mmHash, mmJson, mmElo = "";
        ulong mmSentTo;
        bool countAsk;
        readonly Dictionary<ulong, string> mmJsons = new Dictionary<ulong, string>();
        readonly Dictionary<int, NetStage> mmOpts = new Dictionary<int, NetStage>();   // tamanho -> a minha pista adaptada a ele
        string mmSizesText = "";
        static readonly int[] MmSizes = { 2, 4, 6, 8 };
        public static int MergeEveryMs = 4000;      // os testes baixam para 0
        ulong raceHost, lastOwner;
        float lobbyFlipSince = -1f;
        HashSet<ulong> known = new HashSet<ulong>();
        readonly Dictionary<ulong, string> names = new Dictionary<ulong, string>();
        readonly List<NetStage> stageData = new List<NetStage>();     // do host: com o JSON (o lobby guarda só o resumo)
        readonly List<float> chatTimes = new List<float>();
        readonly Dictionary<ulong, float> syncAt = new Dictionary<ulong, float>();   // host: último pedido de sync de cada um
        readonly Dictionary<ulong, float> pistasAt = new Dictionary<ulong, float>(); // host: último pedido do desenho das etapas de cada um

        public SteamTransport(ILobbyBackend backend = null)
        {
            b = backend ?? BackendFactory();
            b.MembersChanged += OnMembers;
            b.DataChanged += () => { if (joined) EmitRoom(); };
            b.Chat += OnChat;
            b.Peer += OnPeer;
            b.JoinRequested += id => JoinRequested?.Invoke(id);
        }

        // ---------- Convites ----------

        // Amigos online que ainda não estão na sala.
        public List<LobbyFriend> InvitableFriends()
        {
            var inRoom = new HashSet<ulong>(); foreach (var m in b.Members()) inRoom.Add(m.id);
            return b.Friends().FindAll(f => f.online && !inRoom.Contains(f.id));
        }

        public bool Invite(ulong friend) => joined && state == OnlineClient.State.Open && b.Invite(friend);
        public void OpenInviteDialog() { if (joined) b.OpenInviteDialog(); }

        // Entrar no lobby de um amigo (convite aceito, ou "+connect_lobby" na linha de comando).
        public void JoinById(ulong lobbyId)
        {
            if (state != OnlineClient.State.Open) return;
            if (joined) { Err("sala", L.T("Você já está numa sala.")); return; }
            b.Join(lobbyId, ok =>
            {
                if (state != OnlineClient.State.Open) { b.Leave(); return; }
                if (!ok) { Err("sem-sala", L.T("Não deu para entrar na sala do amigo.")); return; }
                if (b.Data(SteamLobbyClient.Tag) != "1" || b.Data("ver") != OnlineClient.Protocol.ToString()) { b.Leave(); Err("sem-sala", L.T("Esse lobby não é de uma sala do Autorama (ou é de outra versão do jogo).")); return; }
                b.SetMyData("ready", "0"); b.SetMyData("g2", "0");
                AssignColor();
                Enter();
            });
        }

        // O nome do jogador é o da conta (a aba mostra e não deixa editar).
        public string LocalName => b.MyName;
        public bool Prepare(out string error) { if (b == null) { SteamBoot.Init(); error = SteamBoot.Error; return false; } return b.Init(out error); }
        public void Shutdown() { Close(); b?.Shutdown(); }

        string Me => b.MyId.ToString();
        bool IsHost => joined && b.Owner == b.MyId;

        // ---------- IOnlineTransport ----------

        public void Connect(string address)
        {
            if (state != OnlineClient.State.Closed) return;
            state = OnlineClient.State.Connecting;
            if (!b.Init(out string err)) { state = OnlineClient.State.Closed; Closed?.Invoke(err); return; }
            state = OnlineClient.State.Open;
            Opened?.Invoke();
        }

        public void Close()
        {
            if (joined || queuing || mmPending) b.Leave();
            joined = racing = queuing = mmPending = false;
            stageData.Clear();
            state = OnlineClient.State.Closed;
        }

        public void Pump()
        {
            if (state != OnlineClient.State.Open) return;
            b.Tick();
            if (countAsk && !joined && !queuing && !mmPending)
            {
                countAsk = false;
                b.SearchMatch(0, q => { if (!joined && !queuing && !mmPending) Emit(new NetMsg { t = "mmq", mmq = MatchCounts(q) }); });
            }
            if (queuing) { MatchTick(); return; }
            if (mmPending) return;
            if (!joined) return;
            if (b.Owner != lastOwner && b.Owner != 0)
            {
                lastOwner = b.Owner;
                if (!racing) Say(L.F("{0} agora é o host.", NameOf(lastOwner)));
                AdoptRaceHost();
                EmitRoom();
            }
            // Rede de segurança: o host voltou o lobby e a mensagem direta se perdeu.
            if (racing && b.Data("state") == "lobby")
            {
                if (lobbyFlipSince < 0f) lobbyFlipSince = Time.realtimeSinceStartup;
                else if (Time.realtimeSinceStartup - lobbyFlipSince > 2f) { racing = false; lobbyFlipSince = -1f; Emit(new NetMsg { t = "lobby", text = L.T("O campeonato terminou.") }); EmitRoom(); }
            }
            else lobbyFlipSince = -1f;
        }

        public void Send(object msg)
        {
            if (state != OnlineClient.State.Open) return;
            switch (msg)
            {
                case NetOut o: HandleOut(o); break;
                case NetOutStages s: HandleStages(s); break;
                case NetOutSnap s: if (IsHost && racing) Broadcast(JsonUtility.ToJson(s), false); break;
                case NetOutEv e:
                    if (!IsHost || !racing) break;
                    if (string.IsNullOrEmpty(e.to)) { Broadcast(JsonUtility.ToJson(e), true); break; }
                    // Resposta a um sync: só para quem pediu (leva as pistas, então confere o tamanho como na largada).
                    var bytes = Encoding.UTF8.GetBytes(JsonUtility.ToJson(e));
                    if (ulong.TryParse(e.to, out ulong to) && known.Contains(to) && bytes.Length <= MaxReliable) b.SendTo(to, bytes, true);
                    break;
            }
        }

        // ---------- Comandos do jogador ----------

        void HandleOut(NetOut o)
        {
            switch (o.t)
            {
                case "list":
                    b.Search(null, list =>
                    {
                        Emit(new NetMsg { t = "rooms", rooms = list.FindAll(r => r.state == "lobby" && r.mm == 0).ConvertAll(r => new NetListed { code = r.code, name = r.name, host = r.host, players = r.players, max = r.max, stages = r.stages }) });
                        countAsk = true;                  // a contagem das filas vem numa segunda busca, no próximo Pump (uma busca de cada vez)
                    });
                    break;
                case "mm": Match(o); break;
                case "create": Create(o); break;
                case "join": Join(o); break;
                case "leave": if (joined) { b.Leave(); joined = racing = queuing = false; stageData.Clear(); Emit(new NetMsg { t = "left" }); } break;
                case "color": SetColor(o.color, o.g); break;
                case "guest": SetGuest(o.on); break;
                case "ready": if (joined && !IsHost) { if (racing) Err("andamento", L.T("O campeonato já começou.")); else b.SetMyData("ready", o.ready ? EpochNow() : "0"); } break;
                case "chat": Chat(o.text); break;
                case "visibility": if (RequireHost()) b.SetPublic(o.pub); break;
                case "start": Start(o); break;
                case "end": End(o.text); break;
                case "in": if (joined && racing && !IsHost) b.SendTo(b.Owner, Encoding.UTF8.GetBytes(JsonUtility.ToJson(o)), true); break;
                case "suggest": Suggest(o); break;
                case "sync": if (joined && racing && !IsHost) b.SendTo(b.Owner, Encoding.UTF8.GetBytes(JsonUtility.ToJson(o)), true); break;
                case "pistas": if (joined && !racing && !IsHost) b.SendTo(b.Owner, Encoding.UTF8.GetBytes(JsonUtility.ToJson(new NetOut { t = "pistas" })), true); break;
            }
        }

        // ---------- Partida rápida ----------

        static List<int> MatchCounts(List<LobbyRoomInfo> q)
        {
            var n = new List<int> { 0, 0, 0, 0 };
            foreach (var l in q) { int i = Array.IndexOf(MmSizes, l.mm); if (i >= 0) n[i] += l.players; }
            return n;
        }

        // Entra na fila: um lobby de partida rápida do mesmo tamanho com vaga; não tem, cria um. on=false: sai.
        void Match(NetOut o)
        {
            if (!o.on)
            {
                if (queuing || mmPending) { b.Leave(); queuing = mmPending = false; }
                Emit(new NetMsg { t = "mm" });
                return;
            }
            if (joined) { Err("sala", L.T("Você já está numa sala.")); return; }
            if (queuing || mmPending) return;
            // Vários tamanhos (seção 62.2): uma pista adaptada para cada um; sem opts, o tamanho único.
            var opts = o.opts != null && o.opts.Count > 0 ? o.opts : new List<NetStage> { new NetStage { faixas = o.faixas, name = o.track, hash = o.hash, json = o.json } };
            mmOpts.Clear();
            foreach (var x in opts)
            {
                if (Array.IndexOf(MmSizes, x.faixas) < 0 || mmOpts.ContainsKey(x.faixas)) { Err("mm", L.T("Tamanho de pista inválido.")); return; }
                if (!SuggestionOk(x.hash, x.json)) { Err("mm", L.T("Pista inválida ou grande demais.")); return; }
                string t = Clean(x.name, 60);
                mmOpts[x.faixas] = new NetStage { faixas = x.faixas, name = t.Length > 0 ? t : L.T("Pista"), hash = x.hash, json = x.json };
            }
            var sizes = new List<int>(mmOpts.Keys); sizes.Sort();
            mmSizesText = string.Join(",", sizes);
            mmElo = o.elo + ":" + o.eloj;
            mmPending = true;
            b.SearchMatch(0, list => TryJoinMatch(MatchOrder(list), 0));
        }

        // As filas que aceito, da mais cheia para a mais vazia (empate: a menor). Steam: um lobby por vez, então entra numa só.
        List<LobbyRoomInfo> MatchOrder(List<LobbyRoomInfo> list)
        {
            var l = list.FindAll(x => mmOpts.ContainsKey(x.mm) && x.players < x.max);
            l.Sort((x, y) => x.players != y.players ? y.players.CompareTo(x.players) : x.mm.CompareTo(y.mm));
            return l;
        }

        void UseSize(int n) { var x = mmOpts[n]; mmSize = n; mmTrack = x.name; mmHash = x.hash; mmJson = x.json; }

        void TryJoinMatch(List<LobbyRoomInfo> list, int i)
        {
            if (state != OnlineClient.State.Open || joined || queuing || !mmPending) return;
            while (i < list.Count && list[i].players >= list[i].max) i++;
            if (i >= list.Count)
            {
                int n = int.MaxValue; foreach (int k in mmOpts.Keys) n = Math.Min(n, k);   // ninguém: cria a fila do menor tamanho (enche mais rápido)
                UseSize(n);
                b.CreateMatch(mmSize, ok =>
                {
                    if (state != OnlineClient.State.Open) { b.Leave(); return; }
                    if (!ok) { mmPending = false; Err("mm", L.T("Não deu para criar a fila na Steam.")); return; }
                    EnterQueue();
                });
                return;
            }
            UseSize(list[i].mm);
            b.Join(list[i].id, ok =>
            {
                if (state != OnlineClient.State.Open) { b.Leave(); return; }
                if (joined) return;                            // a largada chegou antes do fim da entrada
                if (ok && b.Data("state") == "racing" && b.Data("mm") == mmSize.ToString()) return;   // a fila encheu comigo: a largada do dono vem logo atrás
                if (!ok || b.Data("state") != "fila" || b.Data("mm") != mmSize.ToString()) { if (ok) b.Leave(); TryJoinMatch(list, i + 1); return; }
                EnterQueue();
            });
        }

        void EnterQueue()
        {
            if (joined || !mmPending) return;
            if (b.Owner == b.MyId) b.SetData("mms", mmSizesText);
            queuing = true; mmPending = false; mmSentTo = 0; mmLast = null; mmJsons.Clear(); mmMerging = false; mmMergeAt = Environment.TickCount;
            known = new HashSet<ulong>(); foreach (var m in b.Members()) { known.Add(m.id); names[m.id] = m.name; }
            b.SetMyData("mmt", mmTrack); b.SetMyData("mmh", mmHash); b.SetMyData("elo", mmElo);
            b.SetMyData("ready", "0"); b.SetMyData("g2", "0");
            AssignColor();
            MatchTick();
        }

        // A cada quadro na fila: manda a pista ao dono (de novo, se o dono mudou), avisa a aba e, se for o dono, larga com a fila cheia.
        void MatchTick()
        {
            var members = b.Members();
            if (b.Owner != 0 && b.Owner != b.MyId && mmSentTo != b.Owner)
            {
                mmSentTo = b.Owner;
                b.SendTo(b.Owner, Encoding.UTF8.GetBytes(JsonUtility.ToJson(new NetMsg { t = "mmjson", json = mmJson })), true);
            }
            var m = new NetMsg { t = "mm", faixas = mmSize, n = members.Count, need = mmSize };
            foreach (var s in mmSizesText.Split(',')) if (int.TryParse(s, out int k)) m.sizes.Add(k);
            foreach (var x in members) m.tracks.Add(TrackName(x.id));
            string sig = members.Count + "|" + string.Join("|", m.tracks);
            if (sig != mmLast) { mmLast = sig; Emit(m); }
            if (b.Owner == b.MyId && members.Count >= mmSize) MatchLaunch(members);
            else if (b.Owner == b.MyId && members.Count == 1) MatchMerge();
        }

        // Dois entram na fila juntos, nenhum acha lobby e cada um cria o seu: sem isto ficam sozinhos para sempre.
        // Sozinho no próprio lobby, procura de novo a cada 4 s e vai para outra fila do mesmo tamanho que tenha mais gente
        // ou, empatando em 1, a de código menor (os dois decidem igual: só um muda).
        void MatchMerge()
        {
            int now = Environment.TickCount;
            if (mmMerging || unchecked(now - mmMergeAt) < MergeEveryMs) return;
            mmMergeAt = now; mmMerging = true;
            string mine = b.Data("code");
            // Vários tamanhos (seção 62.2): olha todas as filas que aceito. Entre dois sozinhos, muda quem o outro não aceita;
            // se os dois se aceitam, vão para a fila menor (empate: a de código menor).
            b.SearchMatch(0, list =>
            {
                mmMerging = false;
                if (!queuing || b.Owner != b.MyId || b.Members().Count != 1) return;
                bool Accepts(LobbyRoomInfo x) => x.mms == "" ? x.mm == mmSize : Array.IndexOf(x.mms.Split(','), mmSize.ToString()) >= 0;
                var other = MatchOrder(list).Find(x => x.code != mine && x.players > 0 && (x.players > 1 || !Accepts(x)
                    || x.mm < mmSize || (x.mm == mmSize && string.CompareOrdinal(x.code, mine) < 0)));
                if (other == null) return;
                b.Leave();
                queuing = false; mmPending = true; mmLast = null; mmJsons.Clear();
                TryJoinMatch(new List<LobbyRoomInfo> { other }, 0);     // não deu para entrar: cria outra fila
            });
        }

        string TrackName(ulong id) { string t = Clean(b.MemberData(id, "mmt"), 60); return t.Length > 0 ? t : L.T("Pista"); }

        // O sorteio sai de uma conta que todos podem refazer (SteamIDs, pistas e o código do lobby): o dono não escolhe a pista.
        // O código muda a cada fila, então os mesmos amigos com as mesmas pistas não dão sempre o mesmo sorteio.
        // A mistura final (fmix32 do MurmurHash3) espalha os bits: o FNV-1a puro tem o bit de baixo fixo pela paridade dos
        // caracteres, e o "| 1" de antes deixava a semente sempre ímpar (com 2 na fila, seed % 2 era sempre 1; seção 62.3).
        public static int MatchSeed(List<ulong> ids, List<string> hashes, string code)
        {
            var parts = new List<string>();
            for (int i = 0; i < ids.Count; i++) parts.Add(ids[i] + ":" + hashes[i]);
            parts.Sort(StringComparer.Ordinal);
            uint h = 2166136261;
            foreach (char c in code + "#" + string.Join("|", parts)) { h ^= c; h *= 16777619; }
            h ^= h >> 16; h *= 0x85ebca6b; h ^= h >> 13; h *= 0xc2b2ae35; h ^= h >> 16;
            int s = (int)(h & 0x7fffffff);
            return s == 0 ? 1 : s;                        // nunca 0, como antes
        }

        // Índice sorteado entre n: pelos bits de cima (a mesma conta em todos).
        public static int MatchPick(int seed, int n) => (int)(((ulong)(uint)seed * (ulong)n) >> 31);

        void MatchLaunch(List<LobbyMember> members)
        {
            members.Sort((x, y) => x.id.CompareTo(y.id));
            var ids = members.ConvertAll(x => x.id);
            var hashes = members.ConvertAll(x => b.MemberData(x.id, "mmh"));
            int seed = MatchSeed(ids, hashes, b.Data("code")), pick = MatchPick(seed, members.Count);
            string JsonOf(ulong id) => id == b.MyId ? mmJson : mmJsons.TryGetValue(id, out var j) ? j : null;
            // A sorteada tem que ter chegado e ser do tamanho certo; senão, a próxima da lista.
            int win = -1;
            for (int k = 0; k < members.Count && win < 0; k++)
            {
                int i = (pick + k) % members.Count;
                string j = JsonOf(ids[i]);
                if (j == null) return;                    // ainda chegando: espera
                try { if (TrackSave.FromJson(j).Faixas == mmSize) win = i; } catch { }
            }
            if (win < 0) return;

            var room = BuildRoom();
            string track = TrackName(ids[win]);
            var m = new NetMsg { t = "started", title = Clean(L.T("Partida rápida · ") + track, 40),
                rules = new NetRules { vmax = 17f, ramp = 0.5f, grip = 43f, collide = true, byTime = true, turbo = true, sorteio = seed, reslot = 0.3f } };
            foreach (var p in room.players) if (!NetGuest.Is(p.id)) m.pilots.Add(new NetPlayer { id = p.id, name = p.name, color = p.color, uid = p.uid, elo = p.elo, eloj = p.eloj });
            m.stages.Add(new NetStage { name = track, laps = 30, secs = 240, tempo = true, faixas = mmSize, hash = hashes[win], json = JsonOf(ids[win]) });
            for (int i = 0; i < members.Count; i++) m.mm.tracks.Add(new NetMMTrack { name = TrackName(ids[i]), by = Clean(members[i].name, 20) });
            m.mm.pick = win;
            var bytes = Encoding.UTF8.GetBytes(JsonUtility.ToJson(m));
            foreach (var x in members) if (x.id != b.MyId) b.SendTo(x.id, bytes, true);
            b.SetData("state", "racing");
            MatchStarted(m, b.MyId);
            Say(L.F("Pista sorteada: {0} (de {1}).", track, Clean(members[win].name, 20)));
        }

        void MatchStarted(NetMsg m, ulong host)
        {
            queuing = mmPending = false; mmLast = null; mmJsons.Clear();
            Enter();
            racing = true; raceHost = host; lobbyFlipSince = -1f;
            Emit(m);
            EmitRoom();
        }

        bool RequireHost()
        {
            if (!joined) return false;
            if (!IsHost) { Err("host", L.T("Só o host pode fazer isso.")); return false; }
            return true;
        }

        void Create(NetOut o)
        {
            if (joined) { Err("sala", L.T("Você já está numa sala.")); return; }
            b.Create(o.roomName, o.pub, ok =>
            {
                if (state != OnlineClient.State.Open) { b.Leave(); return; }
                if (!ok) { Err("erro", L.T("Não deu para criar a sala na Steam.")); return; }
                b.SetData("epoch", "1");                // "0" é "não pronto": a época começa em 1
                SaveSummaries();
                b.SetMyData("ready", "0"); b.SetMyData("g2", "0");
                AssignColor();
                Enter();
            });
        }

        void Join(NetOut o)
        {
            if (joined) { Err("sala", L.T("Você já está numa sala.")); return; }
            string code = (o.code ?? "").Trim().ToUpperInvariant();
            b.Search(code, list =>
            {
                var r = list.Count > 0 ? list[0] : null;
                if (r == null) { Err("sem-sala", L.T("Sala não encontrada. Confira o código.")); return; }
                if (r.players >= r.max) { Err("cheia", L.T("A sala está cheia.")); return; }
                b.Join(r.id, ok =>
                {
                    if (state != OnlineClient.State.Open) { b.Leave(); return; }
                    if (!ok) { Err("sem-sala", L.T("Não deu para entrar na sala.")); return; }
                    b.SetMyData("ready", "0"); b.SetMyData("g2", "0");
                    AssignColor();
                    Enter();
                });
            });
        }

        // Campeonato andando: quem entra (de volta de uma queda, ou para assistir) já aceita o que vem do host e pede o sync.
        void Enter()
        {
            joined = true; racing = b.Data("state") == "racing"; raceHost = b.Owner; lobbyFlipSince = -1f;
            known = new HashSet<ulong>(); foreach (var m in b.Members()) { known.Add(m.id); names[m.id] = m.name; }
            lastOwner = b.Owner;
            Emit(new NetMsg { t = "joined", you = Me, room = BuildRoom() });
        }

        void AssignColor()
        {
            foreach (var c in Champ.Colors) if (!ColorTaken(c)) { b.SetMyData("color", c); return; }
        }

        // guest: a cor que está sendo trocada é a do meu segundo jogador (a dele não conta como ocupada).
        bool ColorTaken(string col, bool guest = false)
        {
            foreach (var m in b.Members())
            {
                bool me = m.id == b.MyId;
                if ((!me || guest) && string.Equals(b.MemberData(m.id, "color"), col, StringComparison.OrdinalIgnoreCase)) return true;
                if ((!me || !guest) && HasGuest(m.id) && string.Equals(b.MemberData(m.id, "g2c"), col, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        // O segundo jogador do mesmo computador: dados do membro "g2" (1 = tem) e "g2c" (a cor dele).
        bool HasGuest(ulong id) => b.MemberData(id, "g2") == "1";

        void SetGuest(bool on)
        {
            if (!joined) return;
            if (racing) { Err("andamento", L.T("O campeonato já começou.")); return; }
            if (on == HasGuest(b.MyId)) return;
            if (!on) { b.SetMyData("g2", "0"); EmitRoom(); return; }
            if (BuildRoom().players.Count >= SteamLobbyClient.MaxMembers) { Err("cheia", L.T("A sala está cheia.")); return; }
            foreach (var c in Champ.Colors) if (!ColorTaken(c, true) && !string.Equals(c, b.MemberData(b.MyId, "color"), StringComparison.OrdinalIgnoreCase)) { b.SetMyData("g2c", c); break; }
            b.SetMyData("g2", "1");
            EmitRoom();
        }

        void SetColor(string color, bool guest)
        {
            if (!joined) return;
            if (racing) { Err("andamento", L.T("O campeonato já começou.")); return; }
            if (guest && !HasGuest(b.MyId)) return;
            string col = Array.Find(Champ.Colors, c => string.Equals(c, color, StringComparison.OrdinalIgnoreCase));
            if (col == null) { Err("cor", L.T("Cor inválida.")); return; }
            if (ColorTaken(col, guest)) { Err("cor-usada", L.T("Essa cor já é de outro piloto.")); return; }
            b.SetMyData(guest ? "g2c" : "color", col);
            EmitRoom();
        }

        // Visitante: sugere uma pista ao host (só no lobby), com o mesmo limite de tamanho e de ritmo do servidor Node.
        readonly List<float> suggTimes = new List<float>();
        readonly Dictionary<ulong, List<float>> suggFrom = new Dictionary<ulong, List<float>>();    // host: ritmo de cada remetente
        const int MaxSuggPerMin = 3;

        static bool SuggestionOk(string hash, string json) =>
            hash != null && hash.Length == 8 && !string.IsNullOrEmpty(json) && json.Length <= MaxTrackJson;

        static bool Rate(List<float> times)
        {
            float now = Time.realtimeSinceStartup;
            times.RemoveAll(t => now - t > 60f);
            if (times.Count >= MaxSuggPerMin) return false;
            times.Add(now);
            return true;
        }

        void Suggest(NetOut o)
        {
            if (!joined || IsHost) return;
            if (racing) { Err("andamento", L.T("O campeonato já começou.")); return; }
            if (!SuggestionOk(o.hash, o.json)) { Err("sugestao", L.T("Pista inválida ou grande demais.")); return; }
            if (!Rate(suggTimes)) { Err("rapido", L.T("Você sugeriu pistas demais em pouco tempo. Espere um minuto.")); return; }
            o.t = "suggested"; o.track = Clean(o.track, 60); o.faixas = TrackMath.Faixas(o.faixas);
            b.SendTo(b.Owner, Encoding.UTF8.GetBytes(JsonUtility.ToJson(o)), true);
        }

        void Chat(string text)
        {
            if (!joined) return;
            text = Clean(text, MaxChat);
            if (text.Length == 0) return;
            float now = Time.realtimeSinceStartup;
            chatTimes.RemoveAll(t => now - t > 3f);
            if (chatTimes.Count >= 5) { Err("rapido", L.T("Calma, você está mandando mensagens rápido demais.")); return; }
            chatTimes.Add(now);
            b.SendChat(text);
        }

        // Só o host. Os prontos de quem já tinha confirmado valem só para a "época" anterior: subir a época zera todos.
        void HandleStages(NetOutStages s)
        {
            if (!RequireHost()) return;
            if (racing) { Err("andamento", L.T("O campeonato já começou.")); return; }
            if (s.stages == null || s.stages.Count > MaxStages) { Err("etapas", L.F("No máximo {0} etapas.", MaxStages)); return; }
            var list = new List<NetStage>();
            foreach (var st in s.stages)
            {
                if (st != null && st.secs == 0) st.secs = 120;
                if (st == null || string.IsNullOrEmpty(st.json) || st.json.Length > MaxTrackJson || st.laps < 1 || st.laps > 30 || st.secs < 60 || st.secs > 600 || st.hash == null || st.hash.Length != 8)
                { Err("etapas", L.T("Etapa inválida ou pista grande demais.")); return; }
                list.Add(new NetStage { name = Clean(st.name, 60) is var n && n.Length > 0 ? n : L.T("Pista"), laps = st.laps, secs = st.secs, tempo = st.tempo, faixas = TrackMath.Faixas(st.faixas), hash = st.hash, json = st.json });
            }
            bool changed = list.Count != stageData.Count;
            for (int i = 0; !changed && i < list.Count; i++) changed = list[i].hash != stageData[i].hash || list[i].laps != stageData[i].laps || list[i].secs != stageData[i].secs || list[i].tempo != stageData[i].tempo;
            stageData.Clear(); stageData.AddRange(list);
            SaveSummaries();
            if (changed && b.Members().Exists(m => m.id != b.MyId && IsReady(m.id)))
            {
                BumpEpoch();
                Say(L.T("O host mudou as etapas: confirmem \"pronto\" de novo."));
            }
            EmitRoom();
        }

        void Start(NetOut o)
        {
            if (!RequireHost()) return;
            if (racing || b.Data("state") != "lobby") { Err("andamento", L.T("O campeonato já começou.")); return; }
            var room = BuildRoom();
            if (room.players.Count < 2) { Err("poucos", L.T("Precisa de pelo menos 2 pilotos.")); return; }
            if (stageData.Count == 0) { Err("sem-etapas", L.T("Escolha pelo menos uma pista.")); return; }
            var wait = room.players.FindAll(p => p.id != Me && !p.ready);
            if (wait.Count > 0) { Err("nao-prontos", L.T("Falta ficar pronto: ") + string.Join(", ", wait.ConvertAll(p => p.name)) + "."); return; }
            if (!(o.vmax >= 8 && o.vmax <= 20 && o.ramp >= 0.2f && o.ramp <= 1.5f && o.grip >= 15 && o.grip <= 45)) { Err("regras", L.T("Regras inválidas.")); return; }

            var m = new NetMsg { t = "started", title = Clean(o.name, 40) is var t && t.Length > 0 ? t : L.F("Campeonato de {0}", NameOf(b.MyId)), rules = new NetRules { vmax = o.vmax, ramp = o.ramp, grip = o.grip, collide = o.collide, byTime = o.byTime, turbo = o.turbo, sorteio = o.sorteio, reslot = o.reslot >= 0.1f && o.reslot <= 1.5f ? o.reslot : 0.3f } };
            foreach (var p in room.players) m.pilots.Add(new NetPlayer { id = p.id, name = p.name, color = p.color, uid = p.uid });
            foreach (var s in stageData) m.stages.Add(new NetStage { name = s.name, laps = s.laps, secs = s.secs, tempo = s.tempo, faixas = s.faixas, hash = s.hash, json = s.json });
            var bytes = Encoding.UTF8.GetBytes(JsonUtility.ToJson(m));
            if (bytes.Length > MaxReliable) { Err("etapas", L.T("As pistas são grandes demais para a Steam. Tire alguma etapa.")); return; }

            foreach (var p in room.players) if (p.id != Me && !NetGuest.Is(p.id)) b.SendTo(ulong.Parse(p.id), bytes, true);
            b.SetData("state", "racing");                // o lobby continua aberto: quem cair volta (o SteamID é o mesmo) e outros entram para assistir
            racing = true; raceHost = b.MyId; lobbyFlipSince = -1f;
            Say(L.F("{0} largou o campeonato \"{1}\".", NameOf(b.MyId), m.title));
            Emit(m);
            EmitRoom();
        }

        void End(string text)
        {
            if (!RequireHost()) return;
            if (!racing) return;
            EndRace(Clean(text, 100) is var t && t.Length > 0 ? t : L.T("O campeonato terminou."), true);
        }

        // Volta ao lobby. Quem manda (o host, ou o novo dono se o host saiu) grava o estado e zera os prontos.
        void EndRace(string text, bool announce)
        {
            racing = false; lobbyFlipSince = -1f;
            if (IsHost)
            {
                b.SetData("state", "lobby");
                BumpEpoch();
                b.SetJoinable(true);
                if (announce)
                {
                    var bytes = Encoding.UTF8.GetBytes(JsonUtility.ToJson(new NetMsg { t = "lobby", text = text }));
                    foreach (var m in b.Members()) if (m.id != b.MyId) b.SendTo(m.id, bytes, true);
                }
            }
            Emit(new NetMsg { t = "lobby", text = text });
            EmitRoom();
        }

        // ---------- Mensagens diretas ----------

        void Broadcast(string json, bool reliable)
        {
            var bytes = Encoding.UTF8.GetBytes(json);
            foreach (var m in b.Members()) if (m.id != b.MyId) b.SendTo(m.id, bytes, reliable);
        }

        void OnPeer(ulong from, byte[] data)
        {
            bool inQueue = queuing || mmPending;
            if (!(joined || inQueue) || !(known.Contains(from) || inQueue && b.Members().Exists(x => x.id == from))) return;
            NetMsg m;
            try { m = JsonUtility.FromJson<NetMsg>(Encoding.UTF8.GetString(data)); } catch { return; }
            if (m == null || string.IsNullOrEmpty(m.t)) return;
            if (inQueue)
            {
                if (m.t == "mmjson" && b.Owner == b.MyId && SuggestionOk("00000000", m.json)) mmJsons[from] = m.json;
                else if (m.t == "started" && from == b.Owner) MatchStarted(m, from);
                return;
            }
            bool fromHost = from == b.Owner && !IsHost;
            switch (m.t)
            {
                case "in": if (IsHost && racing) { m.from = m.g ? NetGuest.Id(from.ToString()) : from.ToString(); Emit(m); } break;      // o id vem de quem mandou, não do texto
                case "suggested":
                    if (!IsHost || racing || !SuggestionOk(m.hash, m.json)) break;
                    if (!suggFrom.TryGetValue(from, out var times)) suggFrom[from] = times = new List<float>();
                    if (!Rate(times)) break;
                    m.from = from.ToString(); m.name = Clean(NameOf(from), 20); m.color = ColorOf(from);   // quem mandou vem da Steam, não do texto
                    m.track = Clean(m.track, 60); m.faixas = TrackMath.Faixas(m.faixas);
                    Emit(m); break;
                case "sync":                                                                  // visitante pede o campeonato (um por segundo)
                    if (!IsHost || !racing) break;
                    if (syncAt.TryGetValue(from, out float last) && Time.realtimeSinceStartup - last < 1f) break;
                    syncAt[from] = Time.realtimeSinceStartup;
                    Emit(new NetMsg { t = "sync", from = from.ToString() }); break;
                case "pistas":
                    if (fromHost && !racing) { Emit(m); break; }                              // o desenho das etapas chegou
                    if (!IsHost || racing) break;                                             // pedido de um visitante (um por segundo)
                    if (pistasAt.TryGetValue(from, out float pa) && Time.realtimeSinceStartup - pa < 1f) break;
                    pistasAt[from] = Time.realtimeSinceStartup;
                    // Uma mensagem por etapa, para nenhuma passar do limite da Steam.
                    foreach (var st in stageData)
                    {
                        var one = new NetMsg { t = "pistas" };
                        one.stages.Add(new NetStage { name = st.name, faixas = st.faixas, hash = st.hash, json = st.json });
                        var bytes = Encoding.UTF8.GetBytes(JsonUtility.ToJson(one));
                        if (bytes.Length <= MaxReliable) b.SendTo(from, bytes, true);
                    }
                    break;
                case "started": if (fromHost && !racing) { racing = true; raceHost = from; lobbyFlipSince = -1f; Emit(m); } break;
                case "lobby": if (fromHost && racing) { racing = false; lobbyFlipSince = -1f; Emit(m); EmitRoom(); } break;
                case "snap": case "ev": if (fromHost && racing) Emit(m); break;
            }
        }

        // ---------- Lobby → mensagens ----------

        void OnMembers()
        {
            if (queuing) { known = new HashSet<ulong>(); foreach (var m in b.Members()) { known.Add(m.id); names[m.id] = m.name; } return; }
            if (!joined) return;
            var cur = new HashSet<ulong>();
            foreach (var m in b.Members())
            {
                cur.Add(m.id);
                if (!known.Contains(m.id)) { names[m.id] = m.name; Say(L.F("{0} entrou na sala.", m.name)); }
                else names[m.id] = m.name;
            }
            foreach (var id in known) if (!cur.Contains(id)) Say(L.F("{0} saiu da sala.", NameOf(id)));
            known = cur;
            AdoptRaceHost();
            EmitRoom();
        }

        // O host da corrida saiu: o novo dono do lobby (a Steam escolhe) assume, e a aba recomeça a bateria da vez.
        void AdoptRaceHost()
        {
            if (!racing || known.Contains(raceHost) || b.Owner == 0 || !known.Contains(b.Owner)) return;
            raceHost = b.Owner;
            Say(L.F("{0} agora é o host: a bateria da vez recomeça.", NameOf(raceHost)));
        }

        void OnChat(ulong from, string text)
        {
            if (!joined) return;
            Emit(new NetMsg { t = "chat", from = from.ToString(), name = Clean(NameOf(from), 20), color = ColorOf(from), text = Clean(text, MaxChat), time = DateTimeOffset.Now.ToUnixTimeMilliseconds() });
        }

        void Say(string text) => Emit(new NetMsg { t = "chat", sys = true, text = text, time = DateTimeOffset.Now.ToUnixTimeMilliseconds() });
        void Err(string code, string text) => Emit(new NetMsg { t = "error", code = code, text = text });
        void Emit(NetMsg m) => Message?.Invoke(m);
        void EmitRoom() { if (joined) Emit(new NetMsg { t = "room", room = BuildRoom() }); }

        string NameOf(ulong id)
        {
            foreach (var m in b.Members()) if (m.id == id) return m.name;
            return names.TryGetValue(id, out var n) ? n : L.T("Jogador");
        }

        string ColorOf(ulong id) { var c = b.MemberData(id, "color"); return string.IsNullOrEmpty(c) ? "#8A948C" : c; }

        string EpochNow() { var e = b.Data("epoch"); return string.IsNullOrEmpty(e) ? "1" : e; }
        bool IsReady(ulong id) { var r = b.MemberData(id, "ready"); return id == b.Owner || (!string.IsNullOrEmpty(r) && r != "0" && r == EpochNow()); }
        void BumpEpoch() { int.TryParse(EpochNow(), out int e); b.SetData("epoch", (e + 1).ToString()); }

        void SaveSummaries()
        {
            var sum = new StageSummary();
            foreach (var s in stageData) sum.s.Add(new NetStage { name = s.name, laps = s.laps, secs = s.secs, tempo = s.tempo, faixas = s.faixas, hash = s.hash });
            b.SetData("stages", stageData.Count.ToString());
            b.SetData("stl", JsonUtility.ToJson(sum));
        }

        // "1032:12" (Elo e partidas) dos dados do membro na fila; fora do formato, 0 (sem Elo).
        static void EloOf(string s, out int elo, out int jogos)
        {
            elo = jogos = 0;
            var a = (s ?? "").Split(':');
            if (a.Length == 2 && int.TryParse(a[0], out int e) && int.TryParse(a[1], out int j) && e >= Elo.Min && e <= 4000 && j >= 0) { elo = e; jogos = j; }
        }

        NetRoom BuildRoom()
        {
            var r = new NetRoom { code = b.Data("code"), name = b.Data("name"), pub = b.Data("pub") == "1", mm = b.Data("mm") != "" && b.Data("mm") != "0", host = b.Owner.ToString(), max = SteamLobbyClient.MaxMembers, state = b.Data("state") };
            foreach (var m in b.Members())
            {
                var p = new NetPlayer { id = m.id.ToString(), name = Clean(m.name, 20), color = ColorOf(m.id), ready = IsReady(m.id), uid = "steam:" + m.id };
                EloOf(b.MemberData(m.id, "elo"), out p.elo, out p.eloj);
                r.players.Add(p);
                if (HasGuest(m.id))
                {
                    var gc = b.MemberData(m.id, "g2c");
                    r.players.Add(new NetPlayer { id = NetGuest.Id(p.id), name = NetGuest.Name(p.name), color = string.IsNullOrEmpty(gc) ? "#8A948C" : gc, ready = p.ready, uid = "steam:" + NetGuest.Id(p.id) });
                }
            }
            try { var sum = JsonUtility.FromJson<StageSummary>(b.Data("stl")); if (sum != null) r.stages = sum.s; } catch { }
            return r;
        }

        // Tira controle e espaços repetidos (o mesmo que o servidor Node).
        static string Clean(string s, int max)
        {
            var sb = new StringBuilder();
            bool space = false;
            foreach (char c in s ?? "")
            {
                if (char.IsControl(c) || char.IsWhiteSpace(c)) { space = sb.Length > 0; continue; }
                if (space) { sb.Append(' '); space = false; }
                sb.Append(c);
            }
            return sb.Length > max ? sb.ToString(0, max) : sb.ToString();
        }
    }
}
