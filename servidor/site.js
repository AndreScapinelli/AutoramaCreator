// A página dos desafios semanais no servidor (seção 111.1 do guia): GET /desafios (e / leva para lá).
// As pistas da semana vêm do pagina.json do GitHub Pages (gravado pelo Publicar da Unity, com os SVGs); os tempos são
// os do servidor, ao vivo: só de quem joga sem a Steam (celular e PC com a Steam desligada).
'use strict';
const { DIAS, FAIXA } = require('./desafios');

const PAGES = 'https://andrescapinelli.github.io/autorama-desafios/';
const PAGINA_MS = 10 * 60_000;        // relê o pagina.json a cada 10 min
const HTML_MS = 30_000;               // a página pronta vale 30 s
const DIA = 86_400_000;
const NOMES_DIA = ['Seg', 'Ter', 'Qua', 'Qui', 'Sex', 'Sáb', 'Dom'];

const esc = s => String(s == null ? '' : s).replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const seg = ms => ms > 0 ? (ms / 1000).toFixed(3).replace('.', ',') + ' s' : '—';
const show = s => s.slice(0, 4) + '-' + s.slice(4);

function isoWeek(ms) {
  const t = new Date(ms); t.setUTCHours(0, 0, 0, 0);
  const n = t.getUTCDay() || 7; t.setUTCDate(t.getUTCDate() + 4 - n);
  const y = t.getUTCFullYear(), w = Math.ceil(((t - Date.UTC(y, 0, 1)) / DIA + 1) / 7);
  return `${y}W${String(w).padStart(2, '0')}`;
}

function falta(ms) {
  ms = Math.max(0, ms);
  const d = Math.floor(ms / DIA), h = Math.floor(ms / 3_600_000) % 24, m = Math.floor(ms / 60_000) % 60;
  return d > 0 ? `${d}d ${h}h` : h > 0 ? `${h}h ${m}min` : `${m}min`;
}

const buscarJson = url => fetch(url, { signal: AbortSignal.timeout(10_000) }).then(r => r.ok ? r.json() : Promise.reject(new Error('HTTP ' + r.status)));

function criarSite({ desafios, agora = () => Date.now(), buscar = buscarJson, pages = PAGES }) {
  let pagina = null, paginaEm = -Infinity, html = null, htmlEm = -Infinity;

  async function lerPagina() {
    if (agora() - paginaEm < PAGINA_MS && pagina) return pagina;
    try { pagina = await buscar(pages + 'pagina.json'); paginaEm = agora(); }
    catch (e) { console.error('pagina.json:', e.message); paginaEm = agora() - PAGINA_MS + 60_000; }   // tenta de novo em 1 min
    return pagina;
  }

  const boards = w => Array.from({ length: DIAS }, (_, i) => (w.pistas[i] && w.pistas[i].board) || '');

  async function card(w, p, i, now, atual) {
    const abre = Date.parse(w.inicio + 'T00:00:00Z') + i * DIA;
    const fechada = abre > now, hoje = atual && !fechada && now - abre < DIA;
    const estado = fechada ? `abre em ${falta(abre - now)}` : hoje ? 'hoje' : atual ? 'aberta' : '';
    const chips = (p.destaques || []).filter(x => x !== 'inclinada' || p.destaques.length === 1)
      .map(x => `<span class="chip ${esc(x.replace(/ .*/, ''))}">${esc(x)}</span>`).join('');
    let top = '';
    if (!fechada && p.board) {
      const t = await desafios.tabela(p.board, 5);
      top = t.linhas.length
        ? `<ul class="top">${t.linhas.map(l => `<li><span class="p">${l.pos}</span><span class="n">${esc(l.nome)}</span><span class="t">${seg(l.score)}</span></li>`).join('')}${t.total > 5 ? `<li class="vazio">+${t.total - 5} pilotos</li>` : ''}</ul>`
        : '<ul class="top"><li class="vazio">nenhum tempo ainda</li></ul>';
    }
    return `<article class="card${fechada ? ' locked' : ''}${hoje ? ' today' : ''}">
    <div class="day">${NOMES_DIA[i]}</div>${estado ? `<div class="state">${estado}</div>` : ''}
    <div class="thumb"><img src="${esc(pages + p.svg)}" alt="${esc(p.nome)}" loading="lazy"></div>
    <div class="body"><p class="name">${esc(p.nome)}</p>
      <div class="meta">por ${esc(p.autor || 'Equipe Autorama')}</div>
      <div class="chips">${chips}</div>
      <div class="stats"><span><b>${Math.round(p.comprimento || 0)}</b> células</span><span>IA <b>${seg(Math.round((p.ia || 0) * 1000))}</b></span><span><i class="lane" style="background:${p.trilho === 2 ? 'var(--blue)' : 'var(--red)'}"></i>trilho <b>${p.trilho || 1}</b></span></div>
      ${top}
    </div></article>`;
  }

  async function geral(w, titulo) {
    const g = await desafios.tabelaGeral(boards(w), 20);
    if (!g.linhas.length) return '';
    const linhas = g.linhas.map(l => {
      const n = l.tempos.filter(t => t > 0).length;
      return `<tr><td>${l.pos}</td><td class="n">${esc(l.nome)}</td><td>${n}/${DIAS}</td><td>${seg(l.score - (DIAS - n) * FAIXA)}</td></tr>`;
    }).join('');
    return `<div class="board"><h3>${titulo}<small>${g.total} piloto${g.total === 1 ? '' : 's'} · média das melhores voltas · quem corre mais pistas fica na frente</small></h3><table>${linhas}</table></div>`;
  }

  async function montar() {
    const now = agora(), cur = isoWeek(now);
    const pag = await lerPagina();
    let corpo, relogio = '';
    if (!pag || !Array.isArray(pag.semanas)) corpo = '<p class="empty">O calendário não respondeu. Tente de novo em um minuto.</p>';
    else {
      const op = { day: '2-digit', month: 'short', timeZone: 'UTC' };
      const semana = async w => {
        const atual = w.semana === cur, ini = Date.parse(w.inicio + 'T00:00:00Z');
        const cards = [];
        for (let i = 0; i < w.pistas.length; i++) cards.push(await card(w, w.pistas[i], i, now, atual));
        return `<section class="week"><div class="week-head"><h2>${show(esc(w.semana))}</h2>
      <span class="tag${atual ? '' : ' next'}">${atual ? 'esta semana' : 'em breve'}</span>
      <span class="dates">${new Date(ini).toLocaleDateString('pt-BR', op)} – ${new Date(ini + 6 * DIA).toLocaleDateString('pt-BR', op)}</span></div>
      <div class="rules"><span><b>${w.voltas || 5}</b> voltas por bateria</span><span>vale a melhor volta</span><span>a volta da largada não conta</span><span>volta com saída de pista não conta</span><span><b>${w.gratis || 3}</b> baterias grátis por pista</span><span>extra <b>◎ ${w.preco || 500}</b></span></div>
      <div class="grid">${cards.join('')}</div>${atual ? await geral(w, 'Placar geral') : ''}</section>`;
      };
      const atual = pag.semanas.find(w => w.semana === cur);
      if (atual) relogio = `<div class="clock"><span>a semana termina em</span><b>${falta(Date.parse(atual.inicio + 'T00:00:00Z') + 7 * DIA - now)}</b><span>${show(cur)}</span></div>`;
      const proximas = pag.semanas.filter(w => w.semana > cur);
      const passada = pag.semanas.filter(w => w.semana < cur).pop();
      corpo = (atual ? await semana(atual) : '<p class="empty">Nenhuma semana aberta agora.</p>')
        + (proximas.length ? `<details class="more"><summary>Próximas semanas (${proximas.length})</summary>${(await Promise.all(proximas.map(semana))).join('')}</details>` : '')
        + (passada ? `<section class="week">${await geral(passada, `Resultado final · ${show(esc(passada.semana))}`)}</section>` : '');
    }
    return PAGINA(relogio, corpo);
  }

  // Devolve true quando a requisição era da página (e já foi respondida).
  return function handle(req, res) {
    const url = (req.url || '').split('?')[0];
    if (req.method !== 'GET') return false;
    if (url === '/') { res.writeHead(302, { location: '/desafios' }); res.end(); return true; }
    if (url !== '/desafios' && url !== '/desafios/') return false;
    (async () => {
      if (!html || agora() - htmlEm >= HTML_MS) { html = await montar(); htmlEm = agora(); }
      res.writeHead(200, { 'content-type': 'text/html; charset=utf-8', 'cache-control': 'public, max-age=30' });
      res.end(html);
    })().catch(e => { console.error(e); res.writeHead(500, { 'content-type': 'text/plain; charset=utf-8' }); res.end('erro'); });
    return true;
  };
}

// O mesmo visual da vitrine do GitHub Pages (autorama-desafios/index.html).
const PAGINA = (relogio, corpo) => `<!doctype html>
<html lang="pt-br">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<meta http-equiv="refresh" content="300">
<title>Autorama Mania · Desafios semanais</title>
<style>
:root{--bg:#0d110f;--sup1:#161c19;--sup2:#1f2723;--sup3:#2a3430;--ln:#29322d;--tx:#eef2ec;--mut:#98a59c;--acc:#f5c21b;--red:#f04a3f;--blue:#5089f2;--loop:#c478ff;--twist:#f07a3a;--jump:#f5c21b;--funnel:#19b5c9;--cross:#3dbe74}
*{box-sizing:border-box}
body{margin:0;color:var(--tx);font:15px/1.5 system-ui,"Segoe UI",Roboto,sans-serif;background:radial-gradient(1200px 600px at 50% -10%,#26322b 0%,var(--bg) 60%) fixed,var(--bg)}
header{max-width:1180px;margin:0 auto;padding:48px 20px 8px;display:flex;gap:24px;align-items:flex-end;justify-content:space-between;flex-wrap:wrap}
.logo{display:flex;gap:14px;align-items:center}
.flag{width:46px;height:46px;border-radius:10px;background:conic-gradient(#fff 0 25%,#111 0 50%,#fff 0 75%,#111 0) 0 0/23px 23px;box-shadow:0 6px 24px #0008}
h1{margin:0;font-size:34px;font-style:italic;letter-spacing:.5px;line-height:1.05}
h1 small{display:block;font-size:14px;font-style:normal;color:var(--mut);letter-spacing:0;margin-top:6px;font-weight:500}
.clock{background:var(--sup2);border:1px solid var(--ln);border-radius:12px;padding:10px 16px;text-align:right}
.clock b{display:block;font-size:22px;color:var(--acc);font-variant-numeric:tabular-nums}
.clock span{font-size:12px;color:var(--mut)}
main{max-width:1180px;margin:0 auto;padding:8px 20px 64px}
.legend{display:flex;gap:14px;flex-wrap:wrap;color:var(--mut);font-size:12px;margin:14px 0 4px}
.legend i{display:inline-block;width:10px;height:10px;border-radius:3px;margin-right:6px;vertical-align:-1px}
.week{margin:28px 0}
.week-head{display:flex;align-items:baseline;gap:12px;margin-bottom:12px}
.week-head h2{margin:0;font-size:21px}
.week-head .tag{font-size:12px;font-weight:700;padding:2px 9px;border-radius:999px;background:var(--acc);color:#1b1600}
.week-head .tag.next{background:var(--sup3);color:var(--mut)}
.week-head .dates{color:var(--mut);font-size:13px}
.grid{display:grid;grid-template-columns:repeat(auto-fill,minmax(240px,1fr));gap:14px}
.card{position:relative;background:linear-gradient(180deg,var(--sup2),var(--sup1));border:1px solid var(--ln);border-radius:16px;overflow:hidden}
.card.today{border-color:var(--acc);box-shadow:0 0 0 1px var(--acc),0 12px 36px #f5c21b22}
.card .day{position:absolute;top:10px;left:10px;z-index:2;font-size:12px;font-weight:800;letter-spacing:.5px;padding:3px 9px;border-radius:8px;background:#000a}
.card.today .day{background:var(--acc);color:#1b1600}
.card .state{position:absolute;top:10px;right:10px;z-index:2;font-size:11px;color:var(--mut);padding:3px 8px;border-radius:8px;background:#000a}
.thumb{aspect-ratio:4/3;display:flex;align-items:center;justify-content:center;background:#18201c;padding:14px}
.thumb img{max-width:100%;max-height:100%;filter:drop-shadow(0 6px 14px #0009)}
.card.locked .thumb img{filter:blur(6px) grayscale(.6) brightness(.7)}
.body{padding:12px 14px 14px}
.name{font-weight:800;font-size:16px;margin:0 0 2px}
.meta{color:var(--mut);font-size:12px}
.chips{display:flex;flex-wrap:wrap;gap:5px;margin-top:9px}
.chip{font-size:11px;font-weight:700;padding:2px 8px;border-radius:999px;background:var(--sup3);color:var(--tx);border:1px solid transparent}
.chip.loop{border-color:var(--loop);color:var(--loop)}.chip.parafuso,.chip.muro{border-color:var(--twist);color:var(--twist)}
.chip.salto{border-color:var(--jump);color:var(--jump)}.chip.fechada{border-color:var(--funnel);color:var(--funnel)}
.chip.cruzamento{border-color:var(--cross);color:var(--cross)}
.stats{display:flex;gap:14px;margin-top:10px;font-size:12px;color:var(--mut)}
.stats b{color:var(--tx);font-variant-numeric:tabular-nums}
.lane{display:inline-block;width:9px;height:9px;border-radius:50%;margin-right:4px;vertical-align:0}
.empty{color:var(--mut);padding:40px 0}
footer{max-width:1180px;margin:0 auto;padding:0 20px 40px;color:var(--mut);font-size:12px}
details.more summary{cursor:pointer;color:var(--mut);margin:18px 0}
.rules{display:flex;flex-wrap:wrap;gap:8px;margin:-4px 0 16px}
.rules span{font-size:13px;padding:4px 10px;border-radius:999px;background:var(--sup1);border:1px solid var(--ln);color:var(--mut)}
.rules b{color:var(--tx)}
.top{list-style:none;margin:10px 0 0;padding:8px 0 0;border-top:1px solid var(--ln);font-size:12px}
.top li{display:flex;gap:6px;padding:1px 0}
.top .p{width:18px;color:var(--mut);font-variant-numeric:tabular-nums}
.top .n{flex:1;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
.top .t{font-variant-numeric:tabular-nums}
.top li:first-child .n,.top li:first-child .t{color:var(--acc);font-weight:700}
.top .vazio{color:var(--mut)}
.board{margin:16px 0 0;background:var(--sup1);border:1px solid var(--ln);border-radius:14px;padding:12px 16px}
.board h3{margin:0 0 6px;font-size:15px}
.board h3 small{color:var(--mut);font-weight:500;margin-left:8px}
.board table{width:100%;border-collapse:collapse;font-size:13px}
.board td{white-space:nowrap;padding:4px 6px;border-top:1px solid var(--ln);font-variant-numeric:tabular-nums}
.board td.n{width:100%}
.board tr:first-child td{border-top:0}
.board tr:nth-child(-n+3) td.n{color:var(--acc);font-weight:700}
</style>
</head>
<body>
<header>
  <div class="logo"><div class="flag"></div>
    <h1>Desafios semanais<small>Autorama Mania · 7 pistas por semana, uma por dia · placar ao vivo de quem joga sem a Steam</small></h1></div>
  ${relogio}
</header>
<main>
  <div class="legend">
    <span><i style="background:var(--loop)"></i>loop</span><span><i style="background:var(--twist)"></i>parafuso / muro</span>
    <span><i style="background:var(--jump)"></i>salto</span><span><i style="background:var(--funnel)"></i>fechada</span>
    <span><i style="background:var(--cross)"></i>cruzamento (troca de faixa)</span>
    <span><i style="background:var(--red)"></i>trilho 1</span><span><i style="background:var(--blue)"></i>trilho 2</span>
  </div>
  ${corpo}
</main>
<footer>As pistas abrem à meia-noite UTC e ficam abertas até a segunda-feira seguinte. Os tempos são os do servidor, ao vivo: de quem joga no celular ou no PC com a Steam desligada. Quem joga pela Steam aparece no placar da Steam, dentro do jogo. A página se atualiza a cada 5 minutos.</footer>
</body>
</html>`;

module.exports = { criarSite, isoWeek };
