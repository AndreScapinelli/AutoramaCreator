using UnityEngine;

namespace Autorama
{
    // Versão celular (docs/MOBILE.md): em pé, um jogador, sem online. No Editor, PlayerPrefs "autorama.mobile" = 1 liga para testar.
    public static class Plataforma
    {
        static int cache = -1;
        public static bool Mobile
        {
            get
            {
                if (cache < 0) cache = UnityEngine.Device.Application.isMobilePlatform ||     // Device: o Device Simulator só troca esta (a UnityEngine.Application fica a do PC)
                     PlayerPrefs.GetInt("autorama.mobile", 0) == 1 ? 1 : 0;
                return cache == 1;
            }
        }
        public static bool Retrato => Mobile && UnityEngine.Device.Screen.height > UnityEngine.Device.Screen.width;

        // Celular: tira a tecla entre parênteses dos rótulos ("Largar (Enter)" → "Largar"; também (Esc), (Tab), (G), (Ctrl+Z)…).
        static readonly System.Text.RegularExpressions.Regex Tecla =
            new System.Text.RegularExpressions.Regex(@"\s*\((?:Enter|Esc|Tab|Espaço|Space|Del|⌫|(?:Ctrl|Shift)\+\w+|F\d{1,2}|[A-Z0-9])(?:\s*[·/,]\s*(?:Enter|Esc|Tab|Espaço|Space|Del|⌫|(?:Ctrl|Shift)\+\w+|F\d{1,2}|[A-Z0-9]))*\)");
        public static string SemTecla(string t) => Mobile && !string.IsNullOrEmpty(t) && t.IndexOf('(') >= 0 ? Tecla.Replace(t, "") : t;
    }
}
