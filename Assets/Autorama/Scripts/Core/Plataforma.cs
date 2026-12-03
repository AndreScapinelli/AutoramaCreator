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
                if (cache < 0) cache = Application.isMobilePlatform || PlayerPrefs.GetInt("autorama.mobile", 0) == 1 ? 1 : 0;
                return cache == 1;
            }
        }
        public static bool Retrato => Mobile && Screen.height > Screen.width;
    }
}
