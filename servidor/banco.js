// Onde o servidor guarda as contas e os placares dos desafios semanais (seção 111 do guia).
// Com DATABASE_URL, Postgres (o Render grátis apaga o disco a cada reinício); sem ele, memória e, com DATA_FILE, um JSON.
'use strict';
const fs = require('fs');

// Uma volta: { board, conta, score, details: [int], fantasma: Buffer|null }
function memoria(arquivo) {
  const contas = new Map();            // id -> { id, hash, nome }
  const voltas = new Map();            // board -> Map(conta -> volta)
  if (arquivo && fs.existsSync(arquivo)) {
    const d = JSON.parse(fs.readFileSync(arquivo, 'utf8'));
    for (const c of d.contas || []) contas.set(c.id, c);
    for (const v of d.voltas || []) {
      if (!voltas.has(v.board)) voltas.set(v.board, new Map());
      voltas.get(v.board).set(v.conta, { ...v, fantasma: v.fantasma ? Buffer.from(v.fantasma, 'base64') : null });
    }
  }
  let sujo = false;
  const gravar = () => {
    if (!arquivo || !sujo) return;
    sujo = false;
    const vs = [];
    for (const m of voltas.values()) for (const v of m.values()) vs.push({ ...v, fantasma: v.fantasma ? v.fantasma.toString('base64') : null });
    fs.writeFileSync(arquivo, JSON.stringify({ contas: [...contas.values()], voltas: vs }));
  };
  const timer = arquivo ? setInterval(gravar, 5000) : null;
  return {
    async criarConta(c) { contas.set(c.id, { google: null, ...c }); sujo = true; },
    async contaGoogle(g) { for (const c of contas.values()) if (c.google === g) return c; return null; },
    async ligarGoogle(id, g) { const c = contas.get(id); if (c) { c.google = g; sujo = true; } },
    async novoSegredo(id, hash) { const c = contas.get(id); if (c) { c.hash = hash; sujo = true; } },
    async conta(id) { return contas.get(id) || null; },
    async renomear(id, nome) { const c = contas.get(id); if (c) { c.nome = nome; sujo = true; } },
    async nomes(ids) { const r = {}; for (const id of ids) { const c = contas.get(id); if (c) r[id] = c.nome; } return r; },
    async volta(board, conta) { return voltas.get(board)?.get(conta) || null; },
    async gravarVolta(v) { if (!voltas.has(v.board)) voltas.set(v.board, new Map()); voltas.get(v.board).set(v.conta, { ...v }); sujo = true; },
    async placar(board) { return [...(voltas.get(board)?.values() || [])].map(v => ({ conta: v.conta, score: v.score, details: v.details, temFantasma: !!v.fantasma })); },
    async fantasma(board, conta) { return voltas.get(board)?.get(conta)?.fantasma || null; },
    async fechar() { if (timer) clearInterval(timer); sujo = true; gravar(); },
  };
}

async function postgres(url) {
  const { Pool } = require('pg');
  const pool = new Pool({ connectionString: url, ssl: /localhost|127\.0\.0\.1/.test(url) ? false : { rejectUnauthorized: false }, max: 5 });
  await pool.query(`
    create table if not exists contas (id text primary key, hash text not null, nome text not null, criado timestamptz not null default now());
    create table if not exists voltas (board text not null, conta text not null, score integer not null, details jsonb not null,
      fantasma bytea, quando timestamptz not null default now(), primary key (board, conta));
    alter table contas add column if not exists google text;
    create unique index if not exists contas_google on contas (google);
    create index if not exists voltas_board_score on voltas (board, score);`);
  const q = (s, p) => pool.query(s, p).then(r => r.rows);
  return {
    async criarConta(c) { await q('insert into contas (id, hash, nome, google) values ($1, $2, $3, $4)', [c.id, c.hash, c.nome, c.google || null]); },
    async conta(id) { return (await q('select id, hash, nome, google from contas where id = $1', [id]))[0] || null; },
    async contaGoogle(g) { return (await q('select id, hash, nome, google from contas where google = $1', [g]))[0] || null; },
    async ligarGoogle(id, g) { await q('update contas set google = $2 where id = $1', [id, g]); },
    async novoSegredo(id, hash) { await q('update contas set hash = $2 where id = $1', [id, hash]); },
    async renomear(id, nome) { await q('update contas set nome = $2 where id = $1', [id, nome]); },
    async nomes(ids) { const r = {}; if (ids.length) for (const x of await q('select id, nome from contas where id = any($1)', [ids])) r[x.id] = x.nome; return r; },
    async volta(board, conta) { return (await q('select board, conta, score, details from voltas where board = $1 and conta = $2', [board, conta]))[0] || null; },
    async gravarVolta(v) {
      await q(`insert into voltas (board, conta, score, details, fantasma, quando) values ($1, $2, $3, $4, $5, now())
               on conflict (board, conta) do update set score = $3, details = $4, fantasma = $5, quando = now()`,
        [v.board, v.conta, v.score, JSON.stringify(v.details), v.fantasma]);
    },
    async placar(board) {
      return (await q('select conta, score, details, fantasma is not null as "temFantasma" from voltas where board = $1', [board]));
    },
    async fantasma(board, conta) { return (await q('select fantasma from voltas where board = $1 and conta = $2', [board, conta]))[0]?.fantasma || null; },
    async fechar() { await pool.end(); },
  };
}

async function abrirBanco(env = process.env) {
  if (env.DATABASE_URL) return postgres(env.DATABASE_URL);
  return memoria(env.DATA_FILE || null);
}

module.exports = { abrirBanco, memoria };
