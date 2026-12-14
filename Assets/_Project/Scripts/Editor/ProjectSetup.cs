using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace TaxiEmpire.EditorTools
{
    /// <summary>
    /// Depoda elle düzenlenmiş sahne/ayar dosyası tutulmaz: URP varlığı, ana sahne, oyuncu ayarları,
    /// girdi sistemi ve içe aktarma ayarları buradan kurulur. CI'da (batch mode) ve ilk açılışta çalışır.
    /// </summary>
    [InitializeOnLoad]
    public static class ProjectSetup
    {
        public const string ScenePath = "Assets/_Project/Scenes/Main.unity";
        public const string SettingsDir = "Assets/_Project/Resources/TaxiEmpire/Settings";
        public const string PipelinePath = SettingsDir + "/TaxiURP.asset";
        public const string RendererPath = SettingsDir + "/TaxiURP_Renderer.asset";
        public const string AppId = "com.malisah61.taxiempire";
        private const string PostProcessDataPath = "Packages/com.unity.render-pipelines.universal/Runtime/Data/PostProcessData.asset";

        static ProjectSetup()
        {
            EditorApplication.delayCall += () =>
            {
                EnsureRenderPipeline();
                if (!Application.isBatchMode && (!File.Exists(ScenePath) || EditorBuildSettings.scenes.All(s => s.path != ScenePath)))
                    EnsureAll();
            };
        }

        [MenuItem("TaxiEmpire/Projeyi Hazırla (URP + sahne + ayarlar)")]
        public static void EnsureAll()
        {
            EnsureRenderPipeline();
            ConfigureImporters();
            EnsureScene();
            ApplyPlayerSettings();
            AssetDatabase.SaveAssets();
            Debug.Log("[TaxiEmpire] Proje hazır: " + ScenePath);
        }

        /// <summary>
        /// CI hazırlık adımı (ayrı bir Unity oturumu): ayarları (girdi sistemi dahil) diske yazar. Girdi ayarı değişince
        /// betikler farklı tanımlarla derlendiği için build aynı oturumda yapılamaz ("script class layout" hatası);
        /// bu yüzden build ikinci bir Unity çalıştırmasında yapılır.
        /// </summary>
        public static void CiPrepare()
        {
            EnsureAll();
            AssetDatabase.SaveAssets();
            EditorApplication.ExecuteMenuItem("File/Save Project");
            Debug.Log("[TaxiEmpire] CI hazırlığı tamam (activeInputHandler=Both, URP atandı)");
        }

        /// <summary>URP varlığını (yoksa) oluşturur, mobil için ayarlar ve Graphics/Quality ayarlarına atar.</summary>
        public static UniversalRenderPipelineAsset EnsureRenderPipeline()
        {
            var asset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(PipelinePath);
            if (asset == null)
            {
                Directory.CreateDirectory(SettingsDir);
                var rendererData = ScriptableObject.CreateInstance<UniversalRendererData>();
                rendererData.postProcessData = AssetDatabase.LoadAssetAtPath<PostProcessData>(PostProcessDataPath);
                AssetDatabase.CreateAsset(rendererData, RendererPath);
                asset = UniversalRenderPipelineAsset.Create(rendererData);
                AssetDatabase.CreateAsset(asset, PipelinePath);
                Debug.Log("[TaxiEmpire] URP varlığı oluşturuldu: " + PipelinePath);
            }
            ConfigurePipeline(asset);
            if (GraphicsSettings.defaultRenderPipeline != asset) GraphicsSettings.defaultRenderPipeline = asset;
            int current = QualitySettings.GetQualityLevel();
            for (int i = 0; i < QualitySettings.names.Length; i++)
            {
                QualitySettings.SetQualityLevel(i, false);
                if (QualitySettings.renderPipeline != asset) QualitySettings.renderPipeline = asset;
            }
            QualitySettings.SetQualityLevel(current, false);
            AssetDatabase.SaveAssets();
            return asset;
        }

        private static void ConfigurePipeline(UniversalRenderPipelineAsset asset)
        {
            var so = new SerializedObject(asset);
            Set(so, "m_SupportsHDR", true);
            Set(so, "m_MSAA", 2);
            Set(so, "m_RenderScale", 1f);
            Set(so, "m_MainLightRenderingMode", 1);          // PerPixel
            Set(so, "m_MainLightShadowsSupported", true);
            Set(so, "m_MainLightShadowmapResolution", 2048);
            Set(so, "m_AdditionalLightsRenderingMode", 0);   // Disabled: sokak lambaları sahte ışık havuzu
            Set(so, "m_AdditionalLightShadowsSupported", false);
            Set(so, "m_ShadowDistance", 260f);
            Set(so, "m_ShadowCascadeCount", 1);
            Set(so, "m_ShadowDepthBias", 1.0f);
            Set(so, "m_ShadowNormalBias", 0.8f);
            Set(so, "m_SoftShadowsSupported", true);
            Set(so, "m_UseSRPBatcher", true);
            Set(so, "m_RequireDepthTexture", false);
            Set(so, "m_RequireOpaqueTexture", false);
            Set(so, "m_ColorGradingMode", 0);                 // LDR
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);

            var rd = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererPath);
            if (rd != null)
            {
                if (rd.postProcessData == null)
                {
                    rd.postProcessData = AssetDatabase.LoadAssetAtPath<PostProcessData>(PostProcessDataPath);
                    EditorUtility.SetDirty(rd);
                }
                var rso = new SerializedObject(rd);
                Set(rso, "m_RenderingMode", 0);              // Forward (mobil)
                rso.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        private static void Set(SerializedObject so, string name, object value)
        {
            var p = so.FindProperty(name);
            if (p == null) { Debug.LogWarning("[TaxiEmpire] URP alanı bulunamadı: " + name); return; }
            switch (p.propertyType)
            {
                case SerializedPropertyType.Boolean: p.boolValue = (bool)value; break;
                case SerializedPropertyType.Float: p.floatValue = System.Convert.ToSingle(value); break;
                case SerializedPropertyType.Integer: p.intValue = System.Convert.ToInt32(value); break;
                case SerializedPropertyType.Enum: p.intValue = System.Convert.ToInt32(value); break;
                default: Debug.LogWarning("[TaxiEmpire] Desteklenmeyen alan tipi: " + name + " " + p.propertyType); break;
            }
        }

        /// <summary>UI görselleri sıkıştırmasız/mipmapsiz, sesler mobil için uygun ayarlarla içe aktarılsın.</summary>
        public static void ConfigureImporters()
        {
            foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { "Assets/_Project/Resources/TaxiEmpire/UI" }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var ti = AssetImporter.GetAtPath(path) as TextureImporter;
                if (ti == null) continue;
                bool dirty = ti.mipmapEnabled || ti.textureCompression != TextureImporterCompression.Uncompressed || !ti.alphaIsTransparency
                             || ti.npotScale != TextureImporterNPOTScale.None;
                if (!dirty) continue;
                ti.textureType = TextureImporterType.Default;
                ti.mipmapEnabled = false;
                ti.alphaIsTransparency = true;
                ti.npotScale = TextureImporterNPOTScale.None;
                ti.textureCompression = TextureImporterCompression.Uncompressed;
                ti.filterMode = FilterMode.Bilinear;
                ti.wrapMode = TextureWrapMode.Clamp;
                ti.SaveAndReimport();
            }
            foreach (var guid in AssetDatabase.FindAssets("t:AudioClip", new[] { "Assets/_Project/Resources/TaxiEmpire/Audio" }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var ai = AssetImporter.GetAtPath(path) as AudioImporter;
                if (ai == null) continue;
                bool ambience = path.Contains("/Ambience/");
                var s = ai.defaultSampleSettings;
                var want = ambience ? AudioClipLoadType.CompressedInMemory : AudioClipLoadType.DecompressOnLoad;
                if (s.loadType == want && s.compressionFormat == AudioCompressionFormat.Vorbis && ai.forceToMono == !ambience) continue;
                s.loadType = want;
                s.compressionFormat = AudioCompressionFormat.Vorbis;
                s.quality = ambience ? 0.55f : 0.7f;
                ai.defaultSampleSettings = s;
                ai.forceToMono = !ambience;
                ai.SaveAndReimport();
            }
        }

        public static void EnsureScene()
        {
            if (!File.Exists(ScenePath))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                // Sis ayarı sahneye yazılır: build sis shader varyantlarını tutar. Gerisini oyun koddan kurar.
                RenderSettings.fog = true;
                RenderSettings.fogMode = FogMode.Linear;
                RenderSettings.fogStartDistance = 400f;
                RenderSettings.fogEndDistance = 1400f;
                RenderSettings.ambientMode = AmbientMode.Flat;
                EditorSceneManager.SaveScene(scene, ScenePath);
                AssetDatabase.Refresh();
            }
            var scenes = EditorBuildSettings.scenes.Where(s => s.path != ScenePath).ToList();
            scenes.Insert(0, new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = scenes.ToArray();
        }

        public static void ApplyPlayerSettings()
        {
            var android = UnityEditor.Build.NamedBuildTarget.Android;
            PlayerSettings.companyName = "malisah61";
            PlayerSettings.productName = "Taxi Empire: Idle City";
            PlayerSettings.SetApplicationIdentifier(android, AppId);
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.Portrait;
            PlayerSettings.allowedAutorotateToPortrait = true;
            PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
            PlayerSettings.allowedAutorotateToLandscapeLeft = false;
            PlayerSettings.allowedAutorotateToLandscapeRight = false;
            PlayerSettings.SetScriptingBackend(android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.colorSpace = ColorSpace.Linear;
            PlayerSettings.runInBackground = false;
            PlayerSettings.SplashScreen.showUnityLogo = false;
            if (string.IsNullOrEmpty(PlayerSettings.bundleVersion) || PlayerSettings.bundleVersion == "0.1" || PlayerSettings.bundleVersion == "1.0")
                PlayerSettings.bundleVersion = "0.1.0";
            EnsureBothInputHandlers();
        }

        /// <summary>
        /// Oyun Input System paketini kullanır; eski Input Manager da açık kalır (Both = 2). Böylece
        /// paket/ayar uyuşmazlığında oyun girdisiz kalmaz (InputBridge iki yolu da destekler).
        /// </summary>
        private static void EnsureBothInputHandlers()
        {
            var ps = Resources.FindObjectsOfTypeAll<PlayerSettings>().FirstOrDefault();
            if (ps == null) return;
            var so = new SerializedObject(ps);
            var prop = so.FindProperty("activeInputHandler");
            if (prop == null || prop.intValue == 2) return;
            prop.intValue = 2;
            so.ApplyModifiedPropertiesWithoutUndo();
            Debug.Log("[TaxiEmpire] Aktif girdi ayarı: Both (Input System + Input Manager).");
        }
    }
}
