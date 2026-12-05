using UnityEngine;
#if PLAY_GAMES && UNITY_ANDROID && !UNITY_EDITOR
using GooglePlayGames;
using GooglePlayGames.BasicApi;
#endif

namespace Autorama
{
    // Login do Play Games no Android (seção 113 do guia): entra sozinho ao abrir o jogo (Play Games v2), pede o código
    // de acesso do servidor e o DesafioServidor troca pela conta presa ao jogador, com o nome do Google.
    // Só compila com o plugin do Google instalado e PLAY_GAMES nos símbolos do Android; sem ele, fica a conta anônima.
    public static class PlayGamesLogin
    {
        public static bool Entrou { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
#if PLAY_GAMES && UNITY_ANDROID && !UNITY_EDITOR
            PlayGamesPlatform.Activate();
            PlayGamesPlatform.Instance.Authenticate(status =>
            {
                if (status != SignInStatus.Success) { Debug.Log("Play Games: sem login (" + status + "); fica a conta anônima"); return; }
                Entrou = true;
                PlayGamesPlatform.Instance.RequestServerSideAccess(false, code => DesafioServidor.EntrarGoogle(code));
            });
#endif
        }
    }
}
