using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace Autorama
{
    // O pacote publicado dos desafios (seção 107.2): calendário + pistas, assinado com RSA-SHA256, num arquivo estático
    // no GitHub Pages. O jogo baixa ao entrar no modo, confere com a chave pública daqui e guarda a última cópia válida.
    [Serializable] public class DesafioPistaJson { public string id; public string json; }

    [Serializable]
    public class DesafioPacote
    {
        public int versao = 1;
        public long gerado;                                              // Unix ms da publicação; nunca volta para trás
        public List<DesafioSemana> semanas = new List<DesafioSemana>();
        public List<DesafioPistaJson> pistas = new List<DesafioPistaJson>();
    }

    [Serializable] public class DesafioEnvelope { public string dados; public string assinatura; }

    public static class DesafioEntrega
    {
        public const string Url = "https://andrescapinelli.github.io/autorama-desafios/desafios.json";
        // Chave pública RSA-2048 (menu Autorama > Desafios > Gerar chaves): módulo e expoente em Base64.
        public const string Modulo = "jz86M0kxEq9siqaRb90wEBqOOO2KCXdhB65CkGLwUVp9zTFBGoFRzH+oh5JECoOtwIW4MjzS+tkbeEMpkB9AKcvxswsePoM5GmTr4CRawfksoVzkGJlII67jVLCjFPhxQgrXE867khTB1HEyGwhQ/NsHYOSYinoktHDV5dST29nfp++Pcz6OkziKskVD6o55mC62E4/IgS7apmUiSZnQ/7nzg5WquuIBCE/EVP394OLlVYd0N0timfu2fRzUw5Z9OE2ldsQJ4pcKalXpH/TxNi4EqdN0qV/86eXW5RJo2dTe4wt041a/aY2z2XVvclzua8DvJdzHGEWEtdG9Wo0Y3Q==";
        public const string Expoente = "AQAB";

        public static DesafioPacote Pacote { get; private set; }
        public static bool Baixando { get; private set; }
        public static bool Baixou { get; private set; }             // já tentou nesta sessão
        public static string Erro { get; private set; } = "";
        public static int Version { get; private set; }

        static readonly Dictionary<string, string> jsons = new Dictionary<string, string>();
        static string CopiaPath => Path.Combine(TrackLibrary.Root, "desafios", "publicado.json");
        static bool copiaLida;

        public static string Pista(string id)
        {
            if (!copiaLida) CarregarCopia();
            return id != null && jsons.TryGetValue(id, out var j) ? j : null;
        }

        public static bool Conferir(string dados, string assinatura, string modulo = Modulo, string expoente = Expoente)
        {
            if (string.IsNullOrEmpty(modulo) || string.IsNullOrEmpty(dados) || string.IsNullOrEmpty(assinatura)) return false;
            try
            {
                using var rsa = RSA.Create();
                rsa.ImportParameters(new RSAParameters { Modulus = Convert.FromBase64String(modulo), Exponent = Convert.FromBase64String(expoente) });
                return rsa.VerifyData(Encoding.UTF8.GetBytes(dados), Convert.FromBase64String(assinatura), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            }
            catch { return false; }
        }

        // Lê e confere um envelope; devolve o pacote se for válido e completo, senão null (com o motivo em erro).
        public static DesafioPacote Abrir(string envelopeJson, out string erro, string modulo = Modulo)
        {
            erro = "";
            DesafioEnvelope env;
            try { env = JsonUtility.FromJson<DesafioEnvelope>(envelopeJson); } catch { erro = "arquivo ilegível"; return null; }
            if (env == null || !Conferir(env.dados, env.assinatura, modulo)) { erro = "assinatura inválida"; return null; }
            DesafioPacote p;
            try { p = JsonUtility.FromJson<DesafioPacote>(env.dados); } catch { erro = "pacote ilegível"; return null; }
            if (p == null || p.versao > Desafios.Versao) { erro = "versão mais nova que o jogo"; return null; }
            var ids = new HashSet<string>();
            foreach (var x in p.pistas) ids.Add(x.id);
            foreach (var w in p.semanas)
            {
                if (w.pistas.Count != Desafios.Dias) { erro = $"semana {w.semana} sem 7 pistas"; return null; }
                foreach (var x in w.pistas) if (!ids.Contains(x.pista)) { erro = $"pista {x.pista} faltando"; return null; }
            }
            return p;
        }

        static void Usar(DesafioPacote p)
        {
            Pacote = p;
            jsons.Clear();
            foreach (var x in p.pistas) jsons[x.id] = x.json;
            Desafios.Esquece();
            Version++;
        }

        public static void CarregarCopia()
        {
            copiaLida = true;
            if (!File.Exists(CopiaPath)) return;
            var p = Abrir(File.ReadAllText(CopiaPath), out _);
            if (p != null && (Pacote == null || p.gerado >= Pacote.gerado)) Usar(p);
        }

        // Uma vez por sessão (o modo Desafio chama ao entrar). Sem internet ou com arquivo inválido, fica a cópia.
        public static IEnumerator Baixar()
        {
            if (Baixando || Baixou) yield break;
            if (!copiaLida) CarregarCopia();
            Baixando = true;
            long bucket = (long)((Desafios.Agora() - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMinutes / 10);
            using (var req = UnityWebRequest.Get(Url + "?t=" + bucket))
            {
                req.timeout = 10;
                yield return req.SendWebRequest();
                Baixando = false; Baixou = true;
                if (req.result != UnityWebRequest.Result.Success) { Erro = req.error ?? "falha"; Version++; yield break; }
                var txt = req.downloadHandler.text;
                var p = Abrir(txt, out var e);
                if (p == null) { Erro = e; Debug.LogWarning("Desafios: pacote recusado (" + e + ")"); Version++; yield break; }
                Erro = "";
                if (Pacote != null && p.gerado < Pacote.gerado) { Version++; yield break; }   // mais velho que a cópia: não volta
                Directory.CreateDirectory(Path.GetDirectoryName(CopiaPath));
                File.WriteAllText(CopiaPath, txt);
                Usar(p);
            }
        }

        // Testes: troca o pacote em uso sem arquivo.
        public static void UsarParaTeste(DesafioPacote p) { copiaLida = true; if (p == null) { Pacote = null; jsons.Clear(); Desafios.Esquece(); } else Usar(p); }
    }
}
