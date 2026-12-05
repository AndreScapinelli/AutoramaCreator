using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Autorama
{
    // Desafios semanais (seção 107 do guia; docs/desafios.md e desafios-tecnico.md): 7 pistas por semana, uma aberta
    // por dia (segunda 00:00 UTC), melhor volta contra o fantasma do 1º, placar geral pela média. Esta parte é pura:
    // semana ISO, calendário (publicado, cópia ou reserva), rodízio, pontos, detalhes do placar e assinatura.
    [Serializable] public class DesafioPista { public string pista; public int trilho = 1; public int zera; }   // zera > 0: placar e fantasma novos (os tempos de antes ficam de fora)
    [Serializable] public class DesafioSemana { public string semana; public int voltas; public List<DesafioPista> pistas = new List<DesafioPista>(); }   // voltas: por bateria (0 = VoltasBateria)
    [Serializable] public class DesafioCalendario { public int versao = 1; public List<DesafioSemana> semanas = new List<DesafioSemana>(); }

    // A pista de um dia, resolvida.
    public class DesafioDia
    {
        public string semana;      // "2026W49"
        public int dia;            // 0 = segunda … 6 = domingo
        public string id;          // id da pista
        public TrackSave pista;    // null: a pista não abriu (arquivo faltando)
        public int trilho;         // 0 ou 1
        public string hash;        // Champ.TrackHash
        public bool odd;           // número ímpar de cruzamentos: as voltas alternam o trilho
        public int voltas = Desafios.VoltasBateria;   // voltas por bateria (do pacote publicado)
        public int zera;
        public DateTime abre, fecha;
        string Z => zera > 0 ? "-z" + zera : "";
        public string Board => $"desafio-{semana}-{dia + 1}-{hash}{Z}";
        public string GhostKey => $"desafio|{semana}|{dia + 1}|{hash}{Z}";
        public string Nome => pista != null && !string.IsNullOrEmpty(pista.nome) ? pista.nome : id;
    }

    public static class Desafios
    {
        public const int Dias = 7, Versao = 1, PagaSemanas = 8;
        // Baterias (seção 107): por pista, 3 grátis na semana; cada uma a mais custa 500 moedas. Uma bateria tem 5
        // voltas e vale a melhor volta dela. Fora das baterias, treino à vontade, que não vai para o placar.
        public const int BateriasGratis = 3, PrecoBateria = 500, VoltasBateria = 5;
        public static int CustoBateria(int usadas) => usadas < BateriasGratis ? 0 : PrecoBateria;
        public static readonly int[] Premio = { 5000, 3500, 2500, 2000, 1800, 1600, 1400, 1200, 1000, 800 };
        const int Faixa = 10_000_000;                // pontos = (7 − pistas) × Faixa + média em ms
        public const string Reserva = "Desafios/calendario", PistasReserva = "Desafios/pistas/";

        // A base da partida rápida (MM_RULES do servidor.js), sem turbo: volta com turbo não valeria como tempo.
        public const float Vmax = 17f, Grip = 43f, Ramp = 0.5f;
        public static RaceSettings Base(RaceSettings mine) => new RaceSettings
        {
            vmax = Vmax, grip = Grip, ramp = Ramp, collide = false, turbo = false, byTime = false, laps = 999,
            reslotTime = mine.reslotTime, halfGas = mine.halfGas, cameraMode = mine.cameraMode, cameraTarget = 0,
            cameraDistance = mine.cameraDistance, motorSound = mine.motorSound, volume = mine.volume, ghost = true, cars = 1,
            splitScreen = false, carTagMode = mine.carTagMode, narra = false,
        };

        // ---------- tempo ----------

        // A hora dos servidores da Steam (igual para todos; o relógio do PC não muda a semana); sem Steam, o do PC.
        public static Func<DateTime> Agora = () =>
#if !UNITY_IOS
            SteamBoot.Ready ? DateTimeOffset.FromUnixTimeSeconds(Steamworks.SteamUtils.GetServerRealTime()).UtcDateTime :
#endif
            DesafioServidor.Ativo ? DesafioServidor.Agora() : DateTime.UtcNow;     // sem Steam: a hora do servidor (seção 111)

        static readonly DateTime Epoca = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc);   // uma segunda-feira

        public static string Semana(DateTime utc)
        {
            var d = utc.Date;
            var quinta = d.AddDays(3 - ((int)d.DayOfWeek + 6) % 7);
            int w = (quinta.DayOfYear - 1) / 7 + 1;
            return $"{quinta.Year}W{w:00}";
        }

        public static DateTime Inicio(string semana)
        {
            int y = int.Parse(semana.Substring(0, 4)), w = int.Parse(semana.Substring(5));
            var jan4 = new DateTime(y, 1, 4, 0, 0, 0, DateTimeKind.Utc);
            return jan4.AddDays(-(((int)jan4.DayOfWeek + 6) % 7) + (w - 1) * 7);
        }

        public static int Absoluta(string semana) => (int)Math.Floor((Inicio(semana) - Epoca).TotalDays / 7.0);
        public static string Deslocada(string semana, int n) => Semana(Inicio(semana).AddDays(7 * n + 3));
        public static string Mostra(string semana) => semana.Length == 7 ? semana.Substring(0, 4) + "-" + semana.Substring(4) : semana;
        public static int DiasAbertos(DateTime utc) => Mathf.Clamp((int)Math.Floor((utc - Inicio(Semana(utc))).TotalDays) + 1, 1, Dias);

        // ---------- calendário ----------

        static DesafioCalendario reserva;
        static readonly Dictionary<string, TrackSave> pistas = new Dictionary<string, TrackSave>();

        public static DesafioCalendario CalendarioReserva
        {
            get
            {
                if (reserva != null) return reserva;
                var t = Resources.Load<TextAsset>(Reserva);
                reserva = t != null ? JsonUtility.FromJson<DesafioCalendario>(t.text) : null;
                return reserva ??= new DesafioCalendario();
            }
        }

        // O pacote publicado mudou (DesafioEntrega): as pistas guardadas podem ter mudado.
        public static void Esquece() { pistas.Clear(); todas = null; reserva = null; }

        static List<string> todas;
        // Todas as pistas conhecidas (reserva + pacote), em ordem alfabética: a base do rodízio.
        public static List<string> TodasPistas
        {
            get
            {
                if (todas != null) return todas;
                DesafioEntrega.Pista(null);          // lê a cópia publicada antes: ela chama Esquece() e zeraria a lista no meio
                var set = new SortedSet<string>(StringComparer.Ordinal);
                foreach (var w in CalendarioReserva.semanas) foreach (var p in w.pistas) if (!string.IsNullOrEmpty(p.pista)) set.Add(p.pista);
                var pk = DesafioEntrega.Pacote;
                if (pk != null) foreach (var p in pk.pistas) set.Add(p.id);
                var lista = new List<string>();
                foreach (var id in set) { var t = Pista(id); if (t != null && t.Faixas == 2) lista.Add(id); }
                return todas = lista;
            }
        }

        public static TrackSave Pista(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (pistas.TryGetValue(id, out var s)) return s;
            string json = Application.isEditor ? Resources.Load<TextAsset>(PistasReserva + id)?.text : null;
            json ??= DesafioEntrega.Pista(id);
            if (json == null) { var t = Resources.Load<TextAsset>(PistasReserva + id); json = t != null ? t.text : null; }
            try { s = json != null ? TrackSave.FromJson(json) : null; } catch { s = null; }
            if (s != null && s.Faixas != 2) s = null;
            pistas[id] = s;
            return s;
        }

        // A semana no pacote publicado, depois na reserva; null: cai no rodízio.
        public static DesafioSemana SemanaDef(string semana)
        {
            // No Editor vale o calendário do projeto primeiro: é onde as pistas novas são desenhadas e testadas.
            if (Application.isEditor) foreach (var w in CalendarioReserva.semanas) if (w.semana == semana && w.pistas.Count == Dias) return w;
            var pk = DesafioEntrega.Pacote;
            if (pk != null) foreach (var w in pk.semanas) if (w.semana == semana && w.pistas.Count == Dias) return w;
            foreach (var w in CalendarioReserva.semanas) if (w.semana == semana && w.pistas.Count == Dias) return w;
            return null;
        }

        public static DesafioDia[] DaSemana(string semana)
        {
            var def = SemanaDef(semana);
            var all = TodasPistas;
            var ini = Inicio(semana);
            var r = new DesafioDia[Dias];
            for (int d = 0; d < Dias; d++)
            {
                var p = def != null ? def.pistas[d] : all.Count > 0 ? new DesafioPista { pista = all[(int)(((long)Absoluta(semana) * Dias + d) % all.Count + all.Count) % all.Count] } : new DesafioPista();
                var dia = new DesafioDia
                {
                    semana = semana, dia = d, id = p.pista, pista = Pista(p.pista), trilho = Mathf.Clamp(p.trilho, 1, 2) - 1, zera = p.zera,
                    abre = ini.AddDays(d), fecha = ini.AddDays(Dias), voltas = def != null && def.voltas > 0 ? def.voltas : VoltasBateria,
                };
                if (dia.pista != null) { dia.hash = Champ.TrackHash(dia.pista); dia.odd = Champ.CrossCount(dia.pista) % 2 == 1; }
                r[d] = dia;
            }
            return r;
        }

        // ---------- pontos do placar geral ----------

        public static int Pontos(int[] ms)
        {
            int n = 0; long soma = 0;
            for (int i = 0; i < Dias; i++) if (ms[i] > 0) { n++; soma += ms[i]; }
            if (n == 0) return 0;
            return (Dias - n) * Faixa + (int)Math.Round(soma / (double)n, MidpointRounding.AwayFromZero);
        }

        public static (int pistas, int media) DePontos(int p) => (Dias - p / Faixa, p % Faixa);

        // ---------- detalhes das entradas (seção 2.3 da spec técnica) ----------

        public const int DetPista = 16, DetGeral = 17;

        public static int[] PackPista(CarSetup c, int lane, int fnv, int[] sig)
        {
            var d = new int[DetPista];
            d[0] = Versao; d[1] = c.motor; d[2] = c.pneu; d[3] = c.bolha; d[4] = c.chassi; d[5] = c.modelo; d[6] = lane; d[7] = fnv;
            Array.Copy(sig, 0, d, 8, 8);
            return d;
        }

        public static (int versao, CarSetup carro, int lane, int fnv, int[] sig) UnpackPista(int[] d, int n)
        {
            if (n < DetPista) return (0, default, 0, 0, null);
            var sig = new int[8]; Array.Copy(d, 8, sig, 0, 8);
            return (d[0], new CarSetup { motor = d[1], pneu = d[2], bolha = d[3], chassi = d[4], modelo = d[5] }.Clamped, d[6], d[7], sig);
        }

        public static int[] PackGeral(int[] tempos, int[] sig)
        {
            var d = new int[DetGeral];
            int n = 0; foreach (var t in tempos) if (t > 0) n++;
            d[0] = Versao; d[1] = n;
            Array.Copy(tempos, 0, d, 2, Dias);
            Array.Copy(sig, 0, d, 9, 8);
            return d;
        }

        public static (int versao, int n, int[] tempos, int[] sig) UnpackGeral(int[] d, int c)
        {
            if (c < DetGeral) return (0, 0, null, null);
            var t = new int[Dias]; Array.Copy(d, 2, t, 0, Dias);
            var sig = new int[8]; Array.Copy(d, 9, sig, 0, 8);
            return (d[0], d[1], t, sig);
        }

        // ---------- assinatura (o mesmo jeito do Elo.Sign, outra chave) ----------

        static readonly byte[] SignKey = Encoding.UTF8.GetBytes("autorama/desafio/5b9e2c71a04d48f6");

        static string PayloadPista(string semana, int dia, ulong uid, int ms, CarSetup c, int lane, int fnv) =>
            $"p:{semana}:{dia + 1}:{uid}:{ms}:{c.motor},{c.pneu},{c.bolha},{c.chassi}:{lane}:{fnv}";
        static string PayloadGeral(string semana, ulong uid, int pontos, int[] t) =>
            $"g:{semana}:{uid}:{pontos}:{string.Join(",", t)}";

        public static int[] Sign(string payload)
        {
            using var h = new System.Security.Cryptography.HMACSHA256(SignKey);
            var b = h.ComputeHash(Encoding.UTF8.GetBytes(payload));
            var r = new int[8];
            for (int i = 0; i < 8; i++) r[i] = BitConverter.ToInt32(b, i * 4);
            return r;
        }

        static bool Same(int[] a, int[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int x = 0; for (int i = 0; i < a.Length; i++) x |= a[i] ^ b[i];
            return x == 0;
        }

        public static int[] SignPista(string semana, int dia, ulong uid, int ms, CarSetup c, int lane, int fnv) => Sign(PayloadPista(semana, dia, uid, ms, c, lane, fnv));
        public static bool CheckPista(string semana, int dia, ulong uid, int ms, CarSetup c, int lane, int fnv, int[] sig) => Same(sig, SignPista(semana, dia, uid, ms, c, lane, fnv));
        public static int[] SignGeral(string semana, ulong uid, int pontos, int[] t) => Sign(PayloadGeral(semana, uid, pontos, t));
        public static bool CheckGeral(string semana, ulong uid, int pontos, int[] t, int[] sig) => Same(sig, SignGeral(semana, uid, pontos, t));

        public static int Fnv(string s)
        {
            uint h = 2166136261;
            if (s != null) foreach (char ch in s) { h ^= ch; h *= 16777619; }
            return (int)h;
        }

        // ---------- volta mínima (seção 8.4) ----------

        static readonly Dictionary<string, float> minimas = new Dictionary<string, float>();

        // O trilho mais curto inteiro na velocidade máxima possível (a melhor final do ajuste), com folga: barra só o impossível.
        public static float VoltaMinima(DesafioDia d)
        {
            if (d?.pista == null) return 0f;
            if (minimas.TryGetValue(d.hash, out var m)) return m;
            var s = d.pista;
            var segs = TrackLayout.Build(s.Origin, s.Pieces(), s.Tail, s.StartZ);
            var sim = new RaceSim(new RaceSettings());
            sim.SetTrack(segs, true, 2);
            float lap = float.MaxValue;
            for (int k = 0; k < sim.N; k++) lap = Mathf.Min(lap, sim.PathOf(k).Total / (d.odd ? 2f : 1f));
            float top = 0f;
            for (int a = 0; a < 3; a++) for (int b = 0; b < 3; b++) for (int c = 0; c < 4; c++)
                top = Mathf.Max(top, new CarSetup { motor = a, pneu = b, bolha = c }.Top);
            m = lap / (Vmax * sim.Speed * top) * 0.85f;
            minimas[d.hash] = m;
            return m;
        }

        // ---------- texto ----------

        public static string Ms(int ms) => ms <= 0 ? "—" : RaceController.Fmt(ms / 1000f, 3);     // milésimos: o placar guarda ms
        public static string[] DiaCurto => new[] { L.T("Seg"), L.T("Ter"), L.T("Qua"), L.T("Qui"), L.T("Sex"), L.T("Sáb"), L.T("Dom") };

        public static string Falta(TimeSpan t)
        {
            if (t.TotalSeconds < 0) t = TimeSpan.Zero;
            if (t.TotalDays >= 1) return L.F("{0}d {1}h", (int)t.TotalDays, t.Hours);
            if (t.TotalHours >= 1) return L.F("{0}h {1}min", (int)t.TotalHours, t.Minutes);
            return L.F("{0}min {1}s", t.Minutes, t.Seconds);
        }
    }
}
