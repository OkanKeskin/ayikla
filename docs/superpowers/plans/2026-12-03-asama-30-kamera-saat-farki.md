# Aşama 30: İki kamera saat farkını düzeltme

**Amaç:** İki (ya da daha çok) gövdeyle çekilen bir çekimde kameraların saatleri saniyeler / dakikalar / saatler kaymış olabilir.
O zaman bir kameranın kareleri yanlış zamana düşer: 15 dakikalık bölümler (Bölüm 6.1) farklı sahneleri karıştırır, göreceli
eşikler bozulur, seri gruplama (Bölüm 5.6) iki kameranın aynı anını bulamaz. Uygulama farkı bulur, **önerir**; kullanıcı
onaylarsa yalnız uygulama içinde düzeltilir (dosyalara, EXIF'e dokunulmaz).

## Yöntem (kural tabanlı, model yok)

- Kamera kimliği: EXIF model + gövde seri numarası (`BodySerialNumber`, 0xA431; yazmayan kamerada yalnız model). Aynı model
  iki gövde seri numarasıyla ayrılır; seri yazmayan aynı model iki gövde ayrılamaz (bilinen sınır).
- Fark: kareleri en çok olan kamera referans. Diğer kameranın her karesi için referans karelerle zaman farkları (±4 saat)
  2 saniyelik kutulara sayılır. Fotoğrafçılar önemli anları (öpücük, pasta, yüzük) aynı anda çeker: gerçek farkta keskin bir
  tepe oluşur. Tepe kutusu ve komşularındaki farkların medyanı = önerilen fark.
- Güven: tepe en az 20 eşleşme ve diğer kameranın karelerinin %15'i; ±1–10 dakikalık kaydırmalardaki rastlantı ortalamasının
  (+1) en az 4 katı; tepeden en az 1 dakika uzaktaki en büyük rakip tepenin en az 2 katı (bağımsız zaman çizelgelerinde
  sahte tepe çıkmasın; ruling: 30 tohumlu bağımsız çekimde öneri yok). Her kameranın en az 20 karesi olmalı. |fark| < 3 sn
  önerilmez (seri penceresi; fark etmez).
- Hız: kareler zamana göre sıralanıp pencereyle taranır; 5.000 karede < 200 ms. Metrik listesi başına bir kez hesaplanır.

## Kararlar

- Öneri hassasiyet önerisiyle aynı yerde (inceleme paneli üstü): "ILCE-7M4 saati ILCE-7RM4A'dan 1 dk 23 sn ileri görünüyor.
  Düzeltilirse seri ve bölümler doğru kurulur (dosyalara dokunulmaz)." [Kapat] [Düzelt]. Düzeltildikten sonra durum satırı
  ve [Geri al].
- Düzeltme analiz önbelleğine değil, metrik toplanırken uygulanır (çekim zamanı + fark); yeni klasör açılınca sıfırlanır.
- Önbellek şeması 6: `photos.camera_serial`; eski satırlar bir kez unutulur (meta veri yeniden okunur, dosyaya dokunulmaz).

## Görevler (her biri önce kırmızı test)

1. Imaging / Infrastructure: `PhotoMetadata.CameraSerial`, `MetadataReader` okur, önbellek sütunu ve göçü.
2. Core: `PhotoMetrics.Camera`; `CameraClock.Suggest(batch)` → `ClockSuggestion(Camera, Reference, Offset, Matches)`;
   sentetik testler (gerçek fark bulunur, bağımsız zaman çizelgeleri öneri vermez, tek kamera, az kare, küçük fark, hız).
3. App: `ReviewViewModel` öneri / düzelt / geri al; metrik toplarken fark; panel bağlaması.

## Uygulama notları

- Ruling: plandaki "en az 12 eşleşme" bağımsız zaman çizelgelerinde sahte öneri verdi (tohum 3 ve 4'te 24 eşleşme) → 20
  eşleşme + %15 pay + rakip tepe oranı eklendi. Maliyet: az ortak anı olan (≤ 20) çekimde öneri çıkmaz.
- Ruling: önbellek şeması 6 göçü `photos` satırlarını bir kez siler (meta veri yeniden okunur); v1 göç testi bu davranışa
  güncellendi. Maliyet: yükseltmeden sonraki ilk açılışta EXIF bir kez daha okunur.
- Düzeltme aynı klasörün yeniden yüklenmesinde (Uygula / Geri al) kalır, başka klasörde sıfırlanır.
