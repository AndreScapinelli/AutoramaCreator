// Desafios semanais sem a Steam (seção 111 do guia): conta anônima, hora oficial, placares de pista com fantasma e o
// geral da semana, calculado aqui a partir dos placares de pista (o jogo não manda o geral).
// HTTP com JSON no mesmo processo do servidor de salas: GET /api/hora; POST /api/conta, /api/nome, /api/volta,
// /api/placar, /api/geral e /api/fantasma. POST /api/google: entrar com o Play Games (seção 113 do guia).
'use strict';
const crypto = require('crypto');

const DIAS = 7, FAIXA = 10_000_000;                 // Desafios.Dias e Faixa: pontos = (7 − pistas) × FAIXA + média em ms
const BOARD = /^desafio-\d{4}W\d{2}-[1-7]-[A-Za-z0-9|_.:-]{1,80}$/;
const MAX_BODY = 256 * 1024;
const MAX_FANTASMA = 160 * 1024;                     // base64 do GZip (uma volta de 40 s fica perto de 30 KB)
const MAX_DETAILS = 64, MAX_MS = 3_600_000;
const CONTAS_IP_HORA = 10;                           // contas novas por endereço por hora
const VOLTA_MS = 1000;                               // um envio por segundo por conta
const NOME_MAX = 20;

const clean = s => String(s == null ? '' : s).replace(/[\u0000-\u001f\u007f]/g, ' ').replace(/\s+/g, ' ').trim().slice(0, NOME_MAX);
const hash = s => crypto.createHash('sha256').update(String(s)).digest('hex');
const novoId = () => BigInt('0x' + crypto.randomBytes(7).toString('hex')).toString();    // 56 bits: cabe no ulong do jogo

// O mesmo cálculo de Desafios.Pontos (arredonda a média para longe do zero: com ms positivos, Math.round).
function pontos(tempos) {
  let n = 0, soma = 0;
  for (const t of tempos) if (t > 0) { n++; soma += t; }
  return n === 0 ? 0 : (DIAS - n) * FAIXA + Math.round(soma / n);
}

// Play Games: troca o código de autorização do jogo (requestServerSideAccess) pelo jogador de verdade, no Google.
// Sem GOOGLE_CLIENT_ID e GOOGLE_CLIENT_SECRET (o cliente "Aplicativo da Web" do Play Console), devolve null.
function googlePadrao(env = process.env) {
  const id = env.GOOGLE_CLIENT_ID, segredo = env.GOOGLE_CLIENT_SECRET;
  if (!id || !segredo) return null;
  return async code => {
    const t = await fetch('https://oauth2.googleapis.com/token', {
      method: 'POST', headers: { 'content-type': 'application/x-www-form-urlencoded' },
      body: new URLSearchParams({ code, client_id: id, client_secret: segredo, grant_type: 'authorization_code', redirect_uri: '' }),
    });
    if (!t.ok) return null;
    const { access_token } = await t.json();
    const p = await fetch('https://games.googleapis.com/games/v1/players/me', { headers: { authorization: 'Bearer ' + access_token } });
    if (!p.ok) return null;
    const j = await p.json();
    return j.playerId ? { id: String(j.playerId), nome: j.displayName || '' } : null;
  };
}

function criarDesafios({ banco, ipOf, agora = () => Date.now(), google = googlePadrao() }) {
  const contasIp = new Map();                        // ip -> horas das contas criadas
  const ultimaVolta = new Map();                     // conta -> hora do último envio

  async function autentica(b) {
    const c = typeof b.id === 'string' && /^\d{1,20}$/.test(b.id) ? await banco.conta(b.id) : null;
    if (!c || typeof b.segredo !== 'string') return null;
    const a = Buffer.from(hash(b.segredo)), e = Buffer.from(c.hash);
    return a.length === e.length && crypto.timingSafeEqual(a, e) ? c : null;
  }

  // Placar ordenado (menor tempo primeiro; empate fica com a conta de menor id), com posição e nome.
  async function ordenado(board) {
    const l = await banco.placar(board);
    l.sort((a, b) => a.score - b.score || (a.conta < b.conta ? -1 : 1));
    l.forEach((x, i) => { x.pos = i + 1; });
    return l;
  }

  async function comNomes(linhas) {
    const nomes = await banco.nomes([...new Set(linhas.map(l => l.conta))]);
    return linhas.map(l => ({ id: l.conta, nome: nomes[l.conta] || '?', pos: l.pos, score: l.score, details: l.details, tempos: l.tempos, fantasma: !!l.temFantasma }));
  }

  // Top `ate` (1 a 50, 10 se não vier) e a minha linha, se estiver fora do top.
  async function topEEu(l, ate, euId) {
    ate = Math.max(1, Math.min(50, ate | 0 || 10));
    const top = l.slice(0, ate), eu = typeof euId === 'string' ? l.find(x => x.conta === euId) : null;
    const com = await comNomes(eu && eu.pos > ate ? [...top, eu] : top);
    return { total: l.length, linhas: com.slice(0, top.length), eu: eu ? com.find(x => x.id === eu.conta) : null };
  }

  const tabela = async (board, ate, eu) => topEEu(await ordenado(board), ate, eu);

  async function tabelaGeral(boards, ate, eu) {
    const porConta = new Map();
    for (let d = 0; d < DIAS; d++) {
      if (!boards[d]) continue;
      for (const v of await banco.placar(boards[d])) {
        if (!porConta.has(v.conta)) porConta.set(v.conta, new Array(DIAS).fill(0));
        porConta.get(v.conta)[d] = v.score;
      }
    }
    const l = [...porConta].map(([conta, tempos]) => ({ conta, tempos, score: pontos(tempos) }));
    l.sort((a, b) => a.score - b.score || (a.conta < b.conta ? -1 : 1));
    l.forEach((x, i) => { x.pos = i + 1; });
    return topEEu(l, ate, eu);
  }

  const rotas = {
    async conta(b, req) {
      const ip = ipOf(req), now = agora();
      const ts = (contasIp.get(ip) || []).filter(t => now - t < 3600_000);
      if (ts.length >= CONTAS_IP_HORA) return [429, { erro: 'muitas-contas' }];
      ts.push(now); contasIp.set(ip, ts);
      const nome = clean(b.nome) || 'Piloto';
      const id = novoId(), segredo = crypto.randomBytes(16).toString('hex');
      await banco.criarConta({ id, hash: hash(segredo), nome });
      return [200, { id, segredo, nome }];
    },
    // Entrar com o Play Games: a conta presa a esse jogador (a mesma em qualquer aparelho), com o nome do Google.
    // Primeira vez com uma conta anônima no aparelho: ela vira a do Google (o progresso fica). Cada entrada troca o segredo.
    async google(b) {
      if (!google) return [503, { erro: 'sem-google' }];
      if (typeof b.code !== 'string' || !b.code || b.code.length > 2048) return [400, { erro: 'code' }];
      const g = await google(b.code);
      if (!g) return [401, { erro: 'google' }];
      const nome = clean(g.nome) || 'Piloto';
      let c = await banco.contaGoogle(g.id);
      if (!c) {
        const anon = await autentica(b);
        if (anon && !anon.google) { c = anon; await banco.ligarGoogle(c.id, g.id); }
        else { c = { id: novoId() }; await banco.criarConta({ id: c.id, hash: '', nome, google: g.id }); }
      }
      const segredo = crypto.randomBytes(16).toString('hex');
      await banco.novoSegredo(c.id, hash(segredo));
      await banco.renomear(c.id, nome);
      return [200, { id: c.id, segredo, nome }];
    },
    async nome(b) {
      const c = await autentica(b); if (!c) return [401, { erro: 'conta' }];
      const nome = clean(b.nome); if (!nome) return [400, { erro: 'nome' }];
      await banco.renomear(c.id, nome);
      return [200, { nome }];
    },
    // Melhor volta numa pista (como o KeepBest da Steam): só grava se for melhor que a de antes, ou igual e sem fantasma
    // antes (o reenvio que só anexa o fantasma).
    async volta(b) {
      const c = await autentica(b); if (!c) return [401, { erro: 'conta' }];
      const now = agora();
      if (now - (ultimaVolta.get(c.id) || 0) < VOLTA_MS) return [429, { erro: 'rapido' }];
      ultimaVolta.set(c.id, now);
      const score = b.score;
      if (typeof b.board !== 'string' || !BOARD.test(b.board)) return [400, { erro: 'board' }];
      if (!Number.isInteger(score) || score <= 0 || score > MAX_MS) return [400, { erro: 'score' }];
      if (!Array.isArray(b.details) || b.details.length > MAX_DETAILS || !b.details.every(Number.isInteger)) return [400, { erro: 'details' }];
      if (b.fantasma != null && (typeof b.fantasma !== 'string' || b.fantasma.length > MAX_FANTASMA)) return [400, { erro: 'fantasma' }];
      const antes = await banco.volta(b.board, c.id);
      const fantasma = b.fantasma ? Buffer.from(b.fantasma, 'base64') : null;
      const mudou = !antes || score < antes.score;
      const anexa = antes && score === antes.score && fantasma && !(await banco.fantasma(b.board, c.id));
      if (mudou || anexa) await banco.gravarVolta({ board: b.board, conta: c.id, score, details: b.details, fantasma });
      const l = await ordenado(b.board);
      const eu = l.find(x => x.conta === c.id);
      return [200, { mudou, pos: eu ? eu.pos : 0, total: l.length }];
    },
    async placar(b) {
      if (typeof b.board !== 'string' || !BOARD.test(b.board)) return [400, { erro: 'board' }];
      return [200, await tabela(b.board, b.ate, b.eu)];
    },
    // Geral da semana: boards são os placares dos 7 dias ('' no dia sem pista), na ordem dos dias.
    async geral(b) {
      if (!Array.isArray(b.boards) || b.boards.length !== DIAS || !b.boards.every(x => x === '' || (typeof x === 'string' && BOARD.test(x)))) return [400, { erro: 'boards' }];
      return [200, await tabelaGeral(b.boards, b.ate, b.eu)];
    },
    async fantasma(b) {
      if (typeof b.board !== 'string' || !BOARD.test(b.board) || typeof b.conta !== 'string') return [400, { erro: 'board' }];
      const f = await banco.fantasma(b.board, b.conta);
      return [200, { fantasma: f ? f.toString('base64') : null }];
    },
  };

  const responder = (res, code, obj) => { res.writeHead(code, { 'content-type': 'application/json' }); res.end(JSON.stringify(obj)); };

  // Devolve true quando a requisição era da API (e já foi respondida).
  function handle(req, res) {
    const url = (req.url || '').split('?')[0];
    if (!url.startsWith('/api/')) return false;
    const nome = url.slice(5);
    if (nome === 'hora' && req.method === 'GET') { responder(res, 200, { agora: agora() }); return true; }
    const rota = req.method === 'POST' && Object.prototype.hasOwnProperty.call(rotas, nome) ? rotas[nome] : null;
    if (!rota) { responder(res, 404, { erro: 'rota' }); return true; }
    const partes = []; let tam = 0, cortou = false;
    req.on('data', d => { tam += d.length; if (tam > MAX_BODY) { cortou = true; req.destroy(); } else partes.push(d); });
    req.on('end', async () => {
      if (cortou) return;
      let b; try { b = JSON.parse(Buffer.concat(partes).toString('utf8') || '{}'); } catch (e) { return responder(res, 400, { erro: 'json' }); }
      if (!b || typeof b !== 'object') return responder(res, 400, { erro: 'json' });
      try { const [code, obj] = await rota(b, req); responder(res, code, obj); }
      catch (e) { console.error(e); responder(res, 500, { erro: 'servidor' }); }
    });
    return true;
  }
  handle.tabela = tabela;               // a página /desafios (site.js) lê os mesmos placares
  handle.tabelaGeral = tabelaGeral;
  return handle;
}

module.exports = { criarDesafios, googlePadrao, pontos, DIAS, FAIXA };
