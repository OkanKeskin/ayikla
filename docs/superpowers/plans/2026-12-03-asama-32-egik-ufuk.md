# Aşama 32: Eğik ufuk uyarısı

**Amaç:** Deniz, göl, ufuk ya da bina çizgisi birkaç derece eğik çıkmış kareyi işaretlemek. Bu bir eleme sebebi değildir:
kare düzeltilebilir (Lightroom'da düzeltme). Izgarada küçük bir simge, büyük önizlemede "Ufuk 2,3° eğik (sağ taraf aşağıda)
· düzeltilebilir" notu. Eleme önerisine, sayılara, işlem onayına girmez.

**Spec:** `CLAUDE.md` 12 ("Eğilmiş ufuk çizgisi tespiti (Hough doğruları ile)"; kullanıcı Aşama 29–34 listesini onayladı),
2.1 (yalnız klasik görüntü işleme), 5.1 (1024 px analiz karesi).

## Yöntem (klasik, model yok) — ilk taslak; güncel yöntem "Uygulama kararları" ve "İnceleme" bölümlerinde

- Analiz karesinin grisi (uzun kenar 1024): 5×5 Gauss, Canny (50, 150), `HoughLinesP` (1 px, 0,5°, eşik 80, en kısa çizgi
  genişliğin %25'i, boşluk %2'si).
- Yataydan en çok 12° sapan çizgiler aday. Toplam aday uzunluğu genişliğin en az %50'si olmalı.
- Açılar uzunlukla ağırlıklı; tepe ±1° penceresi aday uzunluğunun en az %60'ını taşımalı (çizgiler aynı yönü göstermeli;
  perspektifte birbirine yaklaşan bina çizgileri elenir). Açı = penceredeki uzunluk ağırlıklı ortalama.
- Uyarı: 1° ≤ |açı| ≤ 10° (daha küçüğü fark edilmez, daha büyüğü büyük olasılıkla bilinçli).
- Açının işareti: görüntü koordinatında (y aşağı) pozitif = çizgi sağa doğru alçalıyor ("sağ taraf aşağıda").

## Kararlar

- `FrameAnalysis.Horizon` (derece, null = baskın yatay çizgi yok). Önbellek şeması 8: `analysis.horizon REAL NULL`.
- Ruling: `AnalysisVersion` artırılmaz — ufuk notu için tüm önbelleği yeniden analiz ettirmek (1.000 RAW ≈ 60 sn / klasör)
  orantısız. Eski satırlarda not görünmez; dosya değişince ya da önbellek temizlenince gelir. Maliyet: önbellekli
  klasörlerde özellik görünmez.

## Görevler (her biri önce kırmızı test)

1. Imaging: `HorizonAnalyzer.Measure(Mat gray) → double?`; sentetik testler (+3°, −5°, düz, çizgisiz, 30° çapraz,
   çelişen iki çizgi, gürültülü sahne).
2. Core / Infrastructure: `FrameAnalysis.Horizon`, `Horizon.Describe(double?) → string?`, önbellek sütunu ve göçü.
3. App: `PhotoTileViewModel.HorizonText`; ızgara simgesi (ipucu metniyle) ve büyük önizleme notu.

## Review Focus

- Portre / iç mekânda masa, kapı, raf çizgileri: perspektifte uyarı yağmuru olmamalı.
- Dikey kareler (yön düzeltilmiş analiz karesi): açı yine yatay çizgiye göre.
- Gürültülü / yüksek ISO karede Canny çizgi uydurmamalı.
- Eski önbellek satırı (horizon NULL) hata vermemeli.
- Analiz süresine etkisi (1.000 RAW / 60 sn hedefi).

## Uygulama kararları

- Ruling: İlk yöntem (açı tepe noktasında uzunluk uyuşması) örnek sette (319 açık lisanslı kare) %9 uyarı verdi: pist
  çizgileri, kıyı çizgisi, salon zemini. Yöntem değişti: parçalar aynı doğruda birleşir; ufuk kareyi en az %80 geçmeli,
  üstü ve altı (12 px boşluk, 30 px şerit) en az 20 gri ton farklı ve fark doğru boyunca %80 tutarlı olmalı; birden çok
  adayda en üstteki seçilir; üstünde kareyi ≥ %35 geçen ve açısı > 1,5° farklı bir çizgi varsa ufuk belirsiz (null).
  Sonuç: 319 karede 2 uyarı (bir tren penceresinden eğik orman, bir salon arka planı). Bedeli: ufku kısmen kapalı (kişi,
  tekne) gerçek eğik kareler kaçabilir; not yalnız bilgi olduğu için kaçırmak yanlış uyarıdan iyidir.
- Ruling: Not eleme sebebi değil, karoda küçük döndürme simgesi + ipucu ve büyük önizleme başlığında metin. `AnalysisVersion`
  artırılmadı; eski önbellek satırlarında not çıkmaz (klasör yeniden analiz edilene kadar).

## İnceleme (Opus, 913a6fa)

Kritik yok. Önemli bulgular düzeltildi:
- Perspektifte birbirine yaklaşan iç mekân kenarları (kamera düz) not üretiyordu → ters işaretli ikinci sınır çizgisi ya
  da ufukla > 1,5° uyuşmayan dik çizgiler (kapı kasası, direk; toplam uzunluk ≥ kare yüksekliğinin yarısı) varsa ufuk
  belirsiz (`Converging_room_edges_are_not_a_horizon`, `Upright_posts_overrule_a_slanted_edge` RED→GREEN;
  `Tilted_posts_confirm_a_tilted_horizon` gerçek eğikliğin kaybolmadığını tutar).
- Dokulu karede Hough 200–340 ms → Hough'a yalnız gradyanı düşeye ±15° yakın kenar pikselleri girer, açı adımı 1°
  (`Textured_frame_is_measured_quickly` ortanca 343 → < 40 ms). Örnek sette ortanca 11,7 ms, %95 21 ms; not sayısı aynı
  (319 karede 2).

Ertelenen küçük bulgular:
- Yöntem bölümü ilk taslağı anlatıyor (başlıkta belirtildi).
- `Lines_that_disagree_are_not_a_horizon` ince çizgilerle bant boşluğu kuralına takılıyor, adındaki kuralı sınamıyor;
  yaklaşan kenarları `Converging_room_edges_are_not_a_horizon` sınıyor.
- Ufkun üstünde kareyi baştan başa geçen düz bir bulut / iskele kenarı ufuk sanılabilir (gerçekte nadir).
- Eski önbellekli klasörde yalnız yeni / değişen kareler not alır (AnalysisVersion bilerek artırılmadı).
- Tek bir uzun eğik masa kenarı, dik çizgi olmayan karanlık salonda hâlâ not üretebilir.
- Süre testi ayrı, paralel olmayan `TimingCollection` içinde (tam takım yükünde ortanca 54 ms ölçülüyordu).
