using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace TaxiEmpire.EditorTools
{
    /// <summary>
    /// GameCI / komut satırı build girişi.
    /// GameCI: buildMethod = TaxiEmpire.EditorTools.BuildScript.BuildAndroid
    /// </summary>
    public static class BuildScript
    {
        [MenuItem("TaxiEmpire/Android APK Build")]
        public static void BuildAndroidMenu() => BuildAndroid();

        public static void BuildAndroid()
        {
            ProjectSetup.EnsureAll();
            var args = Environment.GetCommandLineArgs();
            string exportType = Arg(args, "-androidExportType", "androidPackage");
            bool aab = exportType == "androidAppBundle";
            string outPath = Arg(args, "-customBuildPath", aab ? "Builds/Android/TaxiEmpire.aab" : "Builds/Android/TaxiEmpire.apk");
            if (Directory.Exists(outPath) || !Path.HasExtension(outPath))
                outPath = Path.Combine(outPath, aab ? "TaxiEmpire.aab" : "TaxiEmpire.apk");
            string version = Arg(args, "-buildVersion", null);
            if (!string.IsNullOrEmpty(version) && version != "none") PlayerSettings.bundleVersion = version;
            int code;
            if (int.TryParse(Arg(args, "-androidVersionCode", ""), out code) && code > 0) PlayerSettings.Android.bundleVersionCode = code;
            EditorUserBuildSettings.buildAppBundle = aab;
            ApplyKeystore(args);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath)));
            var options = new BuildPlayerOptions
            {
                scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray(),
                locationPathName = outPath,
                target = BuildTarget.Android,
                options = BuildOptions.None,
            };
            Debug.Log("[BuildScript] Android build başlıyor -> " + outPath + " (sürüm " + PlayerSettings.bundleVersion + ", kod " + PlayerSettings.Android.bundleVersionCode + ")");
            BuildReport report = BuildPipeline.BuildPlayer(options);
            var s = report.summary;
            if (s.result != BuildResult.Succeeded) throw new Exception("[BuildScript] Build BAŞARISIZ: " + s.result + ", " + s.totalErrors + " hata");
            Debug.Log("[BuildScript] Build TAMAM: " + s.outputPath + " (" + (s.totalSize / (1024 * 1024)) + " MB, " + s.totalTime + ")");
        }

        private static void ApplyKeystore(string[] args)
        {
            string ks = Arg(args, "-androidKeystoreName", "");
            if (string.IsNullOrEmpty(ks) || !File.Exists(ks))
            {
                PlayerSettings.Android.useCustomKeystore = false;
                return;
            }
            PlayerSettings.Android.useCustomKeystore = true;
            PlayerSettings.Android.keystoreName = ks;
            PlayerSettings.Android.keystorePass = Arg(args, "-androidKeystorePass", "");
            PlayerSettings.Android.keyaliasName = Arg(args, "-androidKeyaliasName", "");
            PlayerSettings.Android.keyaliasPass = Arg(args, "-androidKeyaliasPass", "");
        }

        private static string Arg(string[] args, string name, string fallback)
        {
            int i = Array.FindIndex(args, a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase));
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
        }
    }
}
