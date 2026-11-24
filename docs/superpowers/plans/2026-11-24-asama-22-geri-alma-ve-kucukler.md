# Aşama 22: Çöp kutusundan hızlı geri alma ve biriken küçük bulgular

**Kullanıcı onayı (2026-11-24):** "önerinden devam edelim".

## 1. Toplu çöp geri yükleme

Sorun: `WindowsTrashService.Restore` her dosya için çöp kutusundaki tüm `$I` dosyalarını okuyor ve ayrı bir STA iş
parçacığında Shell.Application ile çöpteki tüm öğeleri geziyor. N dosyalık geri alma ≈ N × (çöpteki öğe sayısı) COM çağrısı.

- `ITrashService.RestoreAll(receipts)` → her makbuz için hata metni ya da null (sıra korunur). Varsayılan uygulama tek tek
  `Restore` çağırır (macOS, testlerdeki sahte çöp).
- Windows: `$I` dosyaları bir kez okunur (özgün yol → en yeni uygun öğe), tek STA iş parçacığı, tek Shell.Application,
  çöp öğeleri bir kez gezilir, eşleşenler "undelete" edilir, sonra her dosyanın yerinde olduğu doğrulanır.
- `FileActionService.Undo`: çöpe gönderilmiş adımlar tek `RestoreAll` ile; diğer adımlar eskisi gibi. Çift bölünmez
  geri yüklemesi (`SendToTrash` hatası) de toplu.
- Ölçüm: gerçek çöp kutusu testi (AYIKLA_RECYCLE_TESTS=1) 40 dosyayı gönderip toplu geri yükler; süre önce / sonra raporlanır.

## 2. Küçük bulgular (Aşama 20–21'den)

- Önbellek: boyut ölçümü sırasında beklenmeyen hata uygulamayı düşürmesin; çöp kutusu reddettiğinde "temizlendi: 0 MB"
  yerine sebep; aynı sonuç art arda gelince de bildirim yenilensin; VACUUM başarısızsa kayıt silme yine raporlanır (uyarı);
  temizlikte bir klasörün boyutu okunamazsa kalanı atlanmasın; ölçüm önceki temizlikten kalan klasörleri de sayar;
  ölçüm onaydan önce başarısızsa onay metni "(0 MB)" demez.
- İçe aktarma: durdurulan içe aktarmanın hata listesi denenmemiş dosyaları da söyler; RAW kaybolup JPEG kaldıysa RAW
  "Kartta bulunamadı" der; günlükte "aynı adlı" → "aynı boyutlu".
