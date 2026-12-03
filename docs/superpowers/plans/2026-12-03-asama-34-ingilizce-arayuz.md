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
