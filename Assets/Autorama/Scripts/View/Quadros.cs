using UnityEngine;

namespace Autorama
{
    // Limite de quadros (seção 109 do guia). Sem ele o jogo rodava com vSync 0 e sem
    // targetFrameRate: a GPU ia a 100% em qualquer tela, até nos menus.
    public static class Quadros
    {
        public const int Fundo = 30;   // fora de foco: o online continua rodando, devagar

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Init()
        {
            Aplica(Application.isFocused);
            Application.focusChanged += Aplica;
        }

        static void Aplica(bool foco)
        {
            QualitySettings.vSyncCount = foco ? 1 : 0;
            // Com vSync o targetFrameRate é ignorado; ele vale se o driver forçar o vSync desligado.
            Application.targetFrameRate = foco ? Monitor() : Fundo;
        }

        static int Monitor()
        {
            int hz = Mathf.RoundToInt((float)Screen.currentResolution.refreshRateRatio.value);
            return hz >= 30 ? hz : 60;
        }
    }
}
