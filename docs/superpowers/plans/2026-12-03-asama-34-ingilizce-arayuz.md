# Aşama 34: İngilizce arayüz

**Amaç:** Bölüm 12 "Çoklu dil desteği (Türkçe / İngilizce)". Arayüzdeki tüm kullanıcıya görünen metinler İngilizce de
sunulur; dil ayarlardan seçilir. Varsayılan Türkçe.

**Spec:** `CLAUDE.md` 9 (arayüz), 12.

## Global Constraints

- Varsayılan dil Türkçe; mevcut davranış ve tüm Türkçe metinler aynen kalır (mevcut testler değişmez).
- Günlük (log) mesajları geliştirici içindir: Türkçe kalır.
- XMP anahtar kelimelerinin öneki ("Ayıkla: ") dilden bağımsızdır; kelimenin kendisi arayüz diliyle yazılır, eski
  kelimeler önekten tanınır (Aşama 33).

## Kararlar

- Core: `Ayikla.Core.Localization.L`: `T(string tr, string en)`, `Current`, `Culture` (tr-TR / en-US, sayı biçimi),
  `SetDefault(UiLanguage)` (açılışta bir kez), `Use(UiLanguage) → IDisposable` (testler için AsyncLocal; paralel testler
  birbirini etkilemez).
- App XAML: `{l:T Anahtar}` işaretleme uzantısı, metinler `UiText` sözlüğünde (anahtar → Türkçe, İngilizce). Satır içi
  çift yerine anahtar: Türkçedeki kesme işareti (`Lightroom'da`) işaretleme sözdizimini bozar.
- Ruling: dil değişikliği yeniden açılışta geçerli (canlı geçiş yok). Gerekçe: metinler `ProvideValue` anında okunur;
  canlı geçiş her metni bağlamaya çevirir. Bedeli: kullanıcı uygulamayı yeniden açar (ayarda belirtilir).
- `AppSettings.Language` (yoksa Türkçe); ayarlar panelinde "Dil / Language" seçimi.

## Görevler (her biri önce kırmızı test)

1. Core `L` + `UiLanguage`; testler: varsayılan Türkçe, `Use` kapsamı dışında etkisiz, kültür.
2. Infrastructure `AppSettings.Language` gidiş-dönüş; eksikse Türkçe.
3. App: `TExtension`, `UiText`; açılışta `L.SetDefault`; ayar seçimi. Koruma testleri: her `{l:T X}` anahtarı sözlükte
   var ve iki dili de boş değil; görünümlerde Türkçe harf içeren sabit metin kalmamış.
4. Çeviri: görünümler, ViewModel'ler, Core metinleri (sebep başlıkları, açıklamalar, onay metni, ufuk), Infrastructure'ın
   kullanıcıya gösterilen hata metinleri. İngilizce örnek testler (ör. onay metni, sebep açıklaması).
5. Ekran görüntüsüyle İngilizce arayüz kontrolü.

## Review Focus

- Sayı ve tarih biçimi İngilizcede nokta / en-US.
- Türkçe metinler birebir aynı kaldı mı (mevcut testler + elle karşılaştırma).
- Çeviride yer tutucu / sayı kaybı (`{0}`, yüzde, çoğul).
- Uzun İngilizce metinlerin dar panellere sığması.
- Klavye kısayol harfleri (P / X / U) her iki dilde aynı.

## Uygulama kararları

- Çeviri üç ayrık dosya kümesinde paralel yapıldı (görünümler + `UiText`; App C#; Core + Infrastructure), her biri kendi
  kopyasında testleri yeşil; birleşik hâlde tüm takımlar yeşil (Core 449, Infrastructure 216, Imaging 347, App 198).
- Ruling: XMP anahtar kelimeleri arayüz diliyle yazılır ("Ayıkla: Blurry"); önek sabit ("Ayıkla: "), "Önerilen" her iki
  dilde tanınır. Bedeli: iki dil arasında geçen kullanıcının dosyalarında iki dilli kelime olabilir (yeniden ayıklamada
  önekten tanınıp değiştirilir).
- Ruling: önbelleğe yazılmış hata metinleri (önizleme alınamadı, dosya yok) analiz anındaki dilde kalır; kare yeniden
  analiz edilince güncellenir. Bedeli: dil değiştikten sonra eski hatalı karelerde Türkçe metin.
- Ruling: kullanıcıya gösterilen ve aynı zamanda günlüğe yazılan durum metinleri İngilizce arayüzde günlüğe de İngilizce
  düşer; yalnız günlüğe giden mesajlar Türkçe kalır.
- `Workflows.All` ve sınırlama metinleri sabit değil hesaplanan özellik (dil testlerde kapsamla değişebilsin).
- Ekran görüntüsüyle denetlendi (geçici veri klasörü, açık lisanslı örnek klasör): ana pencere, filtreler, inceleme
  paneli, ayarlar. "Best of each moment" filtre satırında sayıyla çakışıyordu → etiket kırpılır, sayıya boşluk.

## İnceleme (Opus, 93d4e03)

Kritik yok. Önemli bulgu düzeltildi:
- İnceleme listesindeki Tut / Ele / Karşılaştır ekran okuyucu adları XAML `StringFormat` içinde Türkçe kalıyordu ve koruma
  testi `{` ile başlayan değerleri atlıyordu → adlar satır görünüm modelinde `L.T` ile; koruma testi `StringFormat`,
  `FallbackValue`, `TargetNullValue` içindeki metni de yakalar (`Bindings_carry_no_untranslated_text` RED→GREEN).

Ertelenen küçük bulgular:
- İngilizcede çöp kutusu her yerde "Recycle Bin"; macOS'ta "Trash" olmalı.
- "Önizleme alınamadı" iki farklı İngilizceyle çevrilmiş ("Preview could not be read" / "Preview unavailable");
  rapor penceresi varsayılan başlığı ile çağrılan başlık farklı ("Action result" / "Operation result").
- Ayar dosyasında bilinmeyen dil değeri (`2`) Türkçe gösterir ama yeniden açılış notu kalır; `"German"` gibi ad tüm
  ayarları varsayılana döndürür (diğer enum ayarlarıyla aynı davranış).
- İşletim sistemi İngilizceyken Türkçe arayüzde analiz sayacı artık Türkçe binlik ayırıcı kullanıyor (1.200).
- `ConfirmationText.Order` her elenen kare için yeniden kuruluyor (önemsiz maliyet).
- İngilizce ifade: "Lower Eyes closed sensitivity…" (büyük harf), "person 2 from left".
- Koruma testi `Setter Value`, `App.axaml`, `Theme/*.axaml` dosyalarını taramıyor; değerde `=` varsa yalnız son parçaya
  bakıyor.
