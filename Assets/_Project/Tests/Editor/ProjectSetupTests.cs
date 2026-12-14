using NUnit.Framework;
using TaxiEmpire.EditorTools;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace TaxiEmpire.Tests
{
    /// <summary>
    /// Proje kurulumu: URP varlığı oluşturulup atanır (PlayMode testleri bundan sonra koşar ve URP ile çizer),
    /// shader'lar Resources'tan yüklenebilir ve derlenir.
    /// </summary>
    public class ProjectSetupTests
    {
        [Test]
        public void RenderPipeline_IsUniversal_AndConfigured()
        {
            var asset = ProjectSetup.EnsureRenderPipeline();
            Assert.IsNotNull(asset, "URP varlığı oluşturulamadı");
            Assert.AreSame(asset, GraphicsSettings.defaultRenderPipeline, "URP Graphics ayarlarına atanmadı");
            Assert.IsTrue(asset.supportsMainLightShadows, "Ana ışık gölgesi kapalı");
            Assert.AreEqual(2, asset.msaaSampleCount);
            Assert.IsNotNull(Resources.Load<UniversalRenderPipelineAsset>("TaxiEmpire/Settings/TaxiURP"), "URP varlığı Resources'ta yok");
        }

        [Test]
        public void Shaders_Compile()
        {
            foreach (var name in new[] { "TaxiCity", "TaxiVehicle", "TaxiCrowd", "TaxiWater", "TaxiGlow" })
            {
                var sh = Resources.Load<Shader>("TaxiEmpire/Shaders/" + name);
                Assert.IsNotNull(sh, name + " yüklenemedi");
                var msgs = ShaderUtil.GetShaderMessages(sh);
                foreach (var m in msgs)
                    if (m.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error)
                        Assert.Fail(name + " shader hatası: " + m.message + " (" + m.file + ":" + m.line + ")");
                Assert.IsFalse(ShaderUtil.ShaderHasError(sh), name + " shader hatalı");
            }
        }
    }
}
