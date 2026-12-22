# Aşama 35: Ertelenen küçük bulgular ve test ortamı

Amaç: Aşama 27–34'te ertelenen bulgulardan veri kaybı ya da yanlış etiket üretebilenleri kapatmak; `main`'de düşen 3 testi düzeltmek.

## Test ortamı

- `NoTrainedModelsTests` git dışındaki `artifacts/` altındaki kopyaları tarıyordu: klasör dışlandı.
- `WeddingShoot` seti `_Elenenler` alt klasörünü de okur (kullanıcı seti uygulamada ayıklamış; dosyalar yerinde bırakıldı).
- Hız testleri (5.000 / 10.000 kare) diğer test projeleriyle aynı anda çalıştırılınca düşer; tek başına çalıştırılmalı.

## Kapanan bulgular

- Aynı adlı iki RAW (`DSC_0001.NEF` + `.ARW`): ortak `.xmp` taşınmaz, çöpe gitmez, etiketlenmez (kimin olduğu bilinemez);
  ikisi de elenirse sonuncuyla gider. XMP modunda etiketlenemeyen kare hata olarak raporlanır.
- XMP modunda yıldız / renk verilen önerilen kare "Ayıkla: Önerilen" kelimesini alır.
- Öznitelik biçimli anahtar kelime kırpılır.
- Ayar dosyasında bilinmeyen dil yalnız dili Türkçe yapar; diğer ayarlar korunur.
- İngilizce: "Preview could not be read", "Action result", "Lower eyes closed sensitivity", "person 2 from the left".
- Her eleme sebebinin anahtar kelimesi olduğunu denetleyen test.

## Ertelenenler

- Puana göre filtre ve var olan XMP puanlarını açılışta okumak (yeni özellik; sonraki aşama adayı).
- `MaxOffset` 4 saat; `rdf:Alt`; karşılaştırma görünümünün sanallaştırılması; Aşama 27–34 listelerindeki diğer maddeler.
