# Aşama 36: Var olan XMP yıldızları ve yıldız filtresi

**Onay (2026-12-23):** kullanıcı Aşama 36'yı onayladı ("1 ve 3").

**Amaç:** Klasör açılınca yanındaki `.xmp` dosyalarında yazılı yıldız ve renkler görünsün; ızgara "en az N yıldız" ile süzülsün.

## Kararlar

- Dosyadaki değer tabandır, kullanıcının değişikliği onun üstündedir. "Uygula" yalnız dosyadakinden farklı olanları yazar:
  500 yıldızlı klasörü açmak bekleyen işlem üretmez.
- Dosyada olan yıldız / renk kaldırılırsa (0, aynı renk) Uygula onu sidecar'dan siler; onay metni bunu ayrı söyler. Uygulamanın
  tanımadığı renk adları gösterilmez ve silinmez.
- `Rating="-1"` elendi işaretidir: yıldız sayılmaz, yanındaki kırmızı etiket de gösterilmez; karar olarak da yüklenmez.
- Önerilen karede dosyada başka bir renk varsa (Lightroom'da verilmiş) otomatik yeşil onu ezmez.
- Sidecar'ı okuma kuralı yazma kuralıyla aynıdır (`XmpSidecar.Owns`): aynı adlı iki RAW'da kimin olduğu bilinemeyen okunmaz.
- Okunamayan sidecar atlanır, günlüğe sayısı yazılır. Hiçbir dosyaya yazılmaz.
- Filtre seçili filtreyle birlikte uygulanır. Tıkla: en az N; aynı yıldıza yeniden tıkla: kapat. Shift+1–5 / Shift+0.
- Süzülmüş ızgarada puanı düşürülen kare filtre yeniden uygulanana kadar yerinde kalır (yanlış tuş geri alınabilsin).

## Kapsam dışı

- JPEG / HEIC / DNG'nin içine gömülü XMP puanı (Lightroom bu biçimlerde sidecar kullanmaz).

## İnceleme

Bağımsız inceleme 5 bulgu verdi, hepsi önce kırmızı testle düzeltildi:
- Yazma sürerken yeniden puanlanan karenin yeni puanı kayboluyordu → beklemede kalır.
- Değiştirilmeyen alan da yazılıyor, arada Lightroom'da yapılan değişikliği eziyordu → yalnız değişen alan yazılır.
- Otomatik yeşil tanınmayan etiket adını ("Rot") eziyordu → yalnız boş etikete yazılır.
- Önerilen karede elle kaldırılan yeşil geri yazılıyordu → bu klasör açıkken geri gelmez.
- Büyük önizlemede Shift+rakam açık kareyi gizleyip kısayollarını kilitliyordu → orada çalışmaz.

Ertelenen: Alt+rakam filtreleri büyük önizlemede aynı kilidi hâlâ yapabilir (önceden de vardı); durum çubuğu `.xmp`
dosyalarını "desteklenmeyen dosya" diye sayar.
