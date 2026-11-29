using System;
using System.IO;
using UnityEngine;

namespace Autorama
{
    // O fantasma de uma pista (seção 55): a melhor volta limpa de gente na corrida livre, com o carro e a física da hora.
    [Serializable]
    public class GhostFile
    {
        public float lap = -1f;
        public long date;
        public int lane;
        public CarSetup carro;
        public float vmax, grip, ramp;
        public string tape;      // CarTape em Base64
        // Desafio semanal (seção 107): o trilho em que a volta começou, a fração da volta em cada amostra da fita (para a
        // diferença no HUD) e se já foi para o placar da Steam. Na corrida livre ficam vazios.
        public int startLane;
        public string frac;
        public bool enviado;
        public bool semFantasma;  // subiu para o placar sem o fantasma anexado; Pendentes tenta de novo
    }

    // fantasmas/<identidade da pista>.json, ao lado de recordes.json.
    public static class GhostStore
    {
        static string Dir => Path.Combine(TrackLibrary.Root, "fantasmas");
        // A identidade do desafio leva "|" (desafio|semana|dia|hash), que não vale em nome de arquivo; a da corrida livre é hex.
        static string PathOf(string hash) => Path.Combine(Dir, hash.Replace('|', '_') + ".json");

        public static GhostFile Load(string hash)
        {
            if (string.IsNullOrEmpty(hash)) return null;
            string p = PathOf(hash);
            if (!File.Exists(p)) return null;
            try { var g = JsonUtility.FromJson<GhostFile>(File.ReadAllText(p)); return g != null && g.lap >= 0f ? g : null; }
            catch (Exception e) { Debug.LogWarning($"Fantasma ilegível ({p}): {e.Message}"); return null; }
        }

        public static GhostFile FromJson(string json)
        {
            try { var g = JsonUtility.FromJson<GhostFile>(json); return g != null && g.lap >= 0f && !string.IsNullOrEmpty(g.tape) ? g : null; }
            catch { return null; }
        }

        public static void Save(string hash, GhostFile g)
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(PathOf(hash), JsonUtility.ToJson(g));
        }
    }
}
