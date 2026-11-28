// Teste do servidor de salas: node teste.js
'use strict';
const assert = require('assert');
const WebSocket = require('ws');
const { criarServidor, COLORS, MAX_PLAYERS, PROTOCOL } = require('./servidor');

function cliente(port, semHello) {
  const ws = new WebSocket(`ws://127.0.0.1:${port}`);
  const inbox = [], waiters = [];
  ws.on('message', d => {
    const m = JSON.parse(d.toString());
    const i = waiters.findIndex(w => w.pred(m));
    if (i >= 0) waiters.splice(i, 1)[0].res(m); else inbox.push(m);
  });
  const c = {
    ws,
    open: () => new Promise(r => ws.on('open', r)),
    send: m => ws.send(JSON.stringify(m)),
    // espera a próxima mensagem do tipo t (as que já chegaram ficam na fila)
    next: (t, ms = 1500) => new Promise((res, rej) => {
      const pred = m => m.t === t;
      const i = inbox.findIndex(pred);
      if (i >= 0) return res(inbox.splice(i, 1)[0]);
      const w = { pred, res }; waiters.push(w);
      setTimeout(() => { const j = waiters.indexOf(w); if (j >= 0) { waiters.splice(j, 1); rej(new Error('sem mensagem ' + t)); } }, ms);
    }),
    // confere que NÃO chegou mensagem do tipo t
    quiet: async (t, ms = 150) => { await new Promise(r => setTimeout(r, ms)); assert(!inbox.some(m => m.t === t), 'chegou ' + t); },
    drain: () => { inbox.length = 0; },
    close: () => ws.close(),
  };
  return c.open().then(() => { if (semHello !== true) c.send({ t: 'hello', ver: PROTOCOL }); return c.next('hello'); }).then(() => c);
}

const trilha = (n, extra = {}) => ({ name: 'Pista ' + n, laps: 3, hash: 'a34f4cb9', json: '{"nome":"x"}', ...extra });

(async () => {
  const srv = await criarServidor({ port: 0, host: '127.0.0.1' });
  const P = srv.port;
  const ok = n => console.log('ok  ' + n);

  const host = await cliente(P), g1 = await cliente(P), g2 = await cliente(P);

  // criar exige nome
  host.send({ t: 'create', name: '   ', pub: true });
  assert.strictEqual((await host.next('error')).code, 'nome'); ok('criar sem nome é recusado');

  host.send({ t: 'create', name: '  Ana  ', roomName: 'Sala da Ana', pub: true });
  let j = await host.next('joined');
  assert.strictEqual(j.room.players[0].name, 'Ana');
  assert.strictEqual(j.room.host, j.you);
  assert.strictEqual(j.room.players[0].color, COLORS[0]);
  assert(/^[A-Z2-9]{5}$/.test(j.room.code));
  const code = j.room.code;
  ok('criar sala pública: código ' + code);

  // lista pública
  g1.send({ t: 'list' });
  let l = await g1.next('rooms');
  assert.strictEqual(l.rooms.length, 1);
  assert.strictEqual(l.rooms[0].code, code);
  assert.strictEqual(l.rooms[0].host, 'Ana'); ok('sala pública aparece na lista');

  // entrar exige nome e código válido
  g1.send({ t: 'join', name: '', code });
  assert.strictEqual((await g1.next('error')).code, 'nome');
  g1.send({ t: 'join', name: 'Beto', code: 'ZZZZZ' });
  assert.strictEqual((await g1.next('error')).code, 'sem-sala'); ok('entrar sem nome / sala inexistente é recusado');

  g1.send({ t: 'join', name: 'Beto', code: code.toLowerCase() });
  j = await g1.next('joined');
  assert.strictEqual(j.room.players.length, 2);
  assert.strictEqual(j.room.players[1].color, COLORS[1]);
  await host.next('room'); ok('visitante entra pelo código (sem diferenciar maiúsculas)');

  // nome repetido
  g2.send({ t: 'join', name: 'beto', code });
  assert.strictEqual((await g2.next('error')).code, 'nome-usado'); ok('nome repetido na sala é recusado');

  // cor: só da paleta e única
  g1.drain(); host.drain();
  g1.send({ t: 'color', color: '#123456' });
  assert.strictEqual((await g1.next('error')).code, 'cor');
  g1.send({ t: 'color', color: COLORS[0] });
  assert.strictEqual((await g1.next('error')).code, 'cor-usada');
  g1.send({ t: 'color', color: COLORS[5].toLowerCase() });
  let r = await host.next('room');
  assert.strictEqual(r.room.players[1].color, COLORS[5]); ok('visitante escolhe a cor (única, da paleta)');

  // chat chega para todos, com nome e cor
  host.drain(); g1.drain();
  g1.send({ t: 'chat', text: '  oi   pessoal  ' });
  let a = await host.next('chat'), b = await g1.next('chat');
  assert.strictEqual(a.text, 'oi pessoal'); assert.strictEqual(a.name, 'Beto'); assert.strictEqual(a.color, COLORS[5]);
  assert.deepStrictEqual(a, b); ok('chat chega para todos');
  g1.send({ t: 'chat', text: '   ' }); await host.quiet('chat'); ok('chat vazio é ignorado');

  // limite de ritmo
  for (let i = 0; i < 6; i++) g1.send({ t: 'chat', text: 'spam ' + i });
  assert.strictEqual((await g1.next('error')).code, 'rapido'); ok('chat limita o ritmo');
  await new Promise(r => setTimeout(r, 100)); g1.drain();

  // pistas: só o host
  g1.send({ t: 'stages', stages: [trilha(1)] });
  assert.strictEqual((await g1.next('error')).code, 'host'); ok('visitante não escolhe pistas');
  host.drain(); g1.drain();
  host.send({ t: 'stages', stages: [trilha(1), trilha(2, { laps: 5 })] });
  r = await g1.next('room');
  assert.deepStrictEqual(r.room.stages.map(s => [s.name, s.laps]), [['Pista 1', 3], ['Pista 2', 5]]);
  assert(!('json' in r.room.stages[0])); ok('host escolhe pistas; o JSON não vai no resumo');
  host.send({ t: 'stages', stages: [trilha(1, { secs: 90, tempo: true, faixas: 4 }), trilha(2, { laps: 5 })] });
  r = await g1.next('room');
  assert.deepStrictEqual(r.room.stages.map(s => [s.secs, s.tempo, s.faixas]), [[90, true, 4], [120, false, 2]]);
  host.send({ t: 'stages', stages: [trilha(1, { faixas: 6 }), trilha(2, { faixas: 5 }), trilha(3, { faixas: 8 })] });
  r = await g1.next('room');
  assert.deepStrictEqual(r.room.stages.map(s => s.faixas), [6, 2, 8]); ok('tipos 6 e 8 chegam aos visitantes; tipo desconhecido (5) vira 2');
  host.send({ t: 'stages', stages: [trilha(1, { secs: 90, tempo: true, faixas: 4 }), trilha(2, { laps: 5 })] }); await g1.next('room');
  ok('duração, formato e tipo de pista chegam aos visitantes (sem o campo: 120 s, por voltas, 2 carros)');
  host.send({ t: 'stages', stages: [trilha(1, { secs: 30 })] });
  assert.strictEqual((await host.next('error')).code, 'etapas'); ok('duração fora de 1 a 10 min é recusada');
  host.send({ t: 'stages', stages: [trilha(1), trilha(2, { laps: 5 })] }); await g1.next('room');
  host.send({ t: 'stages', stages: [trilha(1, { hash: 'xyz' })] });
  assert.strictEqual((await host.next('error')).code, 'etapas');
  host.send({ t: 'stages', stages: [trilha(1, { json: 'x'.repeat(200 * 1024) })] });
  assert.strictEqual((await host.next('error')).code, 'etapas');
  host.send({ t: 'stages', stages: Array.from({ length: 13 }, (_, i) => trilha(i)) });
  assert.strictEqual((await host.next('error')).code, 'etapas'); ok('pistas inválidas são recusadas');

  // desenho das etapas: o visitante pede, o servidor responde com o JSON (um pedido por segundo; o host não pede)
  host.drain(); g1.drain();
  g1.send({ t: 'pistas' });
  const pz = await g1.next('pistas');
  assert.deepStrictEqual(pz.stages.map(s => [s.name, s.hash, typeof s.json]), [['Pista 1', trilha(1).hash, 'string'], ['Pista 2', trilha(2).hash, 'string']]);
  ok('o visitante recebe o desenho das etapas');
  g1.send({ t: 'pistas' }); await g1.quiet('pistas'); ok('pedido do desenho limita o ritmo (um por segundo)');
  host.send({ t: 'pistas' }); await host.quiet('pistas'); ok('o host não pede o desenho');

  // sugestão de pista: visitante → host
  host.drain(); g1.drain();
  const sug = (extra = {}) => ({ t: 'suggest', track: '  Minha   pista ', hash: 'a34f4cb9', faixas: 4, json: '{"nome":"x"}', ...extra });
  g1.send(sug());
  const sg = await host.next('suggested');
  assert.deepStrictEqual([sg.name, sg.track, sg.hash, sg.faixas, sg.json, /^\d+$/.test(sg.from)], ['Beto', 'Minha pista', 'a34f4cb9', 4, '{"nome":"x"}', true]);
  ok('a sugestão do visitante chega ao host, com quem mandou e o nome limpo');
  await g1.quiet('suggested'); ok('a sugestão não volta para o próprio visitante');
  host.send(sug()); await host.quiet('suggested'); ok('o host não sugere para si mesmo');
  g1.send(sug({ hash: 'xyz' }));
  assert.strictEqual((await g1.next('error')).code, 'sugestao'); ok('sugestão com identidade inválida é recusada');
  g1.send(sug({ json: 'x'.repeat(200 * 1024) }));
  assert.strictEqual((await g1.next('error')).code, 'sugestao'); ok('sugestão grande demais é recusada');
  g1.send(sug({ faixas: 7 })); assert.strictEqual((await host.next('suggested')).faixas, 2); ok('tipo de pista desconhecido vira 2 carros');
  g1.send(sug({ faixas: 6 })); assert.strictEqual((await host.next('suggested')).faixas, 6); ok('pista de 6 carros chega como 6');
  g1.send(sug());      // a 4ª no mesmo minuto (1ª, tipo 7, tipo 6)
  assert.strictEqual((await g1.next('error')).code, 'rapido'); ok('sugestões limitam o ritmo (3 por minuto)');
  host.drain(); g1.drain();

  // visibilidade
  host.send({ t: 'visibility', pub: false }); await host.next('room');
  g2.send({ t: 'list' });
  assert.strictEqual((await g2.next('rooms')).rooms.length, 0); ok('sala privada some da lista');
  g2.send({ t: 'join', name: 'Caio', code });
  await g2.next('joined'); ok('sala privada entra por código');

  // sala cheia
  const extras = [];
  for (let i = 0; i < MAX_PLAYERS - 3; i++) {
    const x = await cliente(P); x.send({ t: 'join', name: 'P' + i, code }); await x.next('joined'); extras.push(x);
  }
  const lotado = await cliente(P); lotado.send({ t: 'join', name: 'Extra', code });
  assert.strictEqual((await lotado.next('error')).code, 'cheia'); ok('sala cheia recusa');

  // host sai: o próximo vira host
  g1.drain(); host.send({ t: 'leave' }); await host.next('left');
  r = await g1.next('room');
  assert.strictEqual(r.room.host, r.room.players[0].id); assert.strictEqual(r.room.players[0].name, 'Beto');
  assert.strictEqual(r.room.players.length, MAX_PLAYERS - 1); ok('host sai e a sala passa para o próximo');

  // todos saem: sala some
  for (const c of [g1, g2, ...extras, lotado]) c.close();
  await new Promise(r => setTimeout(r, 200));
  assert.strictEqual(srv.rooms.size, 0); ok('sala vazia é apagada');

  // mensagens estranhas não derrubam o servidor
  const x = await cliente(P);
  x.ws.send('isso não é json'); assert.strictEqual((await x.next('error')).code, 'json');
  x.send({ t: '__proto__' }); assert.strictEqual((await x.next('error')).code, 'tipo');
  x.send({ t: 'chat', text: 'oi' }); await x.quiet('chat');
  x.send({ t: 'stages', stages: 1 }); await x.quiet('error'); ok('mensagens estranhas são toleradas');

  // ---------- corrida: pronto, largar, relay ----------
  const H = await cliente(P), A = await cliente(P), B = await cliente(P);
  H.send({ t: 'create', name: 'Hugo', pub: false, uid: 'uid-do-hugo-123' }); const jH = await H.next('joined'), room2 = jH.room.code, idH = jH.you;
  H.send({ t: 'start', vmax: 14, ramp: .5, grip: 29, collide: true });
  assert.strictEqual((await H.next('error')).code, 'poucos'); ok('começar sozinho é recusado');
  A.send({ t: 'join', name: 'Ana', code: room2, uid: 'uid-do-hugo-123' }); const idA = (await A.next('joined')).you;
  B.send({ t: 'join', name: 'Beto', code: room2, uid: '<b>x</b>' }); const idB = (await B.next('joined')).you;
  H.send({ t: 'start', vmax: 14, ramp: .5, grip: 29, collide: true });
  assert.strictEqual((await H.next('error')).code, 'sem-etapas'); ok('começar sem pistas é recusado');
  H.send({ t: 'stages', stages: [trilha(1), trilha(2)] }); await H.next('room');
  H.send({ t: 'start', vmax: 14, ramp: .5, grip: 29, collide: true });
  let e = await H.next('error'); assert.strictEqual(e.code, 'nao-prontos'); assert(/Ana/.test(e.text) && /Beto/.test(e.text)); ok('começar sem todos prontos é recusado');
  A.send({ t: 'ready', ready: true }); B.send({ t: 'ready', ready: true });
  await new Promise(r => setTimeout(r, 150)); H.drain();
  H.send({ t: 'ready', ready: false }); await H.quiet('room');   // o host não alterna: está sempre pronto
  H.send({ t: 'stages', stages: [trilha(1), trilha(2), trilha(3)] });
  r = await H.next('room');
  assert.deepStrictEqual(r.room.players.map(p => p.ready), [true, false, false]); ok('mexer nas pistas zera o "pronto" dos visitantes (host sempre pronto)');
  A.send({ t: 'ready', ready: true }); B.send({ t: 'ready', ready: true });
  await new Promise(r => setTimeout(r, 150)); A.drain(); B.drain(); H.drain();
  A.send({ t: 'start', vmax: 14, ramp: .5, grip: 29, collide: true });
  assert.strictEqual((await A.next('error')).code, 'host'); ok('visitante não começa');
  H.send({ t: 'start', vmax: 99, ramp: .5, grip: 29, collide: true });
  assert.strictEqual((await H.next('error')).code, 'regras'); ok('regras fora dos limites são recusadas');
  H.send({ t: 'start', name: '  Copa  Teste ', vmax: 14, ramp: .5, grip: 29, collide: true });
  const st = [await H.next('started'), await A.next('started'), await B.next('started')];
  assert.deepStrictEqual(st[1], st[2]);
  assert.strictEqual(st[1].title, 'Copa Teste'); assert.deepStrictEqual(st[1].pilots.map(p => p.name), ['Hugo', 'Ana', 'Beto']);
  assert.strictEqual(st[1].stages.length, 3); assert.strictEqual(st[1].stages[0].json, '{"nome":"x"}'); assert.strictEqual(st[1].rules.vmax, 14);
  ok('todos prontos: o host começa e todos recebem pilotos, regras e o JSON das pistas');
  assert.deepStrictEqual(st[1].pilots.map(p => p.uid), ['uid-do-hugo-123', '', '']);
  ok('o id fixo do jogador vai em started; repetido na sala ou inválido fica vazio');

  const C = await cliente(P); C.send({ t: 'join', name: 'Caio', code: room2 });
  const jC = await C.next('joined'), idC = jC.you;
  assert.strictEqual(jC.room.state, 'racing'); ok('com o campeonato andando dá para entrar e assistir');
  A.drain(); A.send({ t: 'color', color: COLORS[7] });
  assert.strictEqual((await A.next('error')).code, 'andamento'); ok('com o campeonato andando ninguém troca de cor');

  // sync: o visitante pede o campeonato; o host responde só para ele (ev com "to"), mesmo grande
  H.drain(); A.drain(); B.drain(); C.drain();
  C.send({ t: 'sync' }); assert.strictEqual((await H.next('sync')).from, idC);
  C.send({ t: 'sync' }); await H.quiet('sync'); ok('o pedido de sync vai ao host, com quem pediu, no máximo um por segundo');
  H.send({ t: 'sync' }); await H.quiet('sync');
  H.ws.send(JSON.stringify({ t: 'ev', k: 'sync', to: idC, pad: 'x'.repeat(50000) }));
  assert.strictEqual((await C.next('ev')).pad.length, 50000); await A.quiet('ev'); await B.quiet('ev'); ok('a resposta do sync vai só para quem pediu, sem o limite do snapshot');

  // entradas: visitante → só o host (com o id de quem mandou)
  H.drain(); A.drain(); B.drain();
  A.send({ t: 'in', held: true, re: 2 });
  const inp = await H.next('in');
  assert.deepStrictEqual([inp.from, inp.held, inp.re], [idA, true, 2]); await B.quiet('in'); await A.quiet('in'); ok('entrada do visitante vai só para o host');
  assert.strictEqual(inp.gp, 100); ok('sem nível do acelerador (cliente antigo) vale 100%');
  A.send({ t: 'in', held: true, re: 2, ts: 123456 }); assert.strictEqual((await H.next('in')).ts, 123456);
  A.send({ t: 'in', held: true, re: 2, ts: 'x' }); assert.strictEqual((await H.next('in')).ts, 0); ok('o relógio do visitante (ts) chega ao host');
  A.send({ t: 'in', held: false, re: 2, car: 41, cs: 1 }); { const m = await H.next('in'); assert.strictEqual(m.car, 41); assert.strictEqual(m.cs, 1); }
  A.send({ t: 'in', held: false, re: 2, car: 9999, cs: -3 }); { const m = await H.next('in'); assert.strictEqual(m.car, 1944); assert.strictEqual(m.cs, 0); }
  A.send({ t: 'in', held: true, re: 2 }); assert.strictEqual((await H.next('in')).car, 0); ok('a escolha do carro (car, cs) chega ao host, presa nos limites');
  A.send({ t: 'in', held: true, re: 2, pz: 3 }); assert.strictEqual((await H.next('in')).pz, 3);
  A.send({ t: 'in', held: true, re: 2, pz: 'x' }); assert.strictEqual((await H.next('in')).pz, 0); ok('o contador da pausa (pz) chega ao host');
  A.send({ t: 'in', held: true, gp: 55, re: 2 });
  assert.strictEqual((await H.next('in')).gp, 55);
  A.send({ t: 'in', held: true, gp: 900, re: 2 });
  assert.strictEqual((await H.next('in')).gp, 100); ok('nível do acelerador (gp) chega ao host, limitado a 1–100');
  H.send({ t: 'in', held: true }); await A.quiet('in'); ok('entrada do host não é repassada');
  for (let i = 0; i < 150; i++) A.send({ t: 'in', held: i % 2 === 0, re: 0 });
  await new Promise(r => setTimeout(r, 300));
  let n = 0; for (;;) { try { await H.next('in', 50); n++; } catch (e) { break; } }
  assert(n <= 121, 'entradas passaram do limite: ' + n); ok('entradas são limitadas por segundo (' + n + ')');

  // snapshots e eventos: só do host, para todos os outros
  H.drain(); A.drain(); B.drain();
  const snap = JSON.stringify({ t: 'snap', snap: { hi: 0, ph: 2, t: 1.5, cars: [{ s: 3 }, { s: 4 }] } });
  H.ws.send(snap);
  const s1 = await A.next('snap'), s2 = await B.next('snap'); assert.deepStrictEqual(s1, s2); assert.strictEqual(s1.snap.cars[1].s, 4); await H.quiet('snap');
  H.ws.send(JSON.stringify({ t: 'ev', k: 'res', hi: 0 })); assert.strictEqual((await A.next('ev')).k, 'res');
  A.ws.send(snap); B.ws.send(JSON.stringify({ t: 'ev', k: 'res' })); await H.quiet('snap'); await H.quiet('ev'); await B.quiet('snap');
  ok('snapshot e evento só valem se vierem do host');
  H.ws.send(JSON.stringify({ t: 'snap', pad: 'x'.repeat(20000) })); await A.quiet('snap'); ok('snapshot grande demais é descartado');

  // fim: só o host
  A.send({ t: 'end' }); assert.strictEqual((await A.next('error')).code, 'host');
  H.drain(); A.drain(); B.drain();
  H.send({ t: 'end', text: 'Fim de papo' });
  const l1 = await A.next('lobby'); await B.next('lobby'); await H.next('lobby');
  assert.strictEqual(l1.text, 'Fim de papo');
  r = await A.next('room'); assert.strictEqual(r.room.state, 'lobby'); assert.deepStrictEqual(r.room.players.map(p => p.ready), [true, false, false, false]);
  ok('o host encerra: todos voltam ao lobby (o espectador também) e o "pronto" zera');

  // host sai no meio da corrida: o próximo assume e o campeonato segue
  C.close(); await new Promise(r => setTimeout(r, 100));
  A.send({ t: 'ready', ready: true }); B.send({ t: 'ready', ready: true });
  await new Promise(r => setTimeout(r, 150));
  H.send({ t: 'start', vmax: 14, ramp: .5, grip: 29, collide: true }); await A.next('started');
  A.drain(); B.drain();
  H.send({ t: 'leave' });
  r = await A.next('room'); assert.strictEqual(r.room.host, idA); assert.strictEqual(r.room.state, 'racing'); await A.quiet('lobby');
  ok('host que sai no meio passa a corrida ao próximo, sem encerrar');
  A.ws.send(JSON.stringify({ t: 'snap', snap: { hi: 0 } })); await B.next('snap'); ok('o novo host manda os snapshots');

  // quem cai volta ao mesmo lugar (mesmo uid: mesmo id e cor)
  const H2 = await cliente(P); H2.send({ t: 'join', name: 'Hugo', code: room2, uid: 'uid-do-hugo-123' });
  const jH2 = await H2.next('joined'); assert.strictEqual(jH2.you, idH); assert.strictEqual(jH2.room.players.find(p => p.id === idH).color, COLORS[0]);
  ok('piloto que volta no meio do campeonato recebe o id e a cor de antes');
  const H3 = await cliente(P); H3.send({ t: 'join', name: 'Hugo', code: room2, uid: 'uid-do-hugo-123' });
  assert.strictEqual((await H3.next('joined')).you, idH);
  await new Promise(r => setTimeout(r, 100)); assert.strictEqual(H2.ws.readyState, WebSocket.CLOSED);
  assert.strictEqual(srv.rooms.get(room2).players.filter(p => p.uid === 'uid-do-hugo-123').length, 1); ok('a conexão velha do mesmo jogador sai quando ele volta');
  A.send({ t: 'end' }); await A.next('lobby'); H3.close();
  await new Promise(r => setTimeout(r, 100));
  assert.strictEqual(srv.rooms.get(room2).seats, null); ok('fim do campeonato esquece os lugares');
  // visitante sai no meio: o campeonato segue
  B.send({ t: 'ready', ready: true }); await new Promise(r => setTimeout(r, 100));
  A.send({ t: 'start', vmax: 14, ramp: .5, grip: 29, collide: true }); await B.next('started');
  await new Promise(r => setTimeout(r, 150)); A.drain(); B.drain();
  B.send({ t: 'leave' }); r = await A.next('room'); assert.strictEqual(r.room.state, 'racing'); assert.strictEqual(r.room.players.length, 1); ok('visitante que sai no meio não derruba o campeonato');
  for (const c of [H, A, B, C]) c.close();

  // ---------- segundo jogador no mesmo computador ----------
  {
    const H2 = await cliente(P), A2 = await cliente(P);
    const until = async (c, f) => { for (;;) { const m = await c.next('room'); if (f(m.room)) return m; } };
    H2.send({ t: 'create', name: 'Hugo', pub: false, uid: 'uid-hugo-0001' }); const jh = await H2.next('joined');
    A2.send({ t: 'join', name: 'Ana', code: jh.room.code, uid: 'uid-ana-00001' }); const ja = await A2.next('joined');
    H2.drain(); A2.drain();
    A2.send({ t: 'guest', on: true });
    let r = await until(H2, x => x.players.length === 3);
    assert.deepStrictEqual(r.room.players.map(p => p.name), ['Hugo', 'Ana', 'Ana 2']);
    const g = r.room.players[2];
    assert.strictEqual(g.id, ja.you + '#2'); assert.strictEqual(g.uid, 'uid-ana-00001:2'); assert.strictEqual(g.ready, false);
    assert.notStrictEqual(g.color, r.room.players[1].color); ok('segundo jogador entra com o nome + " 2", id "#2" e cor própria');
    A2.send({ t: 'color', color: r.room.players[0].color, g: true }); assert.strictEqual((await A2.next('error')).code, 'cor-usada');
    A2.send({ t: 'color', color: COLORS[5], g: true }); r = await until(H2, x => x.players[2].color === COLORS[5]);
    assert.strictEqual(r.room.players[2].color, COLORS[5]); assert.notStrictEqual(r.room.players[1].color, COLORS[5]); ok('cor do segundo jogador');
    H2.send({ t: 'guest', on: true }); r = await until(A2, x => x.players.length === 4);
    assert.deepStrictEqual(r.room.players.map(p => p.name), ['Hugo', 'Hugo 2', 'Ana', 'Ana 2']); assert.strictEqual(r.room.players[1].ready, true); ok('o do host já fica pronto');
    H2.send({ t: 'stages', stages: [trilha(1)] }); await H2.next('room');
    A2.send({ t: 'ready', ready: true }); r = await until(H2, x => x.players[2].ready); assert.strictEqual(r.room.players[3].ready, true); ok('fica pronto junto com o dono');
    H2.drain(); A2.drain();
    H2.send({ t: 'start', vmax: 12, ramp: 0.6, grip: 30 });
    const st = await A2.next('started'); assert.strictEqual(st.pilots.length, 4); ok('larga com 4 pilotos de 2 computadores');
    A2.send({ t: 'in', held: true, g: true }); assert.strictEqual((await H2.next('in')).from, ja.you + '#2');
    A2.send({ t: 'in', held: true }); assert.strictEqual((await H2.next('in')).from, ja.you); ok('o botão do segundo jogador chega com o id dele');
    A2.send({ t: 'guest', on: false }); assert.strictEqual((await A2.next('error')).code, 'andamento'); ok('não tira o segundo jogador no meio');
    // queda: volta com o mesmo uid, e o segundo jogador volta junto
    A2.ws.terminate(); await H2.next('room');
    const A3 = await cliente(P);
    A3.send({ t: 'join', name: 'Ana', code: jh.room.code, uid: 'uid-ana-00001' }); const jb = await A3.next('joined');
    assert.strictEqual(jb.you, ja.you); assert(jb.room.players.some(p => p.id === ja.you + '#2' && p.color === COLORS[5])); ok('voltando de uma queda, o segundo jogador volta junto');
    H2.send({ t: 'end' }); await A3.next('lobby');
    A3.send({ t: 'guest', on: false }); r = await until(H2, x => x.players.length === 3);
    assert.deepStrictEqual(r.room.players.map(p => p.name), ['Hugo', 'Hugo 2', 'Ana']); ok('tirar o segundo jogador');
    H2.close(); A3.close();
  }

  // ---------- partida rápida (fila e sorteio) ----------
  {
    const mms = await criarServidor({ port: 0, host: '127.0.0.1' });
    const Q = [await cliente(mms.port), await cliente(mms.port), await cliente(mms.port), await cliente(mms.port), await cliente(mms.port)];
    const pj = (f, n) => JSON.stringify({ nome: n, faixas: f });
    Q[0].send({ t: 'mm', on: true, faixas: 3, name: 'A', hash: 'a34f4cb9', json: pj(4, 'x') });
    assert.strictEqual((await Q[0].next('error')).code, 'mm'); ok('fila: tamanho inválido é recusado');
    Q[0].send({ t: 'mm', on: true, faixas: 4, name: 'A', hash: 'a34f4cb9', json: pj(2, 'x') });
    assert.strictEqual((await Q[0].next('error')).code, 'mm'); ok('fila: pista de outro tamanho é recusada');
    for (let i = 0; i < 3; i++) Q[i].send({ t: 'mm', on: true, faixas: 4, name: 'P' + i, uid: 'uid-fila-0000' + i, track: 'T' + i, hash: 'a34f4cb' + i, json: pj(4, 'T' + i) });
    let st; do st = await Q[0].next('mm'); while (st.n < 3);
    assert.deepStrictEqual(st.tracks, ['T0', 'T1', 'T2']); assert.strictEqual(st.need, 4); ok('fila: 3 de 4, com as pistas na disputa');
    Q[3].send({ t: 'list' }); assert.deepStrictEqual((await Q[3].next('rooms')).mmq, [0, 3, 0, 0]); ok('a lista de salas leva quantos estão em cada fila');
    Q[2].send({ t: 'mm', on: false }); do st = await Q[0].next('mm'); while (st.n !== 2); ok('sair da fila');
    Q[2].send({ t: 'mm', on: true, faixas: 4, name: 'P2', track: 'T2', hash: 'a34f4cb2', json: pj(4, 'T2'), elo: 99999, eloj: 3 });
    Q[3].send({ t: 'mm', on: true, faixas: 4, name: 'p0', track: 'T3', hash: 'a34f4cb3', json: pj(4, 'T3') });
    assert.strictEqual((await Q[3].next('error')).code, 'nome-usado'); ok('fila: nome repetido é recusado');
    Q[4].send({ t: 'mm', on: true, faixas: 2, name: 'Solo', track: 'S', hash: 'a34f4cb4', json: pj(2, 'S') });
    Q[3].send({ t: 'mm', on: true, faixas: 4, name: 'P3', track: 'T3', hash: 'a34f4cb3', json: pj(4, 'T3'), elo: 1234, eloj: 7 });
    const ss = await Promise.all(Q.slice(0, 4).map(c => c.next('started')));
    const s0 = ss[0];
    assert.strictEqual(s0.pilots.length, 4); assert.strictEqual(s0.stages.length, 1);
    assert.strictEqual(s0.stages[0].secs, 240); assert(s0.stages[0].tempo); assert(s0.rules.byTime); assert.strictEqual(s0.stages[0].faixas, 4);
    assert.strictEqual(s0.mm.tracks.length, 4); assert.strictEqual(s0.stages[0].name, s0.mm.tracks[s0.mm.pick].name);
    assert(ss.every(x => x.mm.pick === s0.mm.pick && x.rules.sorteio === s0.rules.sorteio)); ok('fila cheia: sala com 4, por tempo (4:00), pista sorteada ' + s0.stages[0].name);
    const eloOf = n => { const p = s0.pilots.find(x => x.name === n); return [p.elo, p.eloj]; };
    assert.deepStrictEqual(eloOf('P3'), [1234, 7]); assert.deepStrictEqual(eloOf('P2'), [0, 0]); assert.deepStrictEqual(eloOf('P0'), [0, 0]);
    ok('fila cheia: o Elo de cada um vai no started (fora da faixa vira 0)');
    await Q[4].quiet('started'); ok('a fila de 2 não larga com 1 só');
    Q[4].send({ t: 'list' }); assert.deepStrictEqual((await Q[4].next('rooms')).mmq, [1, 0, 0, 0]); ok('quem largou sai da fila');
    Q[4].close(); await new Promise(r => setTimeout(r, 100));
    assert.strictEqual(mms.rooms.size, 1); ok('desconectar tira da fila');
    Q.forEach(c => c.close()); await mms.close();
  }

  // ---------- partida rápida com vários tamanhos (seção 62.2) ----------
  {
    const mms = await criarServidor({ port: 0, host: '127.0.0.1' });
    const [A, B, C] = [await cliente(mms.port), await cliente(mms.port), await cliente(mms.port)];
    const op = (f, n, h) => ({ faixas: f, name: n, hash: h, json: JSON.stringify({ nome: n, faixas: f }) });
    A.send({ t: 'mm', on: true, name: 'A', opts: [op(2, 'A2', 'a0000002'), op(4, 'A4', 'a0000004')] });
    let st; do st = await A.next('mm'); while (!st.sizes || st.sizes.length < 2);
    assert.deepStrictEqual(st.sizes, [2, 4]);
    A.send({ t: 'list' }); assert.deepStrictEqual((await A.next('rooms')).mmq, [1, 1, 0, 0]); ok('fila: um jogador em dois tamanhos ao mesmo tempo');
    A.send({ t: 'mm', on: true, name: 'A', opts: [op(2, 'x', 'a0000002'), op(2, 'y', 'a0000003')] });
    assert.strictEqual((await A.next('error')).code, 'mm'); ok('fila: tamanho repetido é recusado');
    A.send({ t: 'mm', on: true, name: 'A', opts: [op(2, 'A2', 'a0000002'), op(4, 'A4', 'a0000004')] });
    B.send({ t: 'mm', on: true, name: 'B', opts: [op(4, 'B4', 'b0000004')] });
    do st = await B.next('mm'); while (st.n < 2); ok('fila de 4: 2 de 4 com quem marcou 2 e 4');
    C.send({ t: 'mm', on: true, name: 'C', opts: [op(2, 'C2', 'c0000002')] });
    const [sa, sc] = await Promise.all([A.next('started'), C.next('started')]);
    assert.strictEqual(sa.stages[0].faixas, 2); assert.strictEqual(sa.mm.pick, sc.mm.pick);
    assert(['A2', 'C2'].includes(sa.stages[0].name)); ok('a fila de 2 enche e larga com a pista de 2 de quem marcou vários');
    do st = await B.next('mm'); while (st.n !== 1); ok('quem largou sai também das outras filas');
    A.close(); B.close(); C.close(); await mms.close();
  }

  // ---------- versão e limites por endereço ----------
  const v = await cliente(P, true);
  v.send({ t: 'create', name: 'Sem hello', pub: true });
  assert.strictEqual((await v.next('error')).code, 'versao');
  await new Promise(r => setTimeout(r, 100)); assert.strictEqual(v.ws.readyState, WebSocket.CLOSED); ok('mensagem antes do hello derruba a conexão');
  const v2 = await cliente(P, true);
  v2.send({ t: 'hello', ver: PROTOCOL + 1 });
  assert.strictEqual((await v2.next('error')).code, 'versao');
  await new Promise(r => setTimeout(r, 100)); assert.strictEqual(v2.ws.readyState, WebSocket.CLOSED); ok('versão de protocolo diferente é recusada e derrubada');

  const lim = await criarServidor({ port: 0, host: '127.0.0.1', maxConnPerIp: 3, maxCreatesPerMin: 2 });
  const L = [await cliente(lim.port), await cliente(lim.port), await cliente(lim.port)];
  const ex = new WebSocket(`ws://127.0.0.1:${lim.port}`); const got = [];
  ex.on('message', d => got.push(JSON.parse(d.toString())));
  await new Promise(r => ex.on('close', r));
  assert(got.some(m => m.code === 'muitas-conexoes')); ok('o 4º cliente do mesmo endereço é recusado');
  L[0].send({ t: 'create', name: 'A', pub: true }); await L[0].next('joined'); L[0].send({ t: 'leave' }); await L[0].next('left');
  L[0].send({ t: 'create', name: 'A', pub: true }); await L[0].next('joined'); L[0].send({ t: 'leave' }); await L[0].next('left');
  L[1].send({ t: 'create', name: 'B', pub: true });
  assert.strictEqual((await L[1].next('error')).code, 'muitas-salas'); ok('criar salas demais por minuto é recusado');
  L.forEach(c => c.close()); await lim.close();

  x.close(); host.close();

  await srv.close();
  console.log('\ntudo certo');
})().catch(e => { console.error('FALHOU:', e); process.exit(1); });
