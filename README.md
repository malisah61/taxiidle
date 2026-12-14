# TAXI EMPIRE: IDLE CITY

İzometrik 3B **idle taksi imparatorluğu** oyunu (Android, Unity 6.3 LTS + URP). Tek taksiyle İstanbul'da başla,
filonu ve şoför kadronu büyüt, yeni ilçeler aç, küresel bir taksi şirketi kur. Taksiler kendi kendine çalışır;
oyun kapalıyken de kazanç birikir.

> Durum: geliştirme sürüyor — ayrıntılar `docs/DURUM.md`.

## Teknik özet
- Unity **6000.3.29f1** (6.3 LTS), **URP 17.3**, Input System, uGUI, IL2CPP ARM64.
- Sahne/prefab yok: `GameBootstrap` → `GameRoot` her şeyi koddan kurar (`Editor/ProjectSetup` URP/ayarları üretir).
- `TaxiEmpire.Core`: saf C# simülasyon (Unity'siz test edilir), `TaxiEmpire.Runtime`: görsel/ses/arayüz.

## Bulutta derleme
GitHub Actions (`.github/workflows/ci.yml`): Core testleri, proje kontrolü, Unity testleri (+ ekran görüntüleri
`ci-ekran` dalında) ve Android APK (`son-surum` Release'i). Unity adımları için depo secret'ları gerekir:
`UNITY_LICENSE`, `UNITY_EMAIL`, `UNITY_PASSWORD`.
