# Aşama 37: JPEG'in içindeki yıldız ve renk

**Onay (2026-12-23):** kullanıcı "37 ye başla" dedi. Aynı mesajda `ÇOK KARANLIK NET3` için "karanlık ama net, karanlık olarak
işaretlenmeli" dedi: testlerin beklentisi zaten buydu (Orta ve Yüksek'te Dark), kod değişmedi.

**Amaç:** Lightroom JPEG'in puanını yandaki `.xmp`'ye değil fotoğrafın içine (APP1 XMP) yazar; fotoğraf makineleri de puanı
buraya yazar. Bunlar da ızgarada görünsün ve süzülebilsin.

## Kararlar

- Fotoğraf dosyası yalnız okunur (`FileAccess.Read`), hiçbir zaman yazılmaz. Yalnız JPEG; görüntü çözülmez, SOS'a kadar olan
  başlık bölümleri gezilir. RAW + JPEG çiftinde JPEG'e bakılır.
- Alan alan öncelik: sidecar'da yazılı alan (0 ve boş etiket dahil) kazanır, yoksa JPEG'in içindeki.
- Fotoğrafın içindeki yıldız / renk kaldırılırsa sidecar'a açıkça `Rating="0"` / `Label=""` yazılır; yoksa geri gelirdi.
- Sidecar yokken yalnız JPEG'dekinden farklı alan yazılır: dokunulmayan alan Lightroom'da değişirse yeni değeri görünür.
- Klasör açılışı beklemez: önce sidecar'lar, JPEG'lerin içi arka planda. Aynı klasörün yeniden yüklenmesinde (Uygula / Geri al)
  hepsi birlikte okunur ki JPEG'deki yıldızın bekleyen kaldırması kaybolmasın.

## Bilinen sınırlar

- Ayıkla'da değiştirilen alan sidecar'dadır ve önceliklidir: aynı alan sonra Lightroom'da değişirse burada eski değer görünür.
- HEIC / PNG / DNG içindeki puan okunmaz. Lightroom JPEG için sidecar okumaz (ayarlarda yazılı).

## İnceleme

Bağımsız inceleme 4 bulgu verdi, hepsi önce kırmızı testle düzeltildi:
- Arka plan okuması bitmeden verilen yıldız, JPEG'in içindeki rengi (ve tersi) silme sayıyordu → değişiklikler alan alan taşınır.
- Yeni sidecar'a dokunulmayan eski alan yazılabiliyordu → yalnız kullanıcının değiştirdiği alan yazılır.
- Otomatik yeşil, henüz okunmamış JPEG rengini gizleyebiliyordu → yazarken fotoğrafın içine bakılır.
- Sidecar'ı silinmiş önerilen karede yıldız kaldırmak "beklenmeyen hata" veriyordu.

Lightroom'un kendi kaydettiği JPEG ile denenmedi (yerel setlerde yıldızlı JPEG yok); ExifTool ile yıldız yazılmış gerçek
fotoğraf kopyalarında doğrulandı.

Açık konu: `ÇOK KARANLIK NET3` (karanlık ama net) Yüksek hassasiyette ayrıca "bulanık" işaretleniyor.
