using System.Collections;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.TestTools;

namespace TaxiEmpire.Tests
{
    /// <summary>
    /// Duman testi: oyunu gerçekten açar, birkaç kare çalıştırır, ekran görüntülerini artifacts/screens altına yazar
    /// (CI bunları ci-ekran dalına koyar). İstisna oluşursa veya shader desteklenmiyorsa test kırmızıya döner.
    /// </summary>
    public class SmokeTests
    {
        private readonly List<string> _errors = new List<string>();
        private readonly List<string> _exceptions = new List<string>();
        private string _dir;
        private RenderTexture _rt;

        private void OnLog(string msg, string stack, LogType type)
        {
            if (type == LogType.Exception) _exceptions.Add(msg + "\n" + stack);
            else if (type == LogType.Error || type == LogType.Assert) _errors.Add(msg);
        }

        private void Bind(Camera cam, Canvas canvas)
        {
            if (_rt == null) _rt = new RenderTexture(720, 1280, 24) { name = "DumanTestiRT" };
            cam.targetTexture = _rt;
            if (canvas != null)
            {
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = cam;
                canvas.planeDistance = 1f;
            }
        }

        private IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            var old = RenderTexture.active;
            RenderTexture.active = _rt;
            var tex = new Texture2D(_rt.width, _rt.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, _rt.width, _rt.height), 0, 0);
            tex.Apply();
            RenderTexture.active = old;
            File.WriteAllBytes(Path.Combine(_dir, name + ".png"), tex.EncodeToPNG());
            Object.Destroy(tex);
        }

        private static IEnumerator Frames(int n)
        {
            for (int i = 0; i < n; i++) yield return null;
        }

        [UnityTest]
        [Timeout(900000)]
        public IEnumerator Game_Boots_And_Renders()
        {
            LogAssert.ignoreFailingMessages = true;
            Application.logMessageReceived += OnLog;
            _dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "artifacts", "screens"));
            Directory.CreateDirectory(_dir);
            try
            {
                GameRoot root = null;
                for (int i = 0; i < 300 && (root == null || !root.Ready); i++)
                {
                    root = GameRoot.Instance;
                    if (root == null && i == 5) root = GameBootstrap.Launch();
                    yield return null;
                }
                Assert.IsNotNull(root, "GameRoot kurulmadı");
                Assert.IsTrue(root.Ready, "Oyun hazır olmadı");
                var rp = GraphicsSettings.currentRenderPipeline;
                Debug.Log("[Duman] Render pipeline: " + (rp != null ? rp.GetType().Name + " / " + rp.name : "YOK (Built-in)"));
                Assert.IsTrue(rp is UniversalRenderPipelineAsset, "URP etkin değil");
                foreach (var name in new[] { "TaxiCity", "TaxiVehicle", "TaxiCrowd", "TaxiWater", "TaxiGlow" })
                {
                    var sh = Resources.Load<Shader>("TaxiEmpire/Shaders/" + name);
                    Assert.IsNotNull(sh, name + " shader yüklenemedi");
                    Debug.Log("[Duman] Shader " + name + ": destekleniyor=" + sh.isSupported + ", pass=" + sh.passCount);
                    Assert.IsTrue(sh.isSupported, name + " shader bu platformda derlenmedi/desteklenmiyor");
                }
                Bind(root.MainCamera, root.MainCanvas);
                yield return Frames(30);
                yield return Shot("01_acilis");
                Debug.Log("[Duman] FPS (editör, yazılımsal): " + (1f / Mathf.Max(Time.smoothDeltaTime, 1e-4f)).ToString("0"));
                Assert.AreEqual(0, _exceptions.Count, "İstisnalar:\n" + string.Join("\n---\n", _exceptions));
                if (_errors.Count > 0) Debug.LogWarning("[Duman] Hata günlükleri (" + _errors.Count + "):\n" + string.Join("\n", _errors));
            }
            finally
            {
                Application.logMessageReceived -= OnLog;
            }
        }
    }
}
