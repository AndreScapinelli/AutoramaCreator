using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Autorama.Editor
{
    // Versão celular (seção 110): APK de teste, assinado com a chave de depuração, em Builds/Android/AutoramaMania.apk.
    // Pelo menu Autorama > Build Android (APK) ou por script eval: Autorama.Editor.BuildAndroid.Run().
    public static class BuildAndroid
    {
        public const string Saida = "Builds/Android/AutoramaMania.apk";

        [MenuItem("Autorama/Build Android (APK)")]
        static void Menu() => Debug.Log(Run());

        public static string Run()
        {
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Android, BuildTarget.Android))
                return "Falta o módulo Android desta versão da Unity (Unity Hub > Installs > Add modules).";
            EditorUserBuildSettings.buildAppBundle = false;
            Directory.CreateDirectory(Path.GetDirectoryName(Saida));
            var r = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { "Assets/Autorama/Cenas/Construtor.unity" },
                locationPathName = Saida,
                target = BuildTarget.Android,
                targetGroup = BuildTargetGroup.Android,
                options = BuildOptions.None,
            });
            var s = r.summary;
            return s.result == BuildResult.Succeeded && File.Exists(Saida)
                ? $"ok {Saida} {new FileInfo(Saida).Length / 1048576f:0.0} MB"
                : $"{s.result}: {s.totalErrors} erros, APK {(File.Exists(Saida) ? "gerado" : "não gerado")} (veja o Console; se a Unity estava aberta quando o módulo Android foi instalado, reabra o Editor)";
        }
    }
}
