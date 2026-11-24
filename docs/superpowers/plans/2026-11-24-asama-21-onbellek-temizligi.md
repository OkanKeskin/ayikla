# Aşama 21: Önbellek temizliği (elle, çöp kutusuna)

**Amaç:** Önbellek (küçük resimler + SQLite) sınırsız büyümesin; kullanıcı ayarlardan boyutu görüp onayla temizleyebilsin.
Kalıcı silme yok (Bölüm 2.3): küçük resim klasörü tek parça çöp kutusuna gider, veritabanından yalnız satır çıkarılır.

**Kullanıcı kararı (2026-11-24):** "Elle, çöp kutusuna". Kendiliğinden hiçbir şey olmaz.

## Kapsam

1. **Çöp kutusu klasör alır.** `WindowsTrashService` / `MacTrashService` / testlerdeki `FakeTrash` klasörü de gönderir
   (Windows: boyut = içindeki dosyaların toplamı; politika kontrolü aynen; sonra ne dosya ne klasör kalmalı).
   Geri yükleme de klasörde çalışır.
2. **Çöp kutusunda yer kontrolü (yalnız önbellek temizliği).** Çöp kutusu dolarsa Windows en eski öğeleri kalıcı siler;
   kullanıcının (ve Ayıkla'nın "çöpe gönder" modunun) geri alınabilir dosyaları gitmesin. Boş yer < klasör boyutuysa
   temizlik küçük resimlere dokunmaz ve sebebini söyler.
3. **`CacheMaintenance` (Infrastructure/Caching).**
   - `MeasureAsync` → küçük resim bayt / adet, veritabanı bayt (db + wal).
   - `CleanAsync(keep)`: `thumbs` → `thumbs-temizlik-zaman` adı değişir (kullanımdaysa birkaç deneme), yeni `thumbs`
     açılır, açık klasörün (`keep`) küçük resimleri geri taşınır, eski klasör çöpe gider. Gönderilemezse klasör yerinde
     kalır ve uyarıda yolu yazılır; bir sonraki temizlik önceki `thumbs-temizlik-*` klasörlerini de dener.
   - Veritabanı: diskte artık bulunmayan fotoğrafların satırları (photos + analysis) silinir, sonra `VACUUM`.
     Sürücüsü / paylaşımı şu an bağlı olmayan yollar korunur (çıkarılmış harici disk arşivi yeniden analiz edilmesin).
4. **Arayüz.** Ayarlar panelinin altında "Önbellek" bölümü: boyut metni, "Önbelleği temizle…" düğmesi → onay penceresi
   (boyut ve ne olacağı) → sonuç metni. Analiz / içe aktarma sürerken düğme kapalı.

## Testler (TDD)

- Infrastructure: klasör çöpe gider (FakeTrash), ölçüm, açık klasörün küçük resimleri korunur, diğerleri çöpe gider,
  kullanımdaki klasörde uyarı + veritabanı yine temizlenir, çöp reddederse klasör yerinde + uyarı, önceki artık klasör
  süpürülür, yer yetmezse dokunulmaz, eksik dosya satırı silinir / var olan ve bağlı olmayan sürücüdeki korunur.
- Gerçek çöp kutusu (AYIKLA_RECYCLE_TESTS=1): klasör gönderilir ve geri yüklenir.
- App: ölçüm metni, onay reddedilirse hiçbir şey olmaz, onaylanınca açık karelerin yolları `keep` olarak gider,
  analiz sürerken komut kapalı.
