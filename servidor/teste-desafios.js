// Teste dos desafios sem Steam (desafios.js + banco.js): node teste-desafios.js
'use strict';
const assert = require('assert');
const fs = require('fs');
const os = require('os');
const path = require('path');
const { criarServidor } = require('./servidor');
const { memoria } = require('./banco');
const { pontos } = require('./desafios');

const W = '2026W49';
const B = d => `desafio-${W}-${d}-ae13fea6`;
const BOARDS = [B(1), B(2), B(3), '', B(5), '', ''];

(async () => {
  const ok = n => console.log('ok  ' + n);
  let relogio = 1_800_000_000_000;
  const arquivo = path.join(os.tmpdir(), `autorama-desafios-${process.pid}.json`);
  let srv = await criarServidor({ port: 0, host: '127.0.0.1', banco: memoria(arquivo), agora: () => relogio });
  const url = () => `http://127.0.0.1:${srv.port}/api/`;
  const post = async (r, b) => { const x = await fetch(url() + r, { method: 'POST', body: JSON.stringify(b) }); return [x.status, await x.json()]; };
  const volta = (c, board, score, extra = {}) => { relogio += 2000; return post('volta', { id: c.id, segredo: c.segredo, board, score, details: [1, 0, 0, 0, 0, 0, 1, 123], ...extra }); };

  // hora
  const h = await (await fetch(url() + 'hora')).json();
  assert.strictEqual(h.agora, relogio); ok('hora do servidor');

  // contas
  const [s1, ana] = await post('conta', { nome: '  Ana\u0001  ' });
  assert.strictEqual(s1, 200); assert.strictEqual(ana.nome, 'Ana'); assert(/^\d+$/.test(ana.id) && BigInt(ana.id) < 2n ** 56n);
  const [, bia] = await post('conta', { nome: 'Bia' });
  const [, cai] = await post('conta', {});
  assert.strictEqual(cai.nome, 'Piloto'); ok('conta anônima com nome limpo e id de 56 bits');

  // envio: segredo errado, board inválido, tempo inválido
  assert.strictEqual((await volta({ id: ana.id, segredo: 'x' }, B(1), 5000))[0], 401);
  assert.strictEqual((await volta(ana, 'outro-placar', 5000))[0], 400);
  assert.strictEqual((await volta(ana, B(1), -3))[0], 400);
  assert.strictEqual((await volta(ana, B(1), 5000, { details: ['a'] }))[0], 400);
  ok('envio recusa segredo errado, placar, tempo e detalhes inválidos');

  // melhor volta (KeepBest) e posição
  let [st, r] = await volta(ana, B(1), 5400, { fantasma: Buffer.from('fita-ana').toString('base64') });
  assert.strictEqual(st, 200); assert(r.mudou); assert.strictEqual(r.pos, 1);
  [, r] = await volta(bia, B(1), 5100); assert(r.mudou); assert.strictEqual(r.pos, 1); assert.strictEqual(r.total, 2);
  [, r] = await volta(ana, B(1), 5600); assert(!r.mudou); assert.strictEqual(r.pos, 2);
  [, r] = await volta(ana, B(1), 5000, { fantasma: Buffer.from('fita-nova').toString('base64') }); assert(r.mudou); assert.strictEqual(r.pos, 1);
  ok('vale a melhor volta e a posição sobe');

  // reenvio do mesmo tempo só anexa o fantasma que faltava
  [, r] = await volta(bia, B(1), 5100, { fantasma: Buffer.from('fita-bia').toString('base64') });
  assert(!r.mudou);
  let [, f] = await post('fantasma', { board: B(1), conta: bia.id });
  assert.strictEqual(Buffer.from(f.fantasma, 'base64').toString(), 'fita-bia'); ok('reenvio igual anexa o fantasma');

  // ritmo
  assert.strictEqual((await post('volta', { id: cai.id, segredo: cai.segredo, board: B(1), score: 7000, details: [] }))[0], 200);
  assert.strictEqual((await post('volta', { id: cai.id, segredo: cai.segredo, board: B(1), score: 6900, details: [] }))[0], 429);
  ok('um envio por segundo por conta');

  // placar com nomes, top e a minha linha fora do top
  let [, p] = await post('placar', { board: B(1), ate: 2, eu: cai.id });
  assert.strictEqual(p.total, 3);
  assert.deepStrictEqual(p.linhas.map(x => [x.nome, x.pos, x.score]), [['Ana', 1, 5000], ['Bia', 2, 5100]]);
  assert.strictEqual(p.eu.nome, 'Piloto'); assert.strictEqual(p.eu.pos, 3);
  assert.strictEqual(p.linhas[0].fantasma, true); assert.deepStrictEqual(p.linhas[0].details, [1, 0, 0, 0, 0, 0, 1, 123]);
  ok('placar com top, nomes, detalhes e a minha linha');

  // geral calculado no servidor
  await volta(ana, B(2), 6000); await volta(ana, B(5), 7000);
  await volta(bia, B(2), 5900);
  [, p] = await post('geral', { boards: BOARDS, eu: bia.id });
  assert.strictEqual(p.total, 3);
  const ga = p.linhas.find(x => x.id === ana.id), gb = p.linhas.find(x => x.id === bia.id);
  assert.deepStrictEqual(ga.tempos, [5000, 6000, 0, 0, 7000, 0, 0]);
  assert.strictEqual(ga.score, 4 * 10_000_000 + 6000);
  assert.strictEqual(gb.score, pontos([5100, 5900, 0, 0, 0, 0, 0]));
  assert.strictEqual(p.linhas[0].id, ana.id, 'mais pistas fica na frente');
  assert.strictEqual(p.eu.id, bia.id);
  assert.strictEqual(pontos([5001, 5002, 0, 0, 0, 0, 0]), 5 * 10_000_000 + 5002, 'média arredonda para cima no meio');
  assert.strictEqual((await post('geral', { boards: [B(1)] }))[0], 400);
  ok('geral: média das pistas, quem correu mais na frente');

  // renomear
  assert.strictEqual((await post('nome', { id: bia.id, segredo: bia.segredo, nome: 'Beatriz' }))[0], 200);
  [, p] = await post('placar', { board: B(1) });
  assert.strictEqual(p.linhas[1].nome, 'Beatriz'); ok('troca de nome');

  // limite de contas por endereço
  let recusou = false;
  for (let i = 0; i < 12; i++) if ((await post('conta', { nome: 'x' + i }))[0] === 429) recusou = true;
  assert(recusou); ok('contas novas por hora limitadas por endereço');

  // o arquivo guarda tudo para o próximo início
  await srv.close();
  srv = await criarServidor({ port: 0, host: '127.0.0.1', banco: memoria(arquivo), agora: () => relogio });
  [, p] = await post('placar', { board: B(1) });
  assert.strictEqual(p.total, 3);
  [, f] = await post('fantasma', { board: B(1), conta: ana.id });
  assert.strictEqual(Buffer.from(f.fantasma, 'base64').toString(), 'fita-nova');
  ok('DATA_FILE guarda contas, voltas e fantasmas');
  await srv.close();
  fs.unlinkSync(arquivo);
  console.log('\ndesafios: tudo certo');
  process.exit(0);
})().catch(e => { console.error(e); process.exit(1); });
