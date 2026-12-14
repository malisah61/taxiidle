# TAXI EMPIRE: IDLE CITY — Claude çalışma kuralları

Mehmet Ali'nin Unity mobil idle taksi oyunu (Android, Google Play hedefi). Durum: `docs/DURUM.md`,
mimari: `docs/ARCHITECTURE.md`, yol haritası: `docs/ROADMAP.md`, varlık lisansları: `docs/ASSETS.md`.

## İletişim ve iş akışı
- Kullanıcıyla her zaman **Türkçe** konuş.
- Pull request açma, PR inceleme/merge isteme. İşi bitir, kontrol et, doğrudan `main`'e commit + push et.
- Kullanıcı telefondan takip eder: raporlar kısa olsun (yapılanlar, test, bilinen eksikler, sonraki hedef).
- **Manuel sürüş YOK** (kullanıcı istemedi): oyun tamamen idle/yönetim.

## Teknik çerçeve
- Unity **6000.3.29f1**, **URP 17.3** (varlık `Editor/ProjectSetup.cs` ile üretilir), Input System + eski Input (Both),
  uGUI, IL2CPP ARM64, Linear renk uzayı, dikey ekran.
- Assembly'ler: `TaxiEmpire.Core` (saf C#, `noEngineReferences`), `TaxiEmpire.Runtime`, `TaxiEmpire.Editor`,
  testler: `Tests/Core` (dotnet + Unity), `Tests/Editor`, `Tests/PlayMode` (duman testi + ekran görüntüsü).
- Sahne/prefab/.meta depoda yok; her şey `Resources/TaxiEmpire` + koddan kurulur.
- Shader'lar `Resources/TaxiEmpire/Shaders` (URP HLSL, `TaxiCommon.hlsl`), `Shader.Find` kullanma.
- C# 9 (Unity 6): record/init/global using/file-scoped namespace yok.

## Doğrulama (bulutta Unity editörü yok)
1. `dotnet test ci/CoreTests/CoreTests.csproj` (CI'da otomatik).
2. `python3 .claude/skills/unity-csharp-scripting/scripts/check_unity_project.py . --max-issues 0` ve `python3 -I Tools/ci/check_data.py .`
3. Unity derlemesi + EditMode + PlayMode duman testi + APK: GitHub Actions, lisans secret'larıyla.
   Ekran görüntüleri `ci-ekran` dalına itilir: `git fetch origin +refs/heads/ci-ekran:refs/remotes/origin/ci-ekran`.

## Kalite kuralları
Sahte/işlevsiz buton yok, derlenmeyen kod yok, placeholder'ı bitmiş gibi sunma, düşük-orta Android performansını gözet.
