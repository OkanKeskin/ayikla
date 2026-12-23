# Aşama 40: büyük önizlemede kaybolan kare, `.xmp` sayımı

**Onay (2026-12-23):** kullanıcı bu iki küçük işi sıradaki aşama olarak seçti (Aşama 36'da ertelenmişti).

**Sebep:** karar, yıldız ve renk tuşları yalnız ızgarada görünen seçili kareye çalışır. Büyük önizlemede açık kare listeden
düşünce ekranda kalıyor ama tuşlar çalışmıyordu. İki yolu vardı: Alt+rakam filtresi ve arkada biten değerlendirme (ör.
"en az 3 yıldız" açıkken karenin yıldızı düşürülür, sonra analiz biter).

**Karar:**
- Büyük önizlemede açık kareye tuşlar her zaman çalışır. Kapanınca eski kural geçerlidir: görünmeyen kareye karar verilmez.
- Açık kare listeden düştüyse ok tuşları listenin başına atlamaz, çekimdeki yerinden sürer.
- Alt+rakam büyük önizlemede çalışmaz (Shift+rakam gibi, Aşama 36); filtre ızgarada değiştirilir.
- `.xmp` dosyaları "desteklenmeyen dosya atlandı" sayısına girmez (fotoğrafı yanında olmayanlar da).

## İnceleme

Bağımsız inceleme üç bulgu verdi, üçü de düzeltildi (ilk ikisi kırmızı testle):

- `C`, listeden düşen karede karşılaştırmayı açmıyordu.
- Listeden düştükten sonra yeniden puanlanıp filtreye uyan kare, önizleme kapanınca ızgarada görünmüyordu.
- README, Alt+rakam ve Shift+rakamın yalnızca ızgarada çalıştığını söylemiyordu.
