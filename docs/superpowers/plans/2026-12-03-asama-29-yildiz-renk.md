# Aşama 29: Yıldız puanı ve renk etiketi

**Karar (2026-12-03):** kullanıcı "bu belirttiğin 6 yeni özelliği de planlayıp geliştir" dedi (/goal). Sıra: 29 yıldız / renk,
30 iki kamera saat farkı, 31 sahne gruplama, 32 eğik ufuk, 33 Lightroom anahtar kelimeleri, 34 İngilizce arayüz.
Şartname Bölüm 12'deki "yıldız puanı ve renk etiketlerini uygulama içinden verme" fikri.

**Amaç:** Ayıklamadan sonraki seçki adımı uygulamada yapılabilsin: tutulan karelere 1–5 yıldız ve renk etiketi verilir,
`.xmp` sidecar'a yazılır, Lightroom / Bridge aynen okur.

## Kararlar

- Kısayollar Lightroom / Photo Mechanic geleneği: 1–5 yıldız, 0 yıldızı kaldırır; 6 kırmızı, 7 sarı, 8 yeşil, 9 mavi
  (aynı renge tekrar basmak etiketi kaldırır). Filtre kısayolları 1–8 → **Alt+1–8** (fotoğrafçının kas hafızası
  yıldızlar için; filtre kısayolu arayüzde yazılı değildi).
- Puan / renk yalnız bellekte (kararlar gibi) tutulur; dosyaya **yalnız "Uygula" onayıyla** yazılır (Kural 5), her modda
  XMP ile (taşıma / çöp modunda tutulan kare de puanını alır), işlem günlüğüne girer, geri alınabilir.
- Elenen karenin puanı yazılmaz (Ele kazanır: Rating −1, kırmızı). Önerilen karede kullanıcının rengi yeşilin önüne geçer;
  rengi yoksa XMP modunda yeşil kalır.
- XMP birleştirme: yalnız verilen alan değişir (yalnız yıldız verildiyse var olan renk etiketi korunur ve tersi).
- Renk adları Lightroom varsayılanı: Red, Yellow, Green, Blue, Purple.
- Çıkarılabilir sürücü: değişmez, dokunulmaz.

## Görevler (her biri önce kırmızı test)

1. Core: `ColorLabel`, `PhotoMark(int Rating, ColorLabel Label)`; `ReviewSession.GetMark / SetRating / ToggleLabel /
   MarkedCount`; `ActionKind.Mark`, `ActionRequest.Mark`; `ConfirmationText` puan cümlesi.
2. Infrastructure: `XmpSidecar.Create / Merge` puan ve rengi yazar, diğer alanları korur; `FileActionService` Mark isteğini
   her modda XMP ile işler, geri alınır.
3. App: `PhotoTileViewModel.Rating / Label` (yıldız metni, renk noktası), `ReviewViewModel.BuildRequests / CanApply`,
   klavye (0–9, Alt+1–8 filtre), büyük önizleme ipucu metni, ızgara hücresinde yıldız ve renk.

## Ertelenenler

- Puana göre filtre ve çoklu seçimle toplu puan (ileride).
- Var olan XMP'deki puanı açılışta okuyup göstermek (bugün sidecar okunmuyor).

## İnceleme (Opus, 5f40dfb..be3f865)

Kritik yok. Önemli bulgular düzeltildi:
- Taşıma / çöp modunda Uygula / Geri al sonrası yeniden taramada yıldız ve renkler kayboluyordu → aynı klasörde işaretler yeni oturuma taşınır (`Stars_survive_the_folder_reload_after_apply` RED→GREEN).
- Sonuç mesajı puanlanan kareleri "taşındı" sayıyordu → `ActionResult.Marked` ayrı sayılır (`Rated_photos_are_not_reported_as_moved` RED→GREEN).
- Önceki "elendi" işareti (−1, kırmızı) yıldız / renk verilen karede kalıyordu → Mark yazımı bu işareti temizler (`Rating_a_photo_clears_an_earlier_reject_marker`, `Labelling_a_photo_clears_an_earlier_reject_rating` RED→GREEN); ayarlarda elenenlerin −1 puanla bulunması gerektiği yazıldı.

Ertelenen küçük bulgular:
- Aynı klasörde aynı adlı iki RAW (DSC_0001.NEF + DSC_0001.ARW) tek sidecar paylaşır; taşınan diğerinin yıldızlarını götürebilir.
- XMP modunda yalnız yıldızlı önerilen karenin otomatik yeşili onay metninde "önerilen" diye anılmaz.
- XMP modunda geri almadan sonra ızgarada yeni yıldızlar görünmeye devam eder (kararlarla aynı davranış).
- Karşılaştırma görünümünde yıldız verilemez; Alt+1–8 filtre kısayolu arayüzde yazmıyor.
- Alt+rakam Windows'ta sistem sesi çıkarıyor mu, elle kontrol edilmeli.
- Mor etiketin tuşu yok; 0 / renk kaldırma sidecar'daki eski değeri silmez; `SolidColorBrush` yerine `ImmutableSolidColorBrush`.
