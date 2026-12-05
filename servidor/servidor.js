// Servidor de salas do campeonato online do Autorama Creator (seção "Campeonato online" do guia).
// Só repassa mensagens: guarda as salas, os nomes, as cores, o chat e a lista de pistas escolhida pelo host.
// Uso: npm install && npm start   (porta em PORT, padrão 8080)
'use strict';
const http = require('http');
const { WebSocketServer } = require('ws');
const { criarDesafios } = require('./desafios');
const { criarSite } = require('./site');
const { abrirBanco, memoria } = require('./banco');

const PROTOCOL = 8;                    // muda quando as mensagens deixam de combinar com o cliente (OnlineClient.Protocol)
const MAX_PLAYERS = 8;                 // o mesmo limite do campeonato
const MAX_STAGES = 12;
const MAX_TRACK_JSON = 100 * 1024;     // por pista
const MAX_ROOMS = 500;
const CHAT_MAX = 200, CHAT_KEEP = 50;
const NAME_MAX = 20, ROOM_MAX = 30;
const CHAT_RATE = { n: 5, ms: 3000 };  // 5 mensagens a cada 3 s
const PING_MS = 15000;
const MAX_SUGG_MIN = 3;               // pistas sugeridas por minuto por jogador
const MAX_RELAY = 16 * 1024;           // snapshot da corrida (o evento pode ir até o limite da mensagem: o sync leva as pistas)
const SYNC_MS = 1000;                  // um pedido de sync por segundo por jogador
const IN_RATE = 120;                   // entradas (botão) por segundo de cada visitante
const MAX_CONN_IP = 20;                // conexões abertas ao mesmo tempo por endereço
const MAX_CREATES_IP = 6;              // salas criadas por minuto por endereço
const CODE_CHARS = 'ABCDEFGHJKLMNPQRSTUVWXYZ23456789';   // sem 0/O/1/I
// Partida rápida (seção 62 do guia): fila por tamanho de pista; com a fila cheia, sorteia uma das pistas e larga sozinho.
const MM_SIZES = [2, 4, 6, 8];
const MM_SECS = 240;                   // sempre por tempo: 4 minutos
const MM_RULES = { vmax: 17, ramp: 0.5, grip: 43, collide: true, byTime: true, turbo: true, reslot: 0.3 };   // os padrões do RaceSettings
const COLORS = ['#E0362C', '#2563EB', '#F2B705', '#16A34A', '#9333EA', '#F97316', '#0EA5B7', '#E04B95'];   // PILOT_COLORS do guia

// Tira controle e espaços repetidos; nome vazio vira ''.
const clean = (s, max) => String(s == null ? '' : s).replace(/[\u0000-\u001f\u007f]/g, ' ').replace(/\s+/g, ' ').trim().slice(0, max);

// trustProxy: atrás de Fly.io/Caddy/nginx o endereço do jogador vem no cabeçalho, não no socket.
function criarServidor({ port = 8080, host = '0.0.0.0', trustProxy = false, maxConnPerIp = MAX_CONN_IP, maxCreatesPerMin = MAX_CREATES_IP, banco = memoria(null), agora, buscarPagina, google } = {}) {
  const rooms = new Map();             // code -> room
  const conns = new Map();             // ip -> conexões abertas
  const creates = new Map();           // ip -> horas das últimas salas criadas
  const queues = new Map(MM_SIZES.map(n => [n, []]));   // tamanho -> [{ c, name, uid, track, hash, json }]
  let nextId = 1;
  const ipOf = req => {
    const fwd = trustProxy && (req.headers['fly-client-ip'] || String(req.headers['x-forwarded-for'] || '').split(',')[0].trim());
    return fwd || req.socket.remoteAddress || '?';
  };

  const desafios = criarDesafios(google === undefined ? { banco, ipOf, agora } : { banco, ipOf, agora, google });
  const site = criarSite({ desafios, agora, buscar: buscarPagina });
  const http_ = http.createServer((req, res) => {
    if (desafios(req, res) || site(req, res)) return;
    if (req.url === '/saude') { res.writeHead(200, { 'content-type': 'text/plain' }); res.end(`ok salas=${rooms.size} protocolo=${PROTOCOL}`); return; }
    res.writeHead(404); res.end();
  });
  const wss = new WebSocketServer({ server: http_, maxPayload: 2 * 1024 * 1024 });

  const send = (c, msg) => { if (c.ws.readyState === 1) c.ws.send(JSON.stringify(msg)); };
  const fail = (c, code, text) => send(c, { t: 'error', code, text });
  // Os pilotos da sala: cada conexão e, logo depois dela, o segundo jogador do mesmo computador (c.guest), se tiver.
  const pilots = r => r.players.flatMap(c => c.guest ? [c, c.guest] : [c]);
  const snapshot = r => ({
    code: r.code, name: r.name, pub: r.pub, mm: !!r.mm, host: r.host, max: MAX_PLAYERS, state: r.state,
    // o host está sempre pronto; o segundo jogador fica pronto junto com o dono
    players: pilots(r).map(p => { const o = p.owner || p; return { id: p.id, name: p.name, color: p.color, uid: p.uid, ready: o.id === r.host || !!o.ready, elo: r.mm && !p.owner ? p.elo || 0 : 0, eloj: r.mm && !p.owner ? p.eloj || 0 : 0 }; }),
    stages: r.stages.map(s => ({ name: s.name, laps: s.laps, secs: s.secs, tempo: s.tempo, faixas: s.faixas, hash: s.hash })),
  });
  const broadcast = (r, msg) => r.players.forEach(p => send(p, msg));
  const pushRoom = r => broadcast(r, { t: 'room', room: snapshot(r) });
  const mmCounts = () => MM_SIZES.map(n => queues.get(n).length);
  // Cada um pode estar em várias filas (seção 62.2): mostra a mais perto de encher (mais gente; empate, a menor).
  const mmStatus = c => {
    let best = 0;
    for (const n of c.mm || []) { const k = queues.get(n).length; if (!best || k > queues.get(best).length || (k === queues.get(best).length && n < best)) best = n; }
    const q = best ? queues.get(best) : [];
    send(c, { t: 'mm', faixas: best, n: q.length, need: best, tracks: q.map(x => x.track), sizes: c.mm || [], mmq: mmCounts() });
  };
  const mmPush = n => { const seen = new Set(); queues.get(n).forEach(e => { if (!seen.has(e.c)) { seen.add(e.c); mmStatus(e.c); } }); };
  const mmOut = c => {
    const was = c.mm || []; c.mm = null;
    for (const n of was) { const q = queues.get(n), i = q.findIndex(e => e.c === c); if (i >= 0) { q.splice(i, 1); mmPush(n); } }
  };
  const say = (r, text) => {
    const m = { t: 'chat', sys: true, text, time: Date.now() };
    r.chat.push(m); if (r.chat.length > CHAT_KEEP) r.chat.shift();
    broadcast(r, m);
  };

  function newCode() {
    for (;;) {
      let s = ''; for (let i = 0; i < 5; i++) s += CODE_CHARS[Math.floor(Math.random() * CODE_CHARS.length)];
      if (!rooms.has(s)) return s;
    }
  }
  const freeColor = r => COLORS.find(c => !pilots(r).some(p => p.color === c));
  // O segundo jogador do mesmo computador: id "<id>#2", nome "<nome> 2", uid "<uid>:2". Vai e volta junto com a conexão.
  const GUEST = '#2';
  const makeGuest = (c, color) => ({ owner: c, id: c.id + GUEST, name: c.name.slice(0, NAME_MAX - 2) + ' 2', uid: c.uid ? c.uid + ':2' : '', color: color || null });

  function validName(c, name) {
    const n = clean(name, NAME_MAX);
    if (!n) { fail(c, 'nome', 'Digite seu nome.'); return null; }
    return n;
  }

  // O id fixo do jogador (o melhor pessoal online fica preso a ele): letras, números, ":" e "-". Repetido na sala: fica vazio.
  const validUid = (r, uid) => {
    const u = typeof uid === 'string' && /^[A-Za-z0-9:-]{8,64}$/.test(uid) ? uid : '';
    return u && !pilots(r).some(p => p.uid === u) ? u : '';
  };

  function enter(c, r, name, uid) {
    c.name = name; c.color = freeColor(r); c.room = r; c.uid = validUid(r, uid);
    // Campeonato andando: quem já era piloto (mesmo uid) volta com o id e a cor de antes; os outros entram para assistir.
    const seat = r.state === 'racing' && c.uid && r.seats.get(c.uid);
    const back = seat && !r.players.some(p => p.id === seat.id);
    if (back) { c.id = seat.id; if (!pilots(r).some(p => p.color === seat.color)) c.color = seat.color; }
    r.players.push(c);
    const gseat = back && r.seats.get(c.uid + ':2');
    if (gseat) { c.guest = makeGuest(c, gseat.color); if (pilots(r).some(p => p !== c.guest && p.color === gseat.color)) c.guest.color = freeColor(r); }
    if (!r.players.some(p => p.id === r.host)) r.host = c.id;    // a sala tinha ficado só com a conexão velha
    send(c, { t: 'joined', you: c.id, room: snapshot(r), chat: r.chat });
    say(r, back ? `${name} voltou à sala.` : r.state === 'racing' ? `${name} entrou para assistir.` : `${name} entrou na sala.`);
    pushRoom(r);
  }

  // Campeonato acabou (ou foi interrompido): todos voltam ao lobby e precisam confirmar "pronto" de novo.
  function backToLobby(r, text) {
    r.state = 'lobby'; r.seats = null;
    r.players.forEach(p => { p.ready = false; });
    broadcast(r, { t: 'lobby', text });
    pushRoom(r);
  }

  function leave(c) {
    mmOut(c);
    const r = c.room; if (!r) return;
    c.room = null; c.guest = null;
    r.players = r.players.filter(p => p !== c);
    if (!r.players.length) { rooms.delete(r.code); return; }
    say(r, `${c.name} saiu da sala.`);
    if (r.host === c.id) {
      // No campeonato o novo host assume a corrida: todos têm a tabela, e ele recomeça a bateria da vez.
      r.host = r.players[0].id;
      say(r, r.state === 'racing' ? `${r.players[0].name} agora é o host: a bateria da vez recomeça.` : `${r.players[0].name} agora é o host.`);
    }
    pushRoom(r);
  }

  // Começa o campeonato: entrega a todos as pistas (JSON) e as regras. extra: campos a mais no "started" (o sorteio da partida rápida).
  function launch(r, title, rules, extra) {
    r.state = 'racing';
    r.seats = new Map(pilots(r).filter(p => p.uid).map(p => [p.uid, { id: p.id, color: p.color }]));   // para quem cair voltar ao mesmo lugar
    broadcast(r, Object.assign({ t: 'started', title, rules, pilots: snapshot(r).players, stages: r.stages.map(s => ({ name: s.name, laps: s.laps, secs: s.secs, tempo: s.tempo, faixas: s.faixas, hash: s.hash, json: s.json })) }, extra));
  }

  // Fila cheia: sala privada com os primeiros n, uma das pistas sorteada (pista repetida conta mais), e larga.
  function mmMatch(n) {
    const q = queues.get(n);
    if (q.length < n || rooms.size >= MAX_ROOMS) return;
    const group = q.splice(0, n);
    group.forEach(e => mmOut(e.c));   // sai das outras filas em que estava
    const pick = require('crypto').randomInt(group.length), win = group[pick];
    const r = { code: newCode(), name: `Partida rápida · ${n} carros`, pub: false, mm: true, host: group[0].c.id, state: 'lobby', players: [], chat: [],
      stages: [{ name: win.track, laps: 30, secs: MM_SECS, tempo: true, faixas: n, hash: win.hash, json: win.json }] };
    rooms.set(r.code, r);
    group.forEach(e => enter(e.c, r, e.name, e.uid));
    launch(r, `Partida rápida · ${win.track}`, Object.assign({ sorteio: require('crypto').randomInt(1, 2147483647) }, MM_RULES),
      { mm: { tracks: group.map(e => ({ name: e.track, by: e.name })), pick } });
    say(r, `Pista sorteada: ${win.track} (de ${win.name}).`);
    pushRoom(r);
    mmPush(n);
  }

  // Corrida: o host manda snapshots e eventos para todos; os outros só mandam o botão, e só para o host.
  // to: só para um jogador (a resposta a um sync).
  const forward = (c, raw, max, to) => {
    const r = c.room;
    if (!r || r.state !== 'racing' || r.host !== c.id || raw.length > max) return;
    r.players.forEach(p => { if (p !== c && (!to || p.id === to)) p.ws.readyState === 1 && p.ws.send(raw); });
  };

  const handlers = {
    list(c) {
      const out = [...rooms.values()].filter(r => r.pub && r.state === 'lobby').map(r => ({
        code: r.code, name: r.name, host: r.players.find(p => p.id === r.host).name, players: pilots(r).length, max: MAX_PLAYERS, stages: r.stages.length,
      }));
      send(c, { t: 'rooms', rooms: out, mmq: mmCounts() });
    },
    // A primeira mensagem de todo cliente: a versão do protocolo. Versão diferente: avisa e derruba.
    hello(c, m) {
      if (Number(m.ver) !== PROTOCOL) { fail(c, 'versao', 'Esta versão do jogo não combina com o servidor. Atualize o jogo.'); return c.ws.close(); }
      c.ok = true;
    },
    create(c, m) {
      if (c.room) return fail(c, 'sala', 'Você já está numa sala.');
      const name = validName(c, m.name); if (!name) return;
      if (rooms.size >= MAX_ROOMS) return fail(c, 'cheio', 'O servidor está lotado. Tente mais tarde.');
      const now = Date.now(), recent = (creates.get(c.ip) || []).filter(t => now - t < 60000);
      if (recent.length >= maxCreatesPerMin) return fail(c, 'muitas-salas', 'Você criou muitas salas em pouco tempo. Espere um minuto.');
      recent.push(now); creates.set(c.ip, recent);
      const r = { code: newCode(), name: clean(m.roomName, ROOM_MAX) || `Sala de ${name}`, pub: !!m.pub, host: c.id, state: 'lobby', players: [], stages: [], chat: [] };
      rooms.set(r.code, r);
      enter(c, r, name, m.uid);
    },
    join(c, m) {
      if (c.room) return fail(c, 'sala', 'Você já está numa sala.');
      const name = validName(c, m.name); if (!name) return;
      const r = rooms.get(clean(m.code, 8).toUpperCase());
      if (!r) return fail(c, 'sem-sala', 'Sala não encontrada. Confira o código.');
      // Voltando de uma queda que o servidor ainda não percebeu: a conexão velha do mesmo jogador sai.
      const old = r.state === 'racing' && typeof m.uid === 'string' && m.uid && r.players.find(p => p.uid === m.uid);
      if (old) { leave(old); old.ws.terminate(); if (!rooms.has(r.code)) rooms.set(r.code, r); }
      if (pilots(r).length >= MAX_PLAYERS) return fail(c, 'cheia', 'A sala está cheia.');
      if (pilots(r).some(p => p.name.toLowerCase() === name.toLowerCase())) return fail(c, 'nome-usado', 'Já tem alguém com esse nome na sala.');
      enter(c, r, name, m.uid);
    },
    leave(c) { leave(c); send(c, { t: 'left' }); },
    // Partida rápida: entra na fila (on) com o tamanho (faixas) e a pista que concorre ao sorteio, ou sai dela.
    mm(c, m) {
      mmOut(c);
      if (!m.on) return send(c, { t: 'mm', faixas: 0, n: 0, need: 0, tracks: [], mmq: mmCounts() });
      if (c.room) return fail(c, 'sala', 'Você já está numa sala.');
      // opts: uma pista adaptada para cada tamanho marcado (seção 62.2); sem opts, o tamanho único de antes.
      const opts = Array.isArray(m.opts) && m.opts.length ? m.opts.slice(0, MM_SIZES.length) : [{ faixas: m.faixas, name: m.track, hash: m.hash, json: m.json }];
      const name = validName(c, m.name); if (!name) return;
      const sizes = [];
      for (const o of opts) {
        const n = Number(o && o.faixas);
        if (!MM_SIZES.includes(n) || sizes.includes(n)) return fail(c, 'mm', 'Tamanho de pista inválido.');
        if (!/^[0-9a-f]{8}$/.test(String(o.hash)) || typeof o.json !== 'string' || !o.json || o.json.length > MAX_TRACK_JSON)
          return fail(c, 'mm', 'Pista inválida ou grande demais.');
        let fx; try { fx = Number(JSON.parse(o.json).faixas) || 2; } catch (e) { fx = 0; }
        if (fx !== n) return fail(c, 'mm', `A pista não é de ${n} carros.`);
        if (queues.get(n).some(e => e.name.toLowerCase() === name.toLowerCase())) return fail(c, 'nome-usado', 'Já tem alguém com esse nome na fila.');
        sizes.push(n);
      }
      const uidOk = typeof m.uid === 'string' && /^[A-Za-z0-9:-]{8,64}$/.test(m.uid);
      opts.forEach((o, k) => {
        const q = queues.get(sizes[k]);
        q.push({ c, name, uid: uidOk && !q.some(e => e.uid === m.uid) ? m.uid : '', track: clean(o.name, 60) || 'Pista', hash: o.hash, json: o.json });
      });
      // Elo da partida rápida (seção 89): o cliente diz o seu; o servidor só confere a faixa e repassa no started.
      const elo = Math.round(Number(m.elo)), eloj = Math.round(Number(m.eloj));
      c.elo = elo >= 100 && elo <= 4000 ? elo : 0; c.eloj = c.elo && eloj >= 0 ? eloj : 0;
      c.mm = sizes;
      sizes.forEach(mmPush);
      for (const n of sizes) { if (!c.mm) break; mmMatch(n); }
    },
    // Pronto para largar. O host está sempre pronto; mexer nas pistas (ou chegar alguém) zera os outros.
    ready(c, m) {
      const r = c.room; if (!r) return;
      if (r.state !== 'lobby') return fail(c, 'andamento', 'O campeonato já começou.');
      if (r.host === c.id) return;
      c.ready = !!m.ready; pushRoom(r);
    },
    // Só o host, com todos prontos: começa o campeonato e entrega a todos as pistas (JSON) e as regras.
    start(c, m) {
      const r = c.room; if (!r) return;
      if (r.host !== c.id) return fail(c, 'host', 'Só o host começa o campeonato.');
      if (r.state !== 'lobby') return fail(c, 'andamento', 'O campeonato já começou.');
      if (pilots(r).length < 2) return fail(c, 'poucos', 'Precisa de pelo menos 2 pilotos.');
      if (!r.stages.length) return fail(c, 'sem-etapas', 'Escolha pelo menos uma pista.');
      const falta = r.players.filter(p => p !== c && !p.ready);
      if (falta.length) return fail(c, 'nao-prontos', `Falta ficar pronto: ${falta.map(p => p.name).join(', ')}.`);
      const rules = { vmax: Number(m.vmax), ramp: Number(m.ramp), grip: Number(m.grip), collide: !!m.collide, byTime: !!m.byTime, turbo: m.turbo !== false, sorteio: Number(m.sorteio) | 0, reslot: Number(m.reslot) >= 0.1 && Number(m.reslot) <= 1.5 ? Number(m.reslot) : 0.3 };   // reslot: segundos do recolocar (cliente antigo: 0,3)   // turbo: ausente (cliente antigo) = ligado; sorteio: seed das baterias (cliente antigo: 0)
      if (!(rules.vmax >= 8 && rules.vmax <= 20 && rules.ramp >= 0.2 && rules.ramp <= 1.5 && rules.grip >= 15 && rules.grip <= 45)) return fail(c, 'regras', 'Regras inválidas.');
      const title = clean(m.name, 40) || `Campeonato de ${c.name}`;
      launch(r, title, rules);
      say(r, `${c.name} largou o campeonato "${title}".`);
      pushRoom(r);
    },
    // Host: acabou (ou desistiu). Todos voltam ao lobby.
    end(c, m) {
      const r = c.room; if (!r || r.state !== 'racing') return;
      if (r.host !== c.id) return fail(c, 'host', 'Só o host encerra o campeonato.');
      backToLobby(r, clean(m.text, 100) || 'O campeonato terminou.');
    },
    // Visitante → host: o estado do botão (held) e o contador de "recolocar" (re).
    in(c, m) {
      const r = c.room; if (!r || r.state !== 'racing' || r.host === c.id) return;
      const now = Date.now();
      c.inTimes = (c.inTimes || []).filter(t => now - t < 1000);
      if (c.inTimes.length >= IN_RATE) return;
      c.inTimes.push(now);
      const host = r.players.find(p => p.id === r.host);
      // gp: nível do acelerador em % (gatilho do controle ou tecla de meia). Ausente = 100.
      const gp = Math.max(1, Math.min(100, Math.round(Number(m.gp)) || 100));
      // ts: o relógio do visitante, devolvido no snapshot para ele medir a latência.
      const ts = Math.max(0, Math.min(2147483647, Math.round(Number(m.ts)) || 0));
      const from = m.g && c.guest ? c.guest.id : c.id;    // g: o botão é do segundo jogador
      // car: o ajuste do carro escolhido antes da etapa cs (seção 48 do guia); 0 = não é escolha.
      const car = Math.max(0, Math.min(1944, Math.round(Number(m.car)) || 0)), cs = Math.max(0, Math.min(MAX_STAGES, Math.round(Number(m.cs)) || 0));
      const pz = Math.max(0, Math.min(1e6, Math.round(Number(m.pz)) || 0));   // pz: contador do P (pausa; seção 53)
      if (host) send(host, { t: 'in', from, held: !!m.held, gp, tb: !!m.tb, re: Math.max(0, Math.min(1e6, Math.round(Number(m.re)) || 0)), ts, car, cs, pz });
    },
    color(c, m) {
      const r = c.room; if (!r) return;
      if (r.state !== 'lobby') return fail(c, 'andamento', 'O campeonato já começou.');
      const col = String(m.color || '').toUpperCase();
      if (!COLORS.includes(col)) return fail(c, 'cor', 'Cor inválida.');
      const who = m.g ? c.guest : c;                     // g: a cor do segundo jogador
      if (!who) return;
      if (pilots(r).some(p => p !== who && p.color === col)) return fail(c, 'cor-usada', 'Essa cor já é de outro piloto.');
      who.color = col; pushRoom(r);
    },
    // Liga (on) ou tira o segundo jogador do mesmo computador. Só no lobby.
    guest(c, m) {
      const r = c.room; if (!r) return;
      if (r.state !== 'lobby') return fail(c, 'andamento', 'O campeonato já começou.');
      if (!m.on) { if (c.guest) { say(r, `${c.guest.name} saiu da sala.`); c.guest = null; pushRoom(r); } return; }
      if (c.guest) return;
      if (pilots(r).length >= MAX_PLAYERS) return fail(c, 'cheia', 'A sala está cheia.');
      const g = makeGuest(c);
      if (pilots(r).some(p => p.name.toLowerCase() === g.name.toLowerCase())) return fail(c, 'nome-usado', 'Já tem alguém com esse nome na sala.');
      g.color = freeColor(r);
      c.guest = g;
      say(r, `${g.name} entrou na sala (no computador de ${c.name}).`);
      pushRoom(r);
    },
    chat(c, m) {
      const r = c.room; if (!r) return;
      const text = clean(m.text, CHAT_MAX); if (!text) return;
      const now = Date.now();
      c.chatTimes = (c.chatTimes || []).filter(t => now - t < CHAT_RATE.ms);
      if (c.chatTimes.length >= CHAT_RATE.n) return fail(c, 'rapido', 'Calma, você está mandando mensagens rápido demais.');
      c.chatTimes.push(now);
      const msg = { t: 'chat', from: c.id, name: c.name, color: c.color, text, time: now };
      r.chat.push(msg); if (r.chat.length > CHAT_KEEP) r.chat.shift();
      broadcast(r, msg);
    },
    // Só o host: escolhe as pistas (nome, voltas, identidade e o JSON da pista, guardado para a largada).
    stages(c, m) {
      const r = c.room; if (!r) return;
      if (r.host !== c.id) return fail(c, 'host', 'Só o host escolhe as pistas.');
      if (r.state !== 'lobby') return fail(c, 'andamento', 'O campeonato já começou.');
      if (!Array.isArray(m.stages) || m.stages.length > MAX_STAGES) return fail(c, 'etapas', `No máximo ${MAX_STAGES} etapas.`);
      const out = [];
      for (const s of m.stages) {
        const laps = Math.round(Number(s && s.laps));
        const secs = s && s.secs != null && Number(s.secs) !== 0 ? Math.round(Number(s.secs)) : 120;   // corrida por tempo (cliente antigo: 120)
        if (!s || !/^[0-9a-f]{8}$/.test(String(s.hash)) || !(laps >= 1 && laps <= 30) || !(secs >= 60 && secs <= 600) || typeof s.json !== 'string' || !s.json || s.json.length > MAX_TRACK_JSON)
          return fail(c, 'etapas', 'Etapa inválida ou pista grande demais.');
        // tempo: o formato que o host escolheu (por tempo); faixas: pista de 2, 4, 6 ou 8 carros. Só repassados para os visitantes verem.
        out.push({ name: clean(s.name, 60) || 'Pista', laps, secs, tempo: !!s.tempo, faixas: [4, 6, 8].includes(Number(s.faixas)) ? Number(s.faixas) : 2, hash: s.hash, json: s.json });
      }
      const mudou = JSON.stringify(out.map(s => [s.hash, s.laps, s.secs, s.tempo])) !== JSON.stringify(r.stages.map(s => [s.hash, s.laps, s.secs, s.tempo]));
      r.stages = out;
      if (mudou && r.players.some(p => p !== c && p.ready)) { r.players.forEach(p => { p.ready = false; }); say(r, 'O host mudou as etapas: confirmem "pronto" de novo.'); }
      pushRoom(r);
    },
    // Visitante: sugere uma pista ao host (só no lobby). O servidor só repassa ao host; quem decide é ele.
    suggest(c, m) {
      const r = c.room; if (!r) return;
      if (r.state !== 'lobby') return fail(c, 'andamento', 'O campeonato já começou.');
      if (r.host === c.id) return;
      if (!/^[0-9a-f]{8}$/.test(String(m.hash)) || typeof m.json !== 'string' || !m.json || m.json.length > MAX_TRACK_JSON)
        return fail(c, 'sugestao', 'Pista inválida ou grande demais.');
      const now = Date.now(); c.sugg = (c.sugg || []).filter(t => now - t < 60000);
      if (c.sugg.length >= MAX_SUGG_MIN) return fail(c, 'rapido', 'Você sugeriu pistas demais em pouco tempo. Espere um minuto.');
      c.sugg.push(now);
      const host = r.players.find(p => p.id === r.host); if (!host) return;
      send(host, { t: 'suggested', from: c.id, name: c.name, color: c.color, track: clean(m.track, 60) || 'Pista', hash: m.hash, faixas: [4, 6, 8].includes(Number(m.faixas)) ? Number(m.faixas) : 2, json: m.json });
    },
    visibility(c, m) {
      const r = c.room; if (!r) return;
      if (r.host !== c.id) return fail(c, 'host', 'Só o host muda a visibilidade.');
      r.pub = !!m.pub; pushRoom(r);
    },
    // Visitante → host: "me manda o campeonato" (entrou no meio, voltou de uma queda ou perdeu um resultado).
    sync(c) {
      const r = c.room; if (!r || r.state !== 'racing' || r.host === c.id) return;
      const now = Date.now(); if (now - (c.syncAt || 0) < SYNC_MS) return;
      c.syncAt = now;
      const host = r.players.find(p => p.id === r.host);
      if (host) send(host, { t: 'sync', from: c.id });
    },
    // Visitante no lobby: pede o desenho das etapas (o snapshot da sala só leva o resumo; seção 23). Um por segundo.
    pistas(c) {
      const r = c.room; if (!r || r.state !== 'lobby' || r.host === c.id) return;
      const now = Date.now(); if (now - (c.pistasAt || 0) < SYNC_MS) return;
      c.pistasAt = now;
      send(c, { t: 'pistas', stages: r.stages.map(s => ({ name: s.name, faixas: s.faixas, hash: s.hash, json: s.json })) });
    },
    ping(c) { send(c, { t: 'pong' }); },
    snap(c, m, raw) { forward(c, raw, MAX_RELAY); },
    ev(c, m, raw) { forward(c, raw, Infinity, typeof m.to === 'string' && m.to ? m.to : null); },
  };

  wss.on('connection', (ws, req) => {
    const c = { ws, id: String(nextId++), room: null, ip: ipOf(req), ok: false };
    const n = (conns.get(c.ip) || 0) + 1;
    conns.set(c.ip, n);
    ws.on('close', () => { const k = (conns.get(c.ip) || 1) - 1; if (k > 0) conns.set(c.ip, k); else conns.delete(c.ip); });
    if (n > maxConnPerIp) { fail(c, 'muitas-conexoes', 'Muitas conexões deste endereço.'); ws.close(); return; }
    ws.alive = true;
    ws.on('pong', () => { ws.alive = true; });
    ws.on('message', (data, isBinary) => {
      ws.alive = true;
      if (isBinary) return;
      let raw = data.toString(), m; try { m = JSON.parse(raw); } catch (e) { return fail(c, 'json', 'Mensagem inválida.'); }
      const h = m && Object.prototype.hasOwnProperty.call(handlers, m.t) ? handlers[m.t] : null;
      if (!h) return fail(c, 'tipo', 'Mensagem desconhecida.');
      if (!c.ok && m.t !== 'hello') { fail(c, 'versao', 'Esta versão do jogo não combina com o servidor. Atualize o jogo.'); return ws.close(); }
      try { h(c, m, raw); } catch (e) { console.error(e); fail(c, 'erro', 'Erro no servidor.'); }
    });
    ws.on('close', () => leave(c));
    ws.on('error', () => {});
    send(c, { t: 'hello', id: c.id, ver: PROTOCOL });
  });

  // Quem não responde a um ping (nem manda nada) em um ciclo inteiro é derrubado, e sai da sala.
  const beat = setInterval(() => {
    wss.clients.forEach(ws => {
      if (!ws.alive) { ws.terminate(); return; }
      ws.alive = false; ws.ping();
    });
    const now = Date.now();
    creates.forEach((ts, ip) => { if (ts.every(t => now - t >= 60000)) creates.delete(ip); });
  }, PING_MS);

  return new Promise(resolve => http_.listen(port, host, () => resolve({
    port: http_.address().port, rooms,
    close: () => new Promise(done => { clearInterval(beat); wss.clients.forEach(w => w.terminate()); wss.close(() => http_.close(() => banco.fechar().then(done, done))); }),
  })));
}

module.exports = { criarServidor, COLORS, MAX_PLAYERS, PROTOCOL };

if (require.main === module) {
  abrirBanco().then(banco => criarServidor({ port: Number(process.env.PORT) || 8080, trustProxy: process.env.TRUST_PROXY === '1', banco })).then(s => {
    console.log(`Autorama: servidor de salas em ws://localhost:${s.port} (protocolo ${PROTOCOL}; desafios: ${process.env.DATABASE_URL ? 'Postgres' : process.env.DATA_FILE ? 'arquivo ' + process.env.DATA_FILE : 'memória'})`);
    // Fly, Render e Docker param com SIGTERM: fecha as conexões na hora, em vez de esperar o kill depois de 10 s.
    const sair = () => s.close().then(() => process.exit(0));
    process.once('SIGTERM', sair); process.once('SIGINT', sair);
  });
}
