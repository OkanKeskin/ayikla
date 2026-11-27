# Aşama 26: Yerel yüz / göz modeli (Kural 1 istisnası)

**Kullanıcı onayı (2026-11-27):** "Kapalı göz için yerel model kararı: Burada dediğin küçük basit modeli kullanabilirsin.
Oradan deneyelim. … Ek olarak kuralları gevşetebiliriz daha iyi birşey çıkacaksa ortaya." CLAUDE.md Kural 1 buna göre
güncellendi: yalnız yerel, çevrimdışı, açık lisanslı küçük yüz / göz modelleri (OpenCV DNN), `models/` altında SHA-256 ile.

## Denenenler (düğün setinde elle işaretli 29 yüz; kapalı 5, açık 19)

| Yöntem | Sonuç |
|---|---|
| Kural tabanlı (önce) | 29 yüzden 9'u bulunuyor; kapalı gözlerin çoğu ölçülemiyor |
| YuNet (opencv_zoo, MIT, 227 KB) | 24–29 / 29 yüz, doğru göz noktaları |
| YuNet + kural tabanlı açıklık | göz bulucu çoğu yüzde ölçemiyor |
| OpenVINO open-closed-eye-0001 | renkli fotoğrafta açık gözlere de "kapalı" (kızılötesi eğitim): elendi |
| MediaPipe Face Mesh v1 | kapalı gözde kapak noktaları açık kalıyor: elendi |
| MediaPipe blendshape eyeBlink | EAR'dan az ayırt edici: kullanılmadı |
| **YuNet + Face Mesh V2 (Apache-2.0, 4,7 MB) → EAR** | kapalı en yüksek 0,16, açık en düşük ikinci 0,38 (1024 karede) |

## Tasarım

- `LocalFaceModels` (Imaging): iki model baytlarından yüklenir (OpenCV'nin YuNet yükleyicisi ANSI yol açıyor, "ayıkla"
  klasöründe yüklenemedi); YuNet çıktısı face_detect.cpp çözümlemesiyle çözülür; 768 px'te arama; iş parçacığı başına örnek.
  Göz açıklığı analiz karesinde (1024) Face Mesh V2 göz kapağı noktalarından EAR → açıklık = (EAR − 0,15) / 0,20.
- `FrameAnalyzer`: model yüzleri önce, kural yüzlerinden modelin örtmedikleri eklenir (YuNet DSC03301'i kaçırıyor). Keskinlik
  ve yüz keskinliği kural yüzleriyle eskisi gibi; tam çözme de yalnız büyük kural yüzünde (model yüzleri tetikleseydi kare
  360 → 1000 ms). Model yüzünün örttüğü kural yüzünün göz ölçüsü `RuleOpenness` olarak saklanır.
- Göz kuralları: model ölçüsü seri içinde aynı kişiyle göreceli karşılaştırılır (kişinin kendi gözü taban); tekil karede
  mutlak işaret yalnız kural tabanlı ölçü de düşükse. Açık sette gülümseyen / dar gözlü / gözlüklü kişilerde EAR açık gözde
  de çok düşük çıktı (grup fotoğrafında 7 kişiden 5'i 0,00–0,07): mutlak eşik kişiden kişiye genellenmiyor. Model ve kural
  ölçüleri aynı izde karşılaştırılmaz (farklı ölçek).
- Önbellek: `FaceDetectionOptions.LocalModels` anahtara girer; analiz sürümü 13; yüz JSON'una `Model`, `RuleOpenness`.
- `NoTrainedModelsTests`: yalnız listelenen iki model (SHA-256), OpenCV DNN yalnız `LocalFaceModels.cs`'te.

## Ölçülen

- Düğün seti işaretli yüz 9 → 29 / 29; etiketli set yüz 21 → 29 / 29 (çok karanlık karedeki yüz dahil).
- Kapalı göz: düğünde DSC08963 (seride göreceli) yeni yakalanıyor, DSC03301 ve DSC08881 sürüyor; etiketli sette 0 → 2 / 3
  (ek 2 işaretin biri göz kırpan kare). Açık işaretli yüzlerde yanlış kapalı göz yok (düğün ve açık set).
- İnsansız setlerde sahte yüz 4 (yüzsüz sette kural bulucunun çiçeği).
- Hız: 52 kare 26 MP JPEG, 15 işçi: kare başına 360 → ~650 ms; 1000 kare ≈ 52 sn (hedef 60 sn).

## Açık kalanlar

- Kişi başına taban (aynı kişinin çekim boyunca açık gözü) seri dışındaki tek karelerde de göreceli karşılaştırma sağlar
  (etiketli sette GÖZ KAPALI NET1 tek karede kaçıyor).
- Model yüzleri yüz keskinliği kuralına alınmadı (davranış değişikliği ayrı ölçülmeli).
