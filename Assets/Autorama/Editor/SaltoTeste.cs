using System.Text;
using UnityEngine;

namespace Autorama
{
    // Voo do salto por número de faixas (seção 106 do guia): altura acima da decolagem (no mundo), tempo no ar e quedas no vão.
    // script eval 'return Autorama.SaltoTeste.Run("global-1", 100);'  (skill 0 = acelerador no fundo)
    public static class SaltoTeste
    {
        public static string Run(string pista, int skill, int laps = 5, bool native = false)
        {
            var sb = new StringBuilder(pista + " ia " + skill);
            foreach (int f in native ? new[] { Career.Track(pista).Faixas } : new[] { 2, 4, 6, 8 })
            {
                var t = Career.Track(pista);
                t.faixas = f;
                var segs = TrackLayout.Build(t.Origin, t.Pieces(), t.Tail, t.StartZ);
                Random.InitState(99);
                var sim = new RaceSim(new RaceSettings { laps = laps, collide = false, turbo = false });
                sim.SetTrack(segs, true, t.Faixas);
                for (int k = 0; k < sim.N; k++) { sim.present[k] = k == 0; sim.aiSkill[k] = k == 0 ? skill : 0; }
                sim.StartRace();
                float apex = 0f, y0 = 0f, airT = 0f, maxAir = 0f; int jumps = 0, holes = 0; bool was = false;
                for (int i = 0; i < 60 * 900 && sim.phase != RaceSim.Phase.Done; i++)
                {
                    var c = sim.cars[0];
                    if (skill == 0) { c.held = true; c.gas = 1f; }
                    sim.Step(1f / 60f);
                    if (c.air && !was) { y0 = c.airY; airT = 0f; jumps++; }
                    if (c.air) { apex = Mathf.Max(apex, c.airY - y0); airT += 1f / 60f; maxAir = Mathf.Max(maxAir, airT); }
                    if (was && !c.air && c.mode == CarMode.Off) holes++;
                    was = c.air;
                }
                var cr = sim.cars[0];
                sb.Append($"\n f{f}: saltos {jumps} · altura máx {apex:0.00} · no ar {maxAir:0.00} s · no vão {holes} · saídas {cr.offs} · volta {(cr.best ?? -1f):0.00}");
            }
            return sb.ToString();
        }
    }
}
