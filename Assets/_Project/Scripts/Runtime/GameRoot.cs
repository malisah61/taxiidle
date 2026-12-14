using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace TaxiEmpire
{
    /// <summary>
    /// Geçici kurulum sondası (milestone 0): URP + özel shader'lar + instancing + yazı tipi + arayüz
    /// bulut CI'da gerçekten çalışıyor mu? Asıl oyun kurulumu bir sonraki adımda bu sınıfın yerini alır.
    /// </summary>
    public class GameRoot : MonoBehaviour
    {
        public static GameRoot Instance { get; private set; }
        public Camera MainCamera { get; private set; }
        public Canvas MainCanvas { get; private set; }
        public bool Ready { get; private set; }

        private Material _city, _vehicle, _water;
        private Mesh _box;
        private Matrix4x4[] _mats = new Matrix4x4[64];
        private Vector4[] _paint = new Vector4[64];
        private Vector4[] _state = new Vector4[64];
        private MaterialPropertyBlock _mpb;

        private void Awake()
        {
            Instance = this;
            Application.targetFrameRate = 60;
            var camGo = new GameObject("MainCamera");
            camGo.transform.SetParent(transform, false);
            MainCamera = camGo.AddComponent<Camera>();
            MainCamera.clearFlags = CameraClearFlags.SolidColor;
            MainCamera.backgroundColor = new Color(0.55f, 0.72f, 0.86f);
            MainCamera.fieldOfView = 30f;
            camGo.transform.position = new Vector3(-60f, 70f, -60f);
            camGo.transform.LookAt(Vector3.zero);
            camGo.tag = "MainCamera";

            var lightGo = new GameObject("Sun");
            lightGo.transform.SetParent(transform, false);
            var sun = lightGo.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.shadows = LightShadows.Soft;
            sun.color = new Color(1f, 0.95f, 0.85f);
            sun.intensity = 1.2f;
            lightGo.transform.rotation = Quaternion.Euler(50f, 30f, 0f);

            Shader.SetGlobalVector("_TaxiAmbientSky", new Vector4(0.45f, 0.55f, 0.7f, 1f));
            Shader.SetGlobalVector("_TaxiAmbientGround", new Vector4(0.25f, 0.22f, 0.2f, 1f));
            Shader.SetGlobalVector("_TaxiWindowColor", new Vector4(1f, 0.75f, 0.4f, 1.5f));
            Shader.SetGlobalFloat("_TaxiNight", 0f);
            var tints = new Vector4[8];
            for (int i = 0; i < 8; i++) tints[i] = new Vector4(1, 1, 1, 0);
            Shader.SetGlobalVectorArray("_TaxiDistrictTint", tints);

            _city = new Material(Resources.Load<Shader>("TaxiEmpire/Shaders/TaxiCity"));
            _vehicle = new Material(Resources.Load<Shader>("TaxiEmpire/Shaders/TaxiVehicle")) { enableInstancing = true };
            _water = new Material(Resources.Load<Shader>("TaxiEmpire/Shaders/TaxiWater"));
            _mpb = new MaterialPropertyBlock();

            var ground = new GameObject("Ground");
            ground.transform.SetParent(transform, false);
            ground.AddComponent<MeshFilter>().sharedMesh = Quad(80f, new Color32(150, 150, 140, 0));
            ground.AddComponent<MeshRenderer>().sharedMaterial = _city;
            var sea = new GameObject("Sea");
            sea.transform.SetParent(transform, false);
            sea.transform.position = new Vector3(70f, -0.5f, 0f);
            sea.AddComponent<MeshFilter>().sharedMesh = Quad(60f, new Color32(200, 0, 0, 0));
            sea.AddComponent<MeshRenderer>().sharedMaterial = _water;
            _box = Box();
            for (int i = 0; i < 64; i++)
            {
                _paint[i] = i % 3 == 0 ? new Vector4(1f, 0.78f, 0.1f, 0f) : new Vector4(Random.value, Random.value, Random.value, 0f);
                _state[i] = new Vector4(i % 3 == 0 ? 1f : 0f, 0f, 0f, 0f);
            }

            InputBridge.CreateEventSystem(transform);
            var canvasGo = new GameObject("Canvas");
            canvasGo.transform.SetParent(transform, false);
            MainCanvas = canvasGo.AddComponent<Canvas>();
            MainCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1080f, 1920f);
            scaler.matchWidthOrHeight = 0.5f;
            canvasGo.AddComponent<GraphicRaycaster>();
            var textGo = new GameObject("Title");
            textGo.transform.SetParent(canvasGo.transform, false);
            var text = textGo.AddComponent<Text>();
            text.font = Resources.Load<Font>("TaxiEmpire/Fonts/InterDisplay-Black");
            text.fontSize = 72;
            text.alignment = TextAnchor.UpperCenter;
            text.color = Color.white;
            text.text = "TAXI EMPIRE\nİstanbul ₺ ğüşıöç";
            var rt = text.rectTransform;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.sizeDelta = new Vector2(0f, 260f);
            rt.anchoredPosition = new Vector2(0f, -80f);
            textGo.AddComponent<Outline>().effectColor = new Color(0f, 0f, 0f, 0.6f);
            Ready = true;
        }

        private void Update()
        {
            float t = Time.time;
            for (int i = 0; i < 64; i++)
            {
                float a = i * 0.098f + t * 0.2f;
                var pos = new Vector3(Mathf.Cos(a) * 25f, 0.75f, Mathf.Sin(a) * 25f);
                _mats[i] = Matrix4x4.TRS(pos, Quaternion.Euler(0f, -a * Mathf.Rad2Deg, 0f), Vector3.one);
            }
            _mpb.SetVectorArray("_Paint", _paint);
            _mpb.SetVectorArray("_State", _state);
            var rp = new RenderParams(_vehicle)
            {
                matProps = _mpb,
                shadowCastingMode = ShadowCastingMode.On,
                receiveShadows = true,
                worldBounds = new Bounds(Vector3.zero, Vector3.one * 200f),
            };
            Graphics.RenderMeshInstanced(rp, _box, 0, _mats, 64);
        }

        private static Mesh Quad(float half, Color32 c)
        {
            var m = new Mesh();
            m.vertices = new[] { new Vector3(-half, 0, -half), new Vector3(-half, 0, half), new Vector3(half, 0, half), new Vector3(half, 0, -half) };
            m.normals = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up };
            m.colors32 = new[] { c, c, c, c };
            m.uv = new[] { Vector2.zero, new Vector2(0, 8), new Vector2(8, 8), new Vector2(8, 0) };
            m.SetUVs(1, new[] { Vector4.zero, Vector4.zero, Vector4.zero, Vector4.zero });
            m.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            m.RecalculateBounds();
            return m;
        }

        private static Mesh Box()
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var src = go.GetComponent<MeshFilter>().sharedMesh;
            var m = Instantiate(src);
            Destroy(go);
            var v = m.vertices;
            var cols = new Color32[v.Length];
            var uv = new Vector2[v.Length];
            for (int i = 0; i < v.Length; i++)
            {
                v[i] = Vector3.Scale(v[i], new Vector3(1.8f, 1.4f, 4.4f));
                cols[i] = new Color32(255, 255, 255, 255);
                uv[i] = new Vector2(v[i].z > 2f ? 1f : (v[i].z < -2f ? 2f : 0f), 0.6f);
            }
            m.vertices = v;
            m.colors32 = cols;
            m.uv = uv;
            m.RecalculateBounds();
            return m;
        }
    }
}
