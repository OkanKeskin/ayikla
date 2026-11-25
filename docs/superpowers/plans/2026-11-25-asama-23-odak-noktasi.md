# Aşama 23: Kameranın odak noktası ve yüz yakın plan paneli

**Kullanıcı onayı (2026-11-25):** "kuralları bozmadan yapılabilecekleri en etkili sıra ile ilerlet. Önerdiğin sıraya uy."
Sıra: (1) odak noktasında keskinlik, (2) kameranın yüz verisi, (3) seri hizalama, (4) yüz yakın plan paneli ve bilinçli
kapalı göz, (5) ek keskinlik ölçüleri, (6) kararlardan eşik ayarı. Bu aşama 1, 2 ve 4'ün paneli; 3 ve "bilinçli kapalı göz"
Aşama 24.

**Kural 1:** Kameranın dosyaya yazdığı odak / yüz verisi okunur; uygulama hiçbir eğitilmiş model çalıştırmaz.

## Ön inceleme (kullanıcının dosyaları)

- Kullanıcının çekimleri: Sony ILCE-7RM4A / ILCE-7M4 (50 kare, hepsinde `FocusLocation` 0x2027) ve Nikon D7500 (35 kare,
  AFInfo2 v0101, 51 noktalı `PrimaryAFPoint`). Hiçbirinde kamera yüz konumu yok (Sony `FacesDetected` = 0). Kamera yüz
  verisi (madde 2) bu kullanıcıda boş: göz / yüz izlemeli AF'de odak noktası zaten yüz / gözdür; ayrı yüz okuyucu yazılmaz.
- MetadataExtractor 2.9.3 ham dizileri veriyor (süreç başlatma yok, hızlı):
  Sony 0x2027 `ushort[4]` (genişlik, yükseklik, x, y; sensör koordinatı), Nikon 0x00B7 `byte[]` (sürüm "0101": 0x44 bayt =
  51 nokta indeksi; "03xx": 0x2a.. AF görüntü boyu, merkez x/y, alan boyu; "04xx": 0x3e..), Canon 0x0026 `ushort[]` (AFInfo2:
  merkeze göre konumlar, EOS'ta Y yukarı pozitif, odakta noktalar bit maskesi), Panasonic 0x004D `Rational[2]` (0–1).
  Fuji `FocusPixel` referans boyutu belgesiz, Olympus örnekte boş: desteklenmez.

## Görevler

1. **Odak noktası okuma.** Core: `FocusPoint(X, Y, Size, Approximate)` 0–1 sensör (yön öncesi) koordinatı, `Oriented(ExifOrientation)`.
   Imaging: `FocusPointParser` (Sony / Nikon / Canon / Panasonic, bozuk veride null), `MetadataReader` → `PhotoMetadata.Focus`.
   Testler: sentetik diziler + örnek dosyalar (`[SampleFact]`, ExifTool değerleriyle).
2. **Odak noktasında keskinlik.** `FrameAnalyzer.Analyze(preview, orientation, focus)`: kare uzun kenarı 2048'e (tam çözme
   zaten varsa ondan) çözülür, odak penceresi (uzun kenarın 1/8'i, yaklaşık noktada 1/5'i, AF alanından küçük olmaz)
   `FaceSharpness` ölçüsüyle ölçülür. `FrameAnalysis.Focus` (yön düzeltilmiş konum + skor), önbellekte `focus` JSON sütunu
   (şema 5), `AnalysisVersion` 11.
3. **Eleme kuralı.** `PhotoMetrics.FocusSharpness`; segmentte odak skoru olan kare ≥ 5 ise log z; kare ve yüz kuralı
   işaretlemediyse `z < −k` → Bulanık, "Kameranın odak noktası bu segmentin %X'inden bulanık". Taban 0,25 (yüzle aynı).
4. **Büyük önizleme.** Odak noktası çerçevesi gösterilir; Space önce kameranın odak noktasına yakınlaşır (önemli kişi
   seçiliyse yine o yüz).
5. **Yüz yakın plan paneli.** Büyük önizlemede bulunan yüzlerin ve odak noktasının kırpıntıları yan yana (tam önizlemeden).

## Review Focus

- Yön (Orientation 6/8/3) sonrası odak noktasının doğru yere düşmesi (dikey Sony kareleri: kullanıcının çoğu karesi "Rotate 270 CW").
- Bozuk / kısa makernote dizisi analizi düşürmemeli (null).
- Odak skoru olmayan karelerle karışık segment: kural yalnız skoru olanlar arasında karşılaştırır.
- Eski önbellek (şema 4) güvenle yükseltilir.
- Hız: odak için ek çözme 1000 karelik hedefi (60 sn) bozmamalı (benchmark).
