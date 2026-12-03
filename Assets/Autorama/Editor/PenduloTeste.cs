using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Autorama
{
    // Teste do pêndulo da derrapagem (seção 108 do guia): S de curva plana para a direita e inclinada para a esquerda.
    // script eval 'return Autorama.PenduloTeste.Run();'
    public static class PenduloTeste
    {
        const float Dt = 1f / 60f;

        public static TrackSave S(bool inclinada = true) => PecasTeste.Fecha(new[]
        {
            new TrackPiece("reta-comprida"), new TrackPiece("curva-longa", 1), new TrackPiece("curva-longa", 1),
            new TrackPiece(inclinada ? "curva-longa-inclinada" : "curva-longa", -1), new TrackPiece(inclinada ? "curva-longa-inclinada" : "curva-longa", -1),
            new TrackPiece("reta-curta"),
        }, 2, out _);

        public static string Run()
        {
            var t = S();
            var segs = TrackLayout.Build(t.Origin, t.Pieces(), t.Tail, t.StartZ);
            var sb = new StringBuilder();
            foreach (int lane in new[] { 0, 1 })
            {
                sb.Append($"trilho {lane}\n");
                foreach (float e in new[] { 0.95f, 1.0f, 1.05f, 1.1f })
                {
                    sb.Append($"  entra {e:0.00}× limite:");
                    foreach (float d in new[] { 0f, 0.5f, 1f, 2f })
                        sb.Append($"  fundo a {d:0.0}: {Saida(segs, lane, e, d)}");
                    sb.Append('\n');
                }
            }
            return sb.ToString();
        }

        // O carro entra na curva plana a `e` × o limite dela, segura essa velocidade e afunda o gatilho a `d` células
        // do fim da plana. Devolve "X" (saiu) ou a maior derrapagem na inclinada.
        static string Saida(List<Segment> segs, int lane, float e, float d)
        {
            var rs = new RaceSettings { laps = 100, collide = false, turbo = false };
            var sim = new RaceSim(rs);
            sim.SetTrack(segs, true, 2);
            for (int k = 0; k < sim.N; k++) sim.present[k] = k == lane;
            sim.Mirror(RaceSim.Phase.Running, 0f, -1);
            var P = sim.PathOf(lane);
            float flat0 = -1f, flat1 = -1f, bank1 = -1f, k0 = 0f;
            for (float s = 0f; s < P.Total; s += 0.01f)
            {
                var q = P.At(s);
                if (q.piece == 2 || q.piece == 3) { if (flat0 < 0f) { flat0 = s; k0 = Mathf.Abs(q.k); } flat1 = s; }
                if (q.piece == 4 || q.piece == 5) bank1 = s;
            }
            float top = rs.vmax * sim.Speed;
            float lim = CarSetup.CurveV(rs.grip * sim.G, k0, 0f, top);
            var c = sim.cars[lane];
            c.s = flat0 - 0.05f; c.v = e * lim; c.held = true; c.gas = c.v / top; c.T = c.gas; c.hold = c.gas * rs.ramp;
            float max = 0f;
            for (int i = 0; i < 60 * 20; i++)
            {
                if (c.s >= flat1 - d) c.gas = 1f;
                sim.Step(Dt);
                if (c.mode != CarMode.OnSlot) return "X";
                if (c.s > flat1) max = Mathf.Max(max, c.slip);
                if (c.s >= bank1) break;
            }
            return max.ToString("0.00");
        }

        // Tempo de volta do piloto de teste da calibração e a IA, no S inclinado, no S plano e no oito.
        public static string Voltas()
        {
            var sb = new StringBuilder();
            foreach (var (nome, t) in new[] { ("S incl", S()), ("S plano", S(false)), ("oito", TrackSave.Eight()) })
            {
                var segs = TrackLayout.Build(t.Origin, t.Pieces(), t.Tail, t.StartZ);
                sb.Append($"{nome}: piloto {SetupCalib.Drive(segs, 0, new CarSetup()):0.000}/{SetupCalib.Drive(segs, 1, new CarSetup()):0.000}s · ")
                  .Append(PecasTeste.Corre(t, 60, 100, 150, 200)).Append('\n');
            }
            return sb.ToString();
        }
    }
}
