using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace TaxiEmpire
{
    /// <summary>Hangi sahne açılırsa açılsın oyunu kurar (sahne/prefab bağımlılığı yok).</summary>
    public static class GameBootstrap
    {
        public const string PipelineResource = "TaxiEmpire/Settings/TaxiURP";

        /// <summary>Testler oyunu kendileri kurmak isterse kapatır.</summary>
        public static bool AutoStart = true;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (!AutoStart) return;
            Launch();
        }

        public static GameRoot Launch()
        {
            var existing = Object.FindAnyObjectByType<GameRoot>();
            if (existing != null) return existing;
            EnsurePipeline();
            foreach (var cam in Object.FindObjectsByType<Camera>(FindObjectsSortMode.None)) Object.Destroy(cam.gameObject);
            foreach (var l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
                if (l.type == LightType.Directional) Object.Destroy(l.gameObject);
            var root = new GameObject("TaxiEmpire");
            Object.DontDestroyOnLoad(root);
            return root.AddComponent<GameRoot>();
        }

        /// <summary>
        /// Build'de URP varlığı Graphics ayarlarına atanmış gelir. Editörde (ör. ilk CI test çalıştırması) atanmamışsa
        /// Resources'taki varlığı çalışma anında etkinleştirir; böylece özel URP shader'ları pembe görünmez.
        /// </summary>
        public static void EnsurePipeline()
        {
            if (GraphicsSettings.defaultRenderPipeline != null) return;
            var asset = Resources.Load<UniversalRenderPipelineAsset>(PipelineResource);
            if (asset != null)
            {
                GraphicsSettings.defaultRenderPipeline = asset;
                Debug.Log("[TaxiEmpire] URP çalışma anında etkinleştirildi.");
            }
            else Debug.LogWarning("[TaxiEmpire] URP varlığı bulunamadı; Editor > TaxiEmpire > Projeyi Hazırla çalıştırılmalı.");
        }
    }
}
