using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Autorama
{
    // Desafios semanais (seção 107): as pistas, o calendário de reserva, a conferência, as chaves e a publicação no
    // GitHub Pages (desafios.json assinado + a vitrine: pagina.json e um SVG por pista).
    public static class DesafiosEditor
    {
        public const string Pasta = "Assets/Autorama/Resources/Desafios";
        public static string PastaPistas => Pasta + "/pistas";
        public static string CalPath => Pasta + "/calendario.json";
        static string ChavePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".autorama", "desafios-privada.json");
        const string SaidaPref = "autorama.desafios.saida";
        public static string Saida
        {
            get => EditorPrefs.GetString(SaidaPref, Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "autorama-desafios")));
            set => EditorPrefs.SetString(SaidaPref, value);
        }

        // ---------- as pistas da equipe ----------

        struct Def { public string id, nome, pecas; }
        static Def P(string id, string nome, string pecas) => new Def { id = id, nome = nome, pecas = pecas };

        // Pistas de 2 faixas, cada uma com um destaque (seção 5.1 do design). Notação do CareerTracks; "|" separa
        // alternativas (vale a primeira que fecha sem sobrepor). Inclinadas sempre permitidas no Q.
        static readonly Def[] Pistas =
        {
            // semana 1 (refeita: as primeiras eram quase todas o mesmo oval)
            P("no-da-serra", "Nó da Serra", "L X L Ce Ce Ce L L L Cd L R t R Cd L R t Cd"),
            P("montanha-do-salto", "Montanha do Salto", "L Md Me Md Me J L Cd Cd L Me Md Me Md L Cd Cd"),
            P("triangulo-do-funil", "Triângulo do Funil", "L L F L Md Md Md L L L Md Md Md L L"),
            P("looping-do-esquadro", "Looping do Esquadro", "L L O L Cd L L L Cd L Ce L Cd"),
            P("caracol-cruzado", "Caracol Cruzado", "L Cd L Cd L L Cd L X L Cd L L L L"),
            P("grampos-do-porto", "Grampos do Porto", "L L Ud L L L Ue L L L Ud L L|L Ud L L Ue L L Ud L"),
            P("parede-torta", "Parede Torta", "L Wd L Cd L Ce L Cd J2 L Cd L Cd|L Wd L Cd L Ce L Cd L Cd"),
            // semana 2 (W49–W51: as que no fundo não saíam viraram formas novas, de curva plana)
            P("ferradura", "Ferradura", "L R Ud R Ce Ce L|L R Ud L Ce|L L Ud L L"),
            P("troca-em-s", "Troca em S", "L X L Cd Cd L Ce Ce L Cd Cd|L X Cd Cd L Ce Ce L Cd Cd"),
            P("montanha-russa", "Montanha-Russa", "L^ t L^ t Lv t Lv Bd Bd L Bd Bd|L^ t Lv Bd Bd L^ t Lv Bd Bd"),
            P("te-do-salto", "Tê do Salto", "L J L L Cd Cd L Me Me L Cd L Cd X"),
            P("caracol-inclinado", "Caracol Inclinado", "L Bd bd bd R be be Bd L Bd|L Bd bd bd R Bd|L Bd Bd R bd be Bd"),
            P("parafuso-no-cotovelo", "Parafuso no Cotovelo", "L Sd L Cd L L Ce L Cd L L Cd"),
            P("duplo-loop", "Duplo Loop", "L L O L Cd L L Od L Cd Cd|L L O L Bd L L Od L Bd Bd|L O L Bd Bd L O L Bd Bd|L O L Bd Bd O L Bd Bd"),
            // semana 3
            P("retao-e-grampo", "Retão e Grampo", "L L L L Ud L L L L Ud|L L L Ud L L L Ud"),
            P("grampo-do-lago", "Grampo do Lago", "L R Cd Cd R Me Me Cd|L Cd Cd R Me Me Cd|L R Cd Cd Md Me L Cd"),
            P("cruz-do-sul", "Cruz do Sul", "R Cd Cd R X R Ce Ce|L X Cd Cd L Cd Cd"),
            P("loop-da-ponte", "Loop da Ponte", "L^ t Lv Cd Cd O L Cd L Ce L Cd|L^ t Lv Cd O L Cd L Cd"),
            P("cotovelos", "Cotovelos", "L L Hd2 Hd2 L R He2 L Hd2 Hd2|L L Hd2 Hd2 L Hd2 Hd2|L L Hd2 L Hd2"),
            P("muro-e-salto", "Muro e Salto", "L We L Cd Cd X J2 L Ce L Cd L Cd|L Wd L Cd Cd X J2 L Cd L Cd"),
            P("abismo-cruzado", "Abismo Cruzado", "L L J3 L Bd Bd X L Bd Bd|L L J3 L Bd Bd L X Bd Bd|L X J3 L Bd Bd L Bd"),
            // semana 4
            P("ziguezague", "Ziguezague", "L Md Me Md Me R Bd Bd L Bd|L Md Me Md Me Bd Bd L Bd Bd"),
            P("mirante-da-marina", "Mirante da Marina", "L^ t Lv R Ud R Ce Ce L|L^ t Lv R Ud L Ce|L^ t Lv L Ud L L"),
            P("viaduto-em-zigue", "Viaduto em Zigue", "L^ t Lv X Cd L Ce L Cd Cd L Cd|L^ t Lv X Cd Cd L Ce Ce L Cd Cd"),
            P("funil-em-s", "Funil em S", "L F L Cd Cd L Ce Ce L F L Cd Cd"),
            P("parafuso-e-funil", "Parafuso e Funil", "L Sd L Cd L F L Ce L Cd L L Cd|L Sd L Cd Cd L F L Ce Ce L Cd Cd"),
            P("arena-noturna", "Arena Noturna", "L J2 L Cd Md Me Cd L J L Cd Cd|L J2 L Cd Cd L J L Ce Ce L Cd Cd"),
            P("grande-final", "Grande Final", "L L O L Bd bd bd X J2 L Bd Bd|L O L Bd Bd X J2 L Bd Bd|L O X L Bd Bd J2 L Bd Bd"),
            // sextas longas (volta da IA 150 de 25 a 90 s), inspiradas em circuitos de verdade, desenhadas com o Pontos
            P("sexta-oito-da-ponte", "Oito da Ponte", "L L L L L L L L L L L L L L L L L L L L L L Bd L L Md Md Me Md Md Me Me Md Md Me Me Md Md Me L L Me L L L L Md Me L L L L L L L L L L Ue3 Md Md Md L L L L L L Ce L L L Me Md Md Me L L L Me L L L Me L Me L L^ t L^ t L L L L L L L Lv t Lv t L L Bd L Md"),
            P("sexta-curva-do-sol", "Curva do Sol", "L^ t L^ t L L L L L L L L L L L L L Me Md Lv t Lv t L L Be L L L L L L L L L L L L L L L L L L L L L L Me Me L L L L L L L L L L L L L L L L L Me L Me L L Me L L Md Me L L Md Md L L L Me L L Ud2 L L L L Me Md Me Me L L L Me L L L L L Me"),
            P("sexta-vale-vermelho", "Vale Vermelho", "L L L L L Ud2 L L L L L L Me L^ t L Md L^ t L L L L L L L L L L L L Md Me Md L L Md L L L L L L L L L L L L L L L L L L Ud3 Lv t Lv t L Me L Me L L L L Md Me Me Md L L L L Md L L L L L Md L L L L Be L Md Me"),
        };

        // Gera (ou regera) as pistas acima em Resources/Desafios/pistas e, se o calendário estiver vazio, monta as
        // semanas a partir da atual, 7 por semana, na ordem da lista.
        // script eval 'return Autorama.DesafiosEditor.GerarPistas();'
        public static string GerarPistas(string prefixo = "")
        {
            Directory.CreateDirectory(PastaPistas);
            var sb = new StringBuilder();
            int ok = 0, total = 0;
            foreach (var d in Pistas)
            {
                if (!d.id.StartsWith(prefixo)) continue;
                total++;
                var save = Montar(d.nome, d.pecas, out string usada, out string erro, out int pecas, out float comp);
                if (save == null) { sb.AppendLine($"{d.id}: {erro}"); continue; }
                File.WriteAllText(Path.Combine(PastaPistas, d.id + ".json"), save.ToJson());
                ok++;
                sb.AppendLine($"{d.id}: {pecas} peças, {comp:0.0} células · {usada}");
            }
            var cal = LerCal();
            if (cal.semanas.Count == 0 && prefixo == "")
            {
                string w = Desafios.Semana(DateTime.UtcNow);
                for (int i = 0; i + Desafios.Dias <= Pistas.Length; i += Desafios.Dias, w = Desafios.Deslocada(w, 1))
                {
                    var s = new DesafioSemana { semana = w };
                    for (int j = 0; j < Desafios.Dias; j++) s.pistas.Add(new DesafioPista { pista = Pistas[i + j].id });
                    cal.semanas.Add(s);
                }
                GravarCal(cal);
                sb.AppendLine($"calendário: {cal.semanas.Count} semanas a partir de {cal.semanas[0].semana}");
            }
            AssetDatabase.Refresh();
            Desafios.Esquece();
            return $"{ok}/{total} pistas\n" + sb;
        }

        // Mapa em texto do desenho sem fechar (para desenhar pela notação): '-' no chão, '=' no alto, '#' ponte
        // (chão e alto na mesma célula), '*' sobreposição no mesmo nível, 'S' largada, 'E' ponta. script eval Mapa("…")
        public static string Mapa(string pecas)
        {
            var origin = new Pose2(new Vector2(0f, 0.5f), 0f);
            var segs = TrackLayout.Build(origin, CareerTracks.Parse(pecas));
            var pts = new List<(Vector2 p, int z, int i)>();
            foreach (var g in segs)
            {
                var ps = TrackMath.Sample(g.a, g.def, g.piece.dir, 4f);
                int n = Mathf.Max(2, Mathf.CeilToInt(g.def.CenterLength * 3f));
                for (int k = 0; k <= n; k++)
                {
                    float f = k / (float)n;
                    Vector2 p = ps.Count > 2 ? ps[Mathf.Min(ps.Count - 1, Mathf.RoundToInt(f * (ps.Count - 1)))].pos : Vector2.Lerp(g.a.pos, g.b.pos, f);
                    pts.Add((p, Mathf.RoundToInt(Mathf.Lerp(g.zIn, g.zOut, f)), g.index));
                }
            }
            float x0 = pts.Min(q => q.p.x), y0 = pts.Min(q => q.p.y);
            int w = Mathf.CeilToInt(pts.Max(q => q.p.x) - x0) + 2, h = Mathf.CeilToInt(pts.Max(q => q.p.y) - y0) + 2;
            var cel = new Dictionary<(int, int), (int z, int i)>();
            var grid = new char[h, w];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) grid[y, x] = ' ';
            foreach (var (p, z, i) in pts)
            {
                int x = Mathf.FloorToInt(p.x - x0), y = Mathf.FloorToInt(p.y - y0);
                char c = z > 0 ? '=' : '-';
                if (cel.TryGetValue((x, y), out var o) && Mathf.Abs(o.i - i) > 1)
                    c = (o.z > 0) != (z > 0) ? '#' : '*';
                else if (cel.ContainsKey((x, y)) && (grid[y, x] == '#' || grid[y, x] == '*')) c = grid[y, x];
                grid[y, x] = c; cel[(x, y)] = (z, i);
            }
            grid[Mathf.FloorToInt(pts[0].p.y - y0), Mathf.FloorToInt(pts[0].p.x - x0)] = 'S';
            var e = pts[pts.Count - 1];
            grid[Mathf.FloorToInt(e.p.y - y0), Mathf.FloorToInt(e.p.x - x0)] = 'E';
            var sb = new StringBuilder();
            var fim = segs[segs.Count - 1].b;
            sb.AppendLine($"{segs.Sum(g => g.def.CenterLength):0} cél · ponta ({fim.pos.x:0.0}, {fim.pos.y:0.0}) {fim.heading:0}° · altura {segs[segs.Count - 1].zOut}");
            for (int y = 0; y < h; y++) { for (int x = 0; x < w; x++) sb.Append(grid[y, x]); sb.AppendLine(); }
            return sb.ToString();
        }

        // Pontos do traçado "x,y,z,i;…" (fechar: com o Q, como no Montar), para desenhar numa imagem fora da Unity.
        public static string Pontos(string pecas, bool fechar = false)
        {
            List<Segment> segs;
            if (fechar)
            {
                var s = Montar("p", pecas, out _, out string erro, out _, out _);
                if (s == null) return "ERRO " + erro;
                segs = TrackLayout.Build(s.Origin, s.Pieces(), s.Tail, s.StartZ);
            }
            else segs = TrackLayout.Build(new Pose2(new Vector2(0f, 0.5f), 0f), CareerTracks.Parse(pecas));
            var sb = new StringBuilder();
            foreach (var g in segs)
            {
                var ps = TrackMath.Sample(g.a, g.def, g.piece.dir, 4f);
                int n = Mathf.Max(2, Mathf.CeilToInt(g.def.CenterLength * 2f));
                for (int k = 0; k <= n; k++)
                {
                    float f = k / (float)n;
                    Vector2 p = ps.Count > 2 ? ps[Mathf.Min(ps.Count - 1, Mathf.RoundToInt(f * (ps.Count - 1)))].pos : Vector2.Lerp(g.a.pos, g.b.pos, f);
                    sb.Append(FormattableString.Invariant($"{p.x:0.00},{p.y:0.00},{Mathf.Lerp(g.zIn, g.zOut, f):0.00},{g.index};"));
                }
            }
            return sb.ToString();
        }

        // Sorteia pistas cheias de curvas (horárias: a soma das curvas dá uma volta), fecha com o Q e guarda as que não
        // sobrepõem, cabem na mesa e têm pouca reta seguida. Devolve as melhores medidas pela IA, uma por linha:
        // "volta s | células | mesa | fração de curva | peças". script eval GerarCurvas(seed, tentativas, quantas)
        public static string GerarCurvas(int seed, int tentativas = 300, int quantas = 6, int pecas = 46, float minVolta = 20f)
        {
            var rnd = new System.Random(seed);
            // Peças de curva (unidades de 45°, + = direita) e retas curtas. As curvas à direita saem um pouco mais.
            var pool = new (string tok, int giro, int peso)[]
            {
                ("Md", 1, 9), ("Me", -1, 7), ("Cd", 2, 4), ("Ce", -2, 3), ("Bd", 2, 3), ("Be", -2, 2),
                ("bd", 2, 2), ("be", -2, 1), ("R", 0, 4), ("t", 0, 2), ("L", 0, 2), ("Hd2", 2, 1), ("He2", -2, 1),
            };
            int soma = pool.Sum(p => p.peso);
            var boas = new List<(float score, string pecas, TrackSave s, float comp)>();
            for (int k = 0; k < tentativas; k++)
            {
                var sb = new StringBuilder("L R");
                int giro = 0, retas = 0;
                for (int i = 0; i < pecas; i++)
                {
                    // Puxa o giro para a volta completa (8 unidades) ao longo das peças.
                    int alvo = Mathf.RoundToInt(8f * (i + 1) / pecas);
                    (string tok, int giro, int peso) p;
                    do
                    {
                        int r = rnd.Next(soma);
                        p = pool[0];
                        foreach (var q in pool) { if (r < q.peso) { p = q; break; } r -= q.peso; }
                    }
                    while ((p.giro == 0 && retas >= 2) || Math.Abs(giro + p.giro - alvo) > 3);
                    retas = p.giro == 0 ? retas + 1 : 0;
                    giro += p.giro;
                    sb.Append(' ').Append(p.tok);
                }
                string txt = sb.ToString();
                TrackSave s;
                try { s = Montar("c", txt, out _, out _, out _, out float c); if (s == null || s.mesa.w > 118 || s.mesa.h > 118) continue; }
                catch { continue; }
                // Fração do comprimento em curva e a maior sequência de retas (o Q pode pôr retas no fim).
                float curva = 0f, total = 0f; int seguidas = 0, maxSeg = 0;
                foreach (var pc in s.Pieces())
                {
                    var d = PieceCatalog.ById(pc.id);
                    total += d.CenterLength;
                    bool reta = !d.IsCurve;
                    if (!reta) curva += d.CenterLength;
                    seguidas = reta ? seguidas + 1 : 0; maxSeg = Mathf.Max(maxSeg, seguidas);
                }
                float frac = curva / Mathf.Max(1f, total);
                if (maxSeg > 4 || frac < 0.55f) continue;
                boas.Add((frac * 100f + total * 0.05f, txt, s, total));
            }
            var sbOut = new StringBuilder();
            foreach (var b in boas.OrderByDescending(x => x.score).Take(quantas * 3))
            {
                var i = AnalisarPista(b.s, true);
                if (!i.completou || !i.fundoSai || i.volta < minVolta) continue;
                sbOut.AppendLine($"{i.volta:0.00} | {b.comp:0} | {b.s.mesa.w}x{b.s.mesa.h} | {b.score:0} | {b.pecas}");
                if (--quantas == 0) break;
            }
            return $"{boas.Count} fecharam\n" + sbOut;
        }

        // Sonda de desenho: monta e mede (IA 150, regra do fundo). script eval 'return Autorama.DesafiosEditor.Sondar("L L Cd Cd L L Cd Cd");'
        public static string Sondar(string pecas)
        {
            var s = Montar("sonda", pecas, out string usada, out string erro, out _, out float comp);
            if (s == null) return "ERRO " + erro;
            var i = AnalisarPista(s, true);
            return $"{comp:0} cél · mesa {s.mesa.w}×{s.mesa.h} · IA {i.volta:0.00} s · completou {i.completou} · fundo sai {i.fundoSai} ({i.fundoT:0.0} s) · {string.Join(", ", i.destaques)}";
        }

        // Monta a pista pela notação do CareerTracks: a primeira alternativa ("|") que fecha sem sobrepor, numa mesa justa.
        public static TrackSave Montar(string nome, string pecas, out string usada, out string erro, out int n, out float comp)
        {
            var origin = new Pose2(new Vector2(0f, 0.5f), 0f);
            List<TrackPiece> pieces = null; TrackAnalysis a = null; usada = null; erro = ""; n = 0; comp = 0f;
            foreach (var alt in pecas.Split('|'))
            {
                try { if (CareerTracks.Fechar(origin, alt.Trim(), true, out pieces, out a)) { usada = alt.Trim(); break; } }
                catch (Exception e) { erro = e.Message; }
            }
            if (usada == null) { erro = $"inválida (fecha {a?.closed}, sobrepõe {a?.overlaps.Count}) {erro}"; return null; }
            const int margin = 2;
            var dx = Mathf.Ceil(margin - a.bounds.xMin);
            var dy = Mathf.Ceil(margin - a.bounds.yMin);
            var o = new Pose2(origin.pos + new Vector2(dx, dy), origin.heading);
            var board = new Vector2Int(Mathf.CeilToInt(a.bounds.xMax + dx) + margin, Mathf.CeilToInt(a.bounds.yMax + dy) + margin);
            var save = TrackSave.From(nome, board, 15f, o, pieces, 0, 2);
            save.autor = "Equipe Autorama";
            n = pieces.Count - 1; comp = a.centerLength;
            return save;
        }

        // Prévia para desenhar pistas: cada linha "id#nome#peças" vira um SVG e uma ficha (peças usadas, comprimento,
        // destaques, IA 150) numa página index.html na pasta. Não grava nada no projeto.
        // script eval 'return Autorama.DesafiosEditor.Previa("C:/tmp/previa", "a#A#L Cd Cd L Cd Cd");'
        public static string Previa(string pasta, params string[] defs)
        {
            Directory.CreateDirectory(pasta);
            var html = new StringBuilder("<!doctype html><meta charset=utf-8><style>body{background:#0d110f;color:#eef2ec;font:13px system-ui;margin:16px}.g{display:grid;grid-template-columns:repeat(auto-fill,minmax(300px,1fr));gap:12px}.c{background:#1f2723;border-radius:10px;padding:10px}.c img{width:100%;height:190px;object-fit:contain;background:#18201c;border-radius:6px}.m{color:#98a59c;font-size:11px;word-break:break-word}</style><div class=g>");
            var sb = new StringBuilder();
            foreach (var def in defs)
            {
                var f = def.Split('#');
                var s = Montar(f[1], f[2], out var usada, out var erro, out int n, out float comp);
                if (s == null) { sb.AppendLine($"{f[0]}: {erro}"); html.Append($"<div class=c><b>{f[1]}</b><p class=m>ERRO {erro}</p></div>"); continue; }
                var i = AnalisarPista(s, true, 0);
                File.WriteAllText(Path.Combine(pasta, f[0] + ".svg"), Svg(s, 0));
                string info = $"{n} peças · {comp:0} cél · IA {i.volta:0.00} s{(i.completou ? "" : " (NÃO COMPLETOU)")} · {(i.fundoSai ? $"no fundo sai em {i.fundoT:0.0} s" : "NO FUNDO NÃO SAI")} · {string.Join(", ", i.destaques)}";
                sb.AppendLine($"{f[0]}: {info} · {usada}");
                html.Append($"<div class=c><b>{f[1]}</b><img src=\"{f[0]}.svg\"><p class=m>{info}<br>{usada}</p></div>");
            }
            File.WriteAllText(Path.Combine(pasta, "index.html"), html.Append("</div>").ToString());
            return sb.ToString();
        }

        public static DesafioCalendario LerCal() => File.Exists(CalPath) ? JsonUtility.FromJson<DesafioCalendario>(File.ReadAllText(CalPath)) ?? new DesafioCalendario() : new DesafioCalendario();

        public static void GravarCal(DesafioCalendario c)
        {
            Directory.CreateDirectory(Pasta);
            c.semanas.Sort((x, y) => string.CompareOrdinal(x.semana, y.semana));
            File.WriteAllText(CalPath, JsonUtility.ToJson(c, true));
            AssetDatabase.Refresh();
            Desafios.Esquece();
        }

        public static TrackSave LerPista(string id)
        {
            string p = Path.Combine(PastaPistas, id + ".json");
            return File.Exists(p) ? TrackSave.FromJson(File.ReadAllText(p)) : null;
        }

        // ---------- menus: adicionar e nova semana ----------

        [MenuItem("Autorama/Desafios/Adicionar pista da biblioteca…")]
        static void MenuAdicionar()
        {
            var m = new GenericMenu();
            foreach (var e in TrackLibrary.List())
            {
                var s = e.save;
                if (s.Faixas != 2) continue;
                m.AddItem(new GUIContent(string.IsNullOrEmpty(s.nome) ? Path.GetFileNameWithoutExtension(e.path) : s.nome), false, () => Debug.Log(Adicionar(s)));
            }
            if (m.GetItemCount() == 0) m.AddDisabledItem(new GUIContent("Nenhuma pista de 2 faixas na biblioteca"));
            m.ShowAsContext();
        }

        public static string Slug(string nome)
        {
            var n = nome.Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder();
            foreach (var ch in n)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
                char c = char.ToLowerInvariant(ch);
                sb.Append(c >= 'a' && c <= 'z' || c >= '0' && c <= '9' ? c : '-');
            }
            var s = System.Text.RegularExpressions.Regex.Replace(sb.ToString(), "-+", "-").Trim('-');
            return s == "" ? "pista" : s;
        }

        // Copia a pista para os desafios e a põe no primeiro dia livre da primeira semana incompleta a partir da atual.
        // Sexta (dia 5, índice 4) é a pista longa: volta da IA 150 entre 25 e 90 s (seção 107).
        public const int Sexta = 4;
        public const float LongaMin = 25f, LongaMax = 90f, LongaAdd = 23f;

        public static string Adicionar(TrackSave s)
        {
            var info = AnalisarPista(s);
            if (!info.fecha) return "Desafios: a pista não fecha o circuito.";
            string id = Slug(s.nome);
            for (int n = 2; File.Exists(Path.Combine(PastaPistas, id + ".json")) && LerPista(id)?.ToJson(false) != s.ToJson(false); n++) id = Slug(s.nome) + "-" + n;
            Directory.CreateDirectory(PastaPistas);
            if (string.IsNullOrEmpty(s.autor)) s.autor = "Equipe Autorama";
            File.WriteAllText(Path.Combine(PastaPistas, id + ".json"), s.ToJson());
            // A sexta é da pista longa: a longa só entra na sexta, a comum nunca.
            float volta = AnalisarPista(s, true).volta;
            bool longa = volta >= LongaAdd;
            var cal = LerCal();
            string w = Desafios.Semana(DateTime.UtcNow);
            for (int k = 0; ; k++, w = Desafios.Deslocada(w, 1))
            {
                var sem = cal.semanas.Find(x => x.semana == w);
                if (sem == null)
                {
                    if (longa) return $"Desafios: “{s.nome}” ({id}) é longa (IA {volta:0.00} s), mas nenhuma semana está com a sexta livre e seg–qui cheios. Ficou só copiada.";
                    sem = new DesafioSemana { semana = w }; cal.semanas.Add(sem);
                }
                int c = sem.pistas.Count;
                if (longa ? c == Sexta : c < Desafios.Dias && c != Sexta) { sem.pistas.Add(new DesafioPista { pista = id }); break; }
                if (k > 520) return "Desafios: calendário sem lugar.";
            }
            GravarCal(cal);
            return $"Desafios: “{s.nome}” ({id}, IA {volta:0.00} s) entrou em {Desafios.Mostra(w)}{(longa ? " na sexta (longa)" : "")}.";
        }

        // Grava a pista em Resources/Desafios/pistas (id pelo nome) e a põe no dia da semana, trocando a que estava.
        // Semana nova ou incompleta ganha dias vazios até o dia (o Conferir aponta os que faltam).
        public static string GravarNoDia(TrackSave s, string semana, int dia, int trilho = 1)
        {
            if (!AnalisarPista(s).fecha) return "ERRO: a pista não fecha o circuito.";
            if (s.Faixas != 2) return "ERRO: o desafio é de 2 faixas.";
            if (string.IsNullOrEmpty(s.autor)) s.autor = "Equipe Autorama";
            string id = Slug(s.nome);
            for (int n = 2; File.Exists(Path.Combine(PastaPistas, id + ".json")) && LerPista(id)?.ToJson(false) != s.ToJson(false) && !UsadaSo(id, semana, dia); n++) id = Slug(s.nome) + "-" + n;
            Directory.CreateDirectory(PastaPistas);
            File.WriteAllText(Path.Combine(PastaPistas, id + ".json"), s.ToJson());
            var cal = LerCal();
            var w = cal.semanas.Find(x => x.semana == semana);
            if (w == null) { w = new DesafioSemana { semana = semana }; cal.semanas.Add(w); }
            while (w.pistas.Count <= dia) w.pistas.Add(new DesafioPista { pista = "" });
            string antes = w.pistas[dia].pista;
            w.pistas[dia] = new DesafioPista { pista = id, trilho = Mathf.Clamp(trilho, 1, 2) };
            GravarCal(cal);
            return $"Desafios: “{s.nome}” ({id}) gravada em {Desafios.Mostra(semana)}, dia {dia + 1}" + (string.IsNullOrEmpty(antes) || antes == id ? "." : $" (no lugar de {antes}).");
        }

        // A pista id só aparece neste dia do calendário (pode ser regravada por cima sem mudar de id).
        static bool UsadaSo(string id, string semana, int dia)
        {
            foreach (var w in LerCal().semanas)
                for (int d = 0; d < w.pistas.Count; d++)
                    if (w.pistas[d].pista == id && !(w.semana == semana && d == dia)) return false;
            return LerCal().semanas.Exists(w => w.semana == semana && w.pistas.Count > dia && w.pistas[dia].pista == id);
        }

        public class NovaSemana : EditorWindow
        {
            string[] ids; int[] sel = new int[Desafios.Dias]; bool[] t2 = new bool[Desafios.Dias]; int voltas;
            [MenuItem("Autorama/Desafios/Nova semana…")]
            static void Abrir() => GetWindow<NovaSemana>(true, "Nova semana de desafios");
            void OnEnable()
            {
                ids = Directory.Exists(PastaPistas) ? Directory.GetFiles(PastaPistas, "*.json").Select(Path.GetFileNameWithoutExtension).OrderBy(x => x).ToArray() : new string[0];
                for (int i = 0; i < Desafios.Dias; i++) sel[i] = ids.Length > 0 ? i % ids.Length : 0;
                var ult = LerCal().semanas.OrderBy(x => x.semana).LastOrDefault();      // as voltas da última semana
                voltas = ult != null && ult.voltas > 0 ? ult.voltas : Desafios.VoltasBateria;
            }
            void OnGUI()
            {
                if (ids.Length == 0) { EditorGUILayout.HelpBox("Sem pistas em Resources/Desafios/pistas. Use Adicionar pista da biblioteca.", MessageType.Info); return; }
                var cal = LerCal();
                string w = Desafios.Semana(DateTime.UtcNow);
                while (cal.semanas.Exists(x => x.semana == w && x.pistas.Count == Desafios.Dias)) w = Desafios.Deslocada(w, 1);
                EditorGUILayout.LabelField("Semana", Desafios.Mostra(w));
                voltas = Mathf.Clamp(EditorGUILayout.IntField("Voltas por bateria", voltas), 1, 50);
                var dias = new[] { "Seg", "Ter", "Qua", "Qui", "Sex (longa)", "Sáb", "Dom" };
                for (int i = 0; i < Desafios.Dias; i++)
                {
                    EditorGUILayout.BeginHorizontal();
                    sel[i] = EditorGUILayout.Popup(dias[i], sel[i], ids);
                    t2[i] = EditorGUILayout.ToggleLeft("trilho 2", t2[i], GUILayout.Width(70));
                    EditorGUILayout.EndHorizontal();
                }
                if (GUILayout.Button("Gravar semana"))
                {
                    cal.semanas.RemoveAll(x => x.semana == w);
                    var s = new DesafioSemana { semana = w, voltas = voltas };
                    for (int i = 0; i < Desafios.Dias; i++) s.pistas.Add(new DesafioPista { pista = ids[sel[i]], trilho = t2[i] ? 2 : 1 });
                    cal.semanas.Add(s);
                    GravarCal(cal);
                    Debug.Log($"Desafios: semana {Desafios.Mostra(w)} gravada.");
                    Close();
                }
            }
        }

        // ---------- análise de uma pista ----------

        public class Info
        {
            public bool fecha; public int faixas; public float comprimento; public int cruz;
            public List<string> destaques = new List<string>();
            public float volta = -1f, voltaA = -1f, voltaB = -1f;     // IA 150: melhor, e por paridade (ímpar de cruzamentos)
            public bool completou;
            public bool fundoSai = true;      // no fundo (gatilho 100% sempre) o carro sai da pista: a pista pede dosar
            public float fundoT = -1f;        // quando saiu no fundo (s); -1 = completou 3 voltas sem sair
        }

        static readonly string[] Prioridade = { "loop", "parafuso", "muro", "salto", "fechada", "cruzamento", "ponte", "curva em C", "inclinada" };

        public static Info AnalisarPista(TrackSave s, bool ia = false, int laneStart = 0)
        {
            var r = new Info { faixas = s.Faixas };
            List<Segment> segs;
            try { segs = TrackLayout.Build(s.Origin, s.Pieces(), s.Tail, s.StartZ); r.fecha = TrackLayout.Analyze(s.Origin, segs, s.Tail, s.Faixas).closed; }
            catch { return r; }
            var set = new HashSet<string>();
            foreach (var g in segs)
            {
                var d = g.def;
                r.comprimento += d.CenterLength;
                if (d.IsLoop) set.Add("loop");
                if (d.Twist == 2) set.Add("parafuso");
                if (d.Twist == 1) set.Add("muro");
                if (d.IsJump) set.Add("salto");
                if (d.IsFunnel) set.Add("fechada");
                if (d.IsCross) { set.Add("cruzamento"); r.cruz++; }
                if (g.zIn > 0 || g.zOut > 0) set.Add("ponte");
                if (d.IsC) set.Add("curva em C");
                if (d.Banked) set.Add("inclinada");
            }
            foreach (var p in Prioridade) if (set.Contains(p)) r.destaques.Add(p);
            if (!ia || !r.fecha || s.Faixas != 2) return r;
            // IA de qualidade 150 na base do desafio, 4 voltas, largando no trilho da pista.
            UnityEngine.Random.InitState(7);
            var sim = new RaceSim(Desafios.Base(new RaceSettings()));
            sim.set.laps = 4;
            sim.SetTrack(segs, true, 2);
            sim.laneMap = new[] { laneStart };
            for (int k = 0; k < sim.N; k++) { sim.present[k] = k == 0; sim.aiSkill[k] = k == 0 ? 150 : 0; }
            int laps = 0; float best = -1f, a = -1f, b = -1f;
            sim.LapDone += (k, lap) =>
            {
                if (k != 0) return;
                bool par = sim.cars[0].laps % 2 == 1;   // laps já conta esta volta: 1 na 1ª (começa no trilho da largada)
                if (best < 0f || lap < best) best = lap;
                if (par) { if (a < 0f || lap < a) a = lap; } else { if (b < 0f || lap < b) b = lap; }
            };
            sim.StartRace();
            for (int i = 0; i < 60 * 600 && sim.phase != RaceSim.Phase.Done; i++) sim.Step(1f / 60f);
            laps = sim.cars[0].laps;
            r.completou = sim.phase == RaceSim.Phase.Done && laps >= 4;
            r.volta = best; r.voltaA = a; r.voltaB = b;
            // No fundo: gatilho em 100% o tempo todo, 3 voltas. Se não sai, a pista não pede nada do piloto.
            var f = new RaceSim(Desafios.Base(new RaceSettings()));
            f.set.laps = 3;
            f.SetTrack(segs, true, 2);
            f.laneMap = new[] { laneStart };
            for (int k = 0; k < f.N; k++) { f.present[k] = k == 0; f.aiSkill[k] = 0; }
            f.StartRace();
            r.fundoSai = false;
            for (int i = 0; i < 60 * 300 && f.phase != RaceSim.Phase.Done; i++)
            {
                f.cars[0].held = true; f.cars[0].gas = 1f;
                f.Step(1f / 60f);
                if (f.cars[0].offs > 0) { r.fundoSai = true; r.fundoT = f.t; break; }
            }
            return r;
        }

        // ---------- conferir ----------

        [MenuItem("Autorama/Desafios/Conferir calendário")]
        static void MenuConferir()
        {
            var (txt, erros) = Conferir();
            if (erros > 0) Debug.LogError(txt); else Debug.Log(txt);
        }

        // Confere as pistas, as semanas (7 pistas, variedade, IA) e lista as próximas 8. script eval: Conferir().txt
        public static (string txt, int erros) Conferir(bool ia = true)
        {
            var sb = new StringBuilder("Desafios · conferência\n");
            int erros = 0, avisos = 0;
            void Erro(string s) { erros++; sb.AppendLine("ERRO  " + s); }
            void Aviso(string s) { avisos++; sb.AppendLine("aviso " + s); }
            var cal = LerCal();
            var infos = new Dictionary<string, Info>();
            Info InfoDe(string id, int lane)
            {
                string key = id + ":" + lane;
                if (infos.TryGetValue(key, out var i)) return i;
                var s = LerPista(id);
                i = s == null ? null : AnalisarPista(s, ia, lane);
                infos[key] = i;
                return i;
            }
            var vistas = new HashSet<string>();
            string antes = null;
            foreach (var w in cal.semanas.OrderBy(x => x.semana))
            {
                if (!vistas.Add(w.semana)) Erro($"{w.semana}: semana repetida");
                if (antes != null && Desafios.Deslocada(antes, 1) != w.semana) Aviso($"buraco entre {antes} e {w.semana} (cai no rodízio)");
                antes = w.semana;
                if (w.pistas.Count != Desafios.Dias) { Erro($"{w.semana}: {w.pistas.Count} pistas (precisa de 7)"); continue; }
                var ids = new HashSet<string>();
                var principais = new List<string>();
                int cruz = 0, loop = 0, salto = 0; float soma = 0f; int n = 0;
                sb.AppendLine($"— {Desafios.Mostra(w.semana)}");
                for (int d = 0; d < Desafios.Dias; d++)
                {
                    var p = w.pistas[d];
                    if (!ids.Add(p.pista)) Erro($"{w.semana}: pista {p.pista} repetida na semana");
                    var i = InfoDe(p.pista, Mathf.Clamp(p.trilho, 1, 2) - 1);
                    if (i == null) { Erro($"{w.semana} {d + 1}: pista {p.pista} não existe"); continue; }
                    if (i.faixas != 2) Erro($"{p.pista}: {i.faixas} faixas (precisa de 2)");
                    if (!i.fecha) Erro($"{p.pista}: não fecha o circuito");
                    if (i.destaques.Count == 0) Erro($"{p.pista}: sem destaque (loop, salto, cruzamento…)");
                    else principais.Add(i.destaques[0]);
                    if (i.cruz > 0) cruz++;
                    if (i.destaques.Contains("loop") || i.destaques.Contains("parafuso")) loop++;
                    if (i.destaques.Contains("salto")) salto++;
                    if (ia)
                    {
                        if (!i.completou) Erro($"{p.pista}: a IA 150 não completou 4 voltas");
                        if (!i.fundoSai) Erro($"{p.pista}: no fundo (gatilho 100% sempre) o carro não sai da pista");
                        else if (d == Sexta) { if (i.volta < LongaMin || i.volta > LongaMax) (string.CompareOrdinal(w.semana, Desafios.Semana(DateTime.UtcNow)) > 0 ? (Action<string>)Erro : Aviso)($"{p.pista}: sexta pede pista longa, volta da IA {i.volta:0.00} s (fora de {LongaMin:0} a {LongaMax:0} s)"); }
                        else if (i.volta < 3f || i.volta > 15f) Aviso($"{p.pista}: volta da IA {i.volta:0.00} s (fora de 3 a 15 s)");
                        if (i.volta > 0f) { soma += i.volta; n++; }
                    }
                    string par = i.cruz % 2 == 1 && i.voltaA > 0f ? $" · voltas {i.voltaA:0.00}/{i.voltaB:0.00}" : "";
                    sb.AppendLine($"  {d + 1} {p.pista,-22} {i.comprimento,6:0.0} cél · {string.Join(", ", i.destaques)}{(ia ? $" · IA {i.volta:0.00} s" : "")}{par}");
                }
                if (cruz < 2) Aviso($"{w.semana}: {cruz} pistas com cruzamento (pede 2)");
                if (loop < 1) Aviso($"{w.semana}: sem loop nem parafuso");
                if (salto < 1) Aviso($"{w.semana}: sem salto");
                var rep = principais.Where(x => x != "cruzamento" && x != "inclinada").GroupBy(x => x).Where(g => g.Count() > 1).Select(g => $"{g.Key} ×{g.Count()}").ToList();
                if (rep.Count > 0) Aviso($"{w.semana}: destaque principal repetido ({string.Join(", ", rep)})");
                if (n > 0) sb.AppendLine($"  média da IA: {soma / n:0.00} s");
            }
            sb.AppendLine("— próximas 8 semanas");
            string s0 = Desafios.Semana(DateTime.UtcNow);
            for (int k = 0; k < 8; k++, s0 = Desafios.Deslocada(s0, 1))
                sb.AppendLine($"  {Desafios.Mostra(s0)}: {(cal.semanas.Exists(x => x.semana == s0 && x.pistas.Count == 7) ? "calendário" : "rodízio")}");
            sb.Insert(0, $"{erros} erros, {avisos} avisos\n");
            return (sb.ToString(), erros);
        }

        // ---------- chaves ----------

        [Serializable] class Chave { public string mod, exp, d, p, q, dp, dq, iq; }

        [MenuItem("Autorama/Desafios/Gerar chaves")]
        static void MenuChaves() => Debug.Log(GerarChaves());

        // Uma vez só: cria o par RSA-2048, guarda a privada fora do projeto e escreve a pública no DesafioEntrega.cs.
        public static string GerarChaves()
        {
            if (File.Exists(ChavePath)) return "Desafios: a chave privada já existe em " + ChavePath + " (nada feito).";
            using var rsa = new RSACryptoServiceProvider(2048);     // o Mono ignora KeySize depois de criar
            var k = rsa.ExportParameters(true);
            if (k.Modulus.Length < 256) return "Desafios: a chave saiu menor que 2048 bits (nada gravado).";
            string B(byte[] b) => Convert.ToBase64String(b);
            var c = new Chave { mod = B(k.Modulus), exp = B(k.Exponent), d = B(k.D), p = B(k.P), q = B(k.Q), dp = B(k.DP), dq = B(k.DQ), iq = B(k.InverseQ) };
            Directory.CreateDirectory(Path.GetDirectoryName(ChavePath));
            File.WriteAllText(ChavePath, JsonUtility.ToJson(c));
            string src = Path.Combine(Application.dataPath, "Autorama/Scripts/Core/DesafioEntrega.cs");
            var txt = File.ReadAllText(src);
            txt = System.Text.RegularExpressions.Regex.Replace(txt, "public const string Modulo = \"[^\"]*\";", $"public const string Modulo = \"{c.mod}\";");
            txt = System.Text.RegularExpressions.Regex.Replace(txt, "public const string Expoente = \"[^\"]*\";", $"public const string Expoente = \"{c.exp}\";");
            File.WriteAllText(src, txt);
            AssetDatabase.Refresh();
            return "Desafios: chave privada em " + ChavePath + ". FAÇA BACKUP dela (sem ela não dá para publicar). A pública foi escrita no DesafioEntrega.cs.";
        }

        static RSA Privada()
        {
            if (!File.Exists(ChavePath)) return null;
            var c = JsonUtility.FromJson<Chave>(File.ReadAllText(ChavePath));
            byte[] F(string s) => Convert.FromBase64String(s);
            var rsa = RSA.Create();
            rsa.ImportParameters(new RSAParameters { Modulus = F(c.mod), Exponent = F(c.exp), D = F(c.d), P = F(c.p), Q = F(c.q), DP = F(c.dp), DQ = F(c.dq), InverseQ = F(c.iq) });
            return rsa;
        }

        public static string Assinar(string dados, RSA rsa) => Convert.ToBase64String(rsa.SignData(Encoding.UTF8.GetBytes(dados), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));

        // ---------- publicar ----------

        [MenuItem("Autorama/Desafios/Publicar…")]
        static void MenuPublicar()
        {
            string pasta = EditorUtility.OpenFolderPanel("Pasta do repositório autorama-desafios", Saida, "");
            if (string.IsNullOrEmpty(pasta)) return;
            Saida = pasta;
            var r = Publicar();
            if (r.StartsWith("ERRO")) Debug.LogError(r); else Debug.Log(r);
        }

        [Serializable] class PagPista { public string id, nome, autor, svg, board; public int trilho, minimo; public float comprimento, ia; public List<string> destaques; }
        [Serializable] class PagSemana { public string semana, inicio, geral; public int voltas, gratis, preco; public List<PagPista> pistas = new List<PagPista>(); }
        [Serializable] class Pagina { public long gerado; public List<PagSemana> semanas = new List<PagSemana>(); }

        // Monta o pacote das semanas da atual em diante, assina, confere e grava em Saida, com a vitrine (pagina.json e
        // pistas/<id>.svg). Não faz commit. script eval: Publicar()
        // trocarAberta: deixa mudar a semana em andamento (só enquanto ninguém joga, ex.: antes do lançamento).
        public static string Publicar(bool conferir = true, bool trocarAberta = false)
        {
            if (string.IsNullOrEmpty(DesafioEntrega.Modulo)) return "ERRO: sem chave pública. Rode Autorama > Desafios > Gerar chaves.";
            using var rsa = Privada();
            if (rsa == null) return "ERRO: sem a chave privada em " + ChavePath;
            if (conferir) { var (txt, erros) = Conferir(); if (erros > 0) return "ERRO: a conferência achou erros.\n" + txt; }
            if (!Directory.Exists(Saida)) return "ERRO: pasta de publicação não existe: " + Saida;
            var cal = LerCal();
            string atual = Desafios.Semana(DateTime.UtcNow);
            var pk = new DesafioPacote { versao = Desafios.Versao, gerado = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };
            // Da semana atual em diante, mais as PagaSemanas fechadas (o histórico e o prêmio precisam dos placares delas).
            string desde = Desafios.Deslocada(atual, -Desafios.PagaSemanas);
            foreach (var w in cal.semanas.OrderBy(x => x.semana)) if (string.CompareOrdinal(w.semana, desde) >= 0 && w.pistas.Count == Desafios.Dias) pk.semanas.Add(w);
            if (!pk.semanas.Exists(w => string.CompareOrdinal(w.semana, atual) >= 0)) return "ERRO: nenhuma semana da atual em diante no calendário.";
            var usadas = new SortedSet<string>(pk.semanas.SelectMany(w => w.pistas.Select(p => p.pista)), StringComparer.Ordinal);
            foreach (var id in usadas) pk.pistas.Add(new DesafioPistaJson { id = id, json = LerPista(id).ToJson(false) });

            // Semana já aberta não muda: compara com o último publicado.
            string destino = Path.Combine(Saida, "desafios.json");
            if (File.Exists(destino) && !trocarAberta)
            {
                var velho = DesafioEntrega.Abrir(File.ReadAllText(destino), out _);
                if (velho != null)
                {
                    var vp = velho.pistas.ToDictionary(x => x.id, x => x.json);
                    foreach (var w in velho.semanas.Where(x => string.CompareOrdinal(x.semana, atual) <= 0))
                    {
                        var nova = pk.semanas.Find(x => x.semana == w.semana);
                        if (nova == null) continue;
                        if (Mathf.Max(w.voltas, 0) != Mathf.Max(nova.voltas, 0)) return $"ERRO: a semana {w.semana} já está aberta e as voltas por bateria mudaram ({w.voltas} → {nova.voltas}).";
                        for (int d = 0; d < Desafios.Dias; d++)
                        {
                            var a = w.pistas[d]; var b = nova.pistas[d];
                            if (a.pista != b.pista || a.trilho != b.trilho || vp[a.pista] != pk.pistas.Find(x => x.id == b.pista).json)
                                return $"ERRO: a semana {w.semana} já está aberta e mudou no dia {d + 1} ({a.pista} → {b.pista}).";
                        }
                    }
                }
            }

            string dados = JsonUtility.ToJson(pk);
            var env = new DesafioEnvelope { dados = dados, assinatura = Assinar(dados, rsa) };
            string envJson = JsonUtility.ToJson(env);
            if (DesafioEntrega.Abrir(envJson, out var e) == null) return "ERRO: o pacote não passou na conferência do jogo: " + e;
            File.WriteAllText(destino, envJson);

            // Vitrine: um SVG por pista e o pagina.json para o index.html.
            Directory.CreateDirectory(Path.Combine(Saida, "pistas"));
            var pag = new Pagina { gerado = pk.gerado };
            // Da semana passada em diante: a passada fica para o resultado final no site (placares.json, seção 107).
            foreach (var w in pk.semanas.Where(x => string.CompareOrdinal(x.semana, Desafios.Deslocada(atual, -1)) >= 0))
            {
                var ps = new PagSemana { semana = w.semana, geral = DesafioBoard.GeralBoard(w.semana), inicio = Desafios.Inicio(w.semana).ToString("yyyy-MM-dd"), voltas = w.voltas > 0 ? w.voltas : Desafios.VoltasBateria, gratis = Desafios.BateriasGratis, preco = Desafios.PrecoBateria };
                for (int dd = 0; dd < w.pistas.Count; dd++)
                {
                    var p = w.pistas[dd];
                    var s = LerPista(p.pista);
                    var dia = new DesafioDia { semana = w.semana, dia = dd, id = p.pista, pista = s, hash = Champ.TrackHash(s), odd = Champ.CrossCount(s) % 2 == 1, zera = p.zera };
                    var i = AnalisarPista(s, true, Mathf.Clamp(p.trilho, 1, 2) - 1);
                    File.WriteAllText(Path.Combine(Saida, "pistas", p.pista + ".svg"), Svg(s, Mathf.Clamp(p.trilho, 1, 2) - 1));
                    ps.pistas.Add(new PagPista { id = p.pista, nome = s.nome, autor = s.autor, svg = "pistas/" + p.pista + ".svg", board = dia.Board, minimo = Mathf.RoundToInt(Desafios.VoltaMinima(dia) * 1000f), trilho = Mathf.Clamp(p.trilho, 1, 2), comprimento = Mathf.Round(i.comprimento * 10f) / 10f, ia = Mathf.Round(i.volta * 100f) / 100f, destaques = i.destaques });
                }
                pag.semanas.Add(ps);
            }
            File.WriteAllText(Path.Combine(Saida, "pagina.json"), JsonUtility.ToJson(pag, true));
            int frente = pk.semanas.Count(w => string.CompareOrdinal(w.semana, atual) >= 0);
            return $"Desafios publicados em {Saida}: {pk.semanas.Count} semanas ({pk.semanas[0].semana} a {pk.semanas[pk.semanas.Count - 1].semana}), {pk.pistas.Count} pistas."
                   + (frente < 4 ? $"\naviso: só {frente} semanas à frente (o ideal é 4 ou mais)." : "")
                   + $"\nAgora envie:\n  cd \"{Saida}\"\n  git add -A\n  git commit -m \"Desafios: {pk.semanas[0].semana} a {pk.semanas[pk.semanas.Count - 1].semana}\"\n  git push";
        }

        // ---------- desenho da pista (vitrine) ----------

        static string F(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);

        // Vista de cima: a fita da pista (as pontes por cima, mais claras), os dois trilhos, a largada xadrez e os
        // destaques marcados em cor.
        public static string Svg(TrackSave s, int trilho = 0)
        {
            var segs = TrackLayout.Build(s.Origin, s.Pieces(), s.Tail, s.StartZ);
            var a = TrackLayout.Analyze(s.Origin, segs, s.Tail, s.Faixas);
            const float pad = 1.2f, u = 20f;     // px por célula
            float x0 = a.bounds.xMin - pad, y0 = a.bounds.yMin - pad, w = a.bounds.width + 2 * pad, h = a.bounds.height + 2 * pad;
            string X(Vector2 p) => F((p.x - x0) * u);
            string Y(Vector2 p) => F((y0 + h - p.y) * u);
            string Path_(Segment g, float off)
            {
                var sb = new StringBuilder();
                int n = Mathf.Max(2, Mathf.CeilToInt(g.def.CenterLength / 0.25f));
                for (int j = 0; j <= n; j++)
                {
                    var q = TrackMath.PoseAt(g.a, g.def, g.piece.dir, j / (float)n);
                    var p = TrackMath.Offset(q, off);
                    sb.Append(j == 0 ? "M" : "L").Append(X(p)).Append(' ').Append(Y(p)).Append(' ');
                }
                return sb.ToString();
            }
            string Cor(PieceDef d) => d.IsLoop ? "#c478ff" : d.Twist > 0 ? "#f07a3a" : d.IsJump ? "#f5c21b" : d.IsFunnel ? "#19b5c9" : d.IsCross ? "#3dbe74" : null;
            var o = new StringBuilder();
            o.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {F(w * u)} {F(h * u)}\" width=\"{F(w * u)}\" height=\"{F(h * u)}\">");
            o.Append($"<rect width=\"100%\" height=\"100%\" rx=\"{F(u * 0.6f)}\" fill=\"#18201c\"/>");
            // Grade da mesa, discreta.
            o.Append("<g stroke=\"#202a25\" stroke-width=\"1\">");
            for (float gx = Mathf.Ceil(x0); gx < x0 + w; gx++) o.Append($"<line x1=\"{F((gx - x0) * u)}\" y1=\"0\" x2=\"{F((gx - x0) * u)}\" y2=\"{F(h * u)}\"/>");
            for (float gy = Mathf.Ceil(y0); gy < y0 + h; gy++) o.Append($"<line x1=\"0\" y1=\"{F((gy - y0) * u)}\" x2=\"{F(w * u)}\" y2=\"{F((gy - y0) * u)}\"/>");
            o.Append("</g>");
            // Do chão para o alto: o que está em cima é desenhado por último.
            foreach (var g in segs.OrderBy(g => g.zIn + g.zOut))
            {
                string c = g.def.CenterLength > 0f ? Path_(g, 0f) : "";
                bool alto = g.zIn > 0 || g.zOut > 0;
                if (alto) o.Append($"<path d=\"{c}\" fill=\"none\" stroke=\"#000\" stroke-opacity=\".45\" stroke-width=\"{F(u * 1.25f)}\" stroke-linecap=\"butt\"/>");
                o.Append($"<path d=\"{c}\" fill=\"none\" stroke=\"{(alto ? "#56645c" : "#3a4640")}\" stroke-width=\"{F(u * 1f)}\" stroke-linecap=\"butt\"/>");
                var hc = Cor(g.def);
                if (hc != null) o.Append($"<path d=\"{c}\" fill=\"none\" stroke=\"{hc}\" stroke-opacity=\".55\" stroke-width=\"{F(u * 1f)}\" stroke-linecap=\"butt\"/>");
                o.Append($"<path d=\"{Path_(g, -0.25f)}\" fill=\"none\" stroke=\"#f04a3f\" stroke-width=\"{F(u * 0.07f)}\"/>");
                o.Append($"<path d=\"{Path_(g, 0.25f)}\" fill=\"none\" stroke=\"#5089f2\" stroke-width=\"{F(u * 0.07f)}\"/>");
                if (g.def.IsLoop)
                {
                    var q = TrackMath.PoseAt(g.a, g.def, g.piece.dir, 0.5f);
                    o.Append($"<circle cx=\"{X(q.pos)}\" cy=\"{Y(q.pos)}\" r=\"{F(u * 0.9f)}\" fill=\"none\" stroke=\"#c478ff\" stroke-width=\"{F(u * 0.18f)}\"/>");
                }
            }
            // Largada: faixa xadrez atravessando a pista no começo da primeira peça.
            var st = segs[0].a;
            var n0 = TrackMath.Offset(st, 0.5f); var n1 = TrackMath.Offset(st, -0.5f);
            o.Append($"<line x1=\"{X(n0)}\" y1=\"{Y(n0)}\" x2=\"{X(n1)}\" y2=\"{Y(n1)}\" stroke=\"#fff\" stroke-width=\"{F(u * 0.3f)}\" stroke-dasharray=\"{F(u * 0.15f)} {F(u * 0.15f)}\"/>");
            var lp = TrackMath.Offset(st, trilho == 0 ? -0.25f : 0.25f);
            o.Append($"<circle cx=\"{X(lp)}\" cy=\"{Y(lp)}\" r=\"{F(u * 0.22f)}\" fill=\"{(trilho == 0 ? "#f04a3f" : "#5089f2")}\" stroke=\"#fff\" stroke-width=\"2\"/>");
            o.Append("</svg>");
            return o.ToString();
        }
    }
}
