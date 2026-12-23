# Aşama 43: Aşama 36–41'in gerçek pencerede denenmesi

**Onay (2026-12-23):** kullanıcı önerilen denemeyi onayladı ("Önerilerinle devam edelim ve githuba atalım").

Debug derlemesi ayrı veri klasörüyle (`AYIKLA_DATA_DIR`) açıldı; fotoğraflar etiketli çekimin ve RealBlur gece çiftlerinin
kopyalarıydı. Pencereye tuş ve tıklama gönderildi, her adımın ekran görüntüsüne bakıldı.

| Denenen | Sonuç |
|---|---|
| `.xmp`'deki ve JPEG'in içindeki yıldız / renk, yıldız filtresi (36, 37) | doğru |
| ÇOK KARANLIK NET3 yalnız "karanlık" (38) | doğru |
| Büyük önizlemede yıldız, Ele, oklar, %100, odak haritası; sahipsiz `.xmp` sayılmıyor (40) | doğru |
| Işık izli ve çok karanlık gece çiftinde net kare öneriliyor (41) | doğru |
| Uygula → `_Elenenler` → Geri al | fotoğrafların SHA-1'i aynı |

**Denenmedi:** açık karenin arka plandaki değerlendirmeyle listeden düşmesi (40), Alt / Shift + rakam (yalnız testlerle),
Aşama 39'un bulanık kare kuralı ayrıca, sürükle-bırak, SD kart içe aktarma, çöp kutusu modu.

## Bulunan ve düzeltilenler (önce kırmızı test)

- Uygula'dan sonra yıldız filtresi kendiliğinden kapanıyordu; artık kalır (uyan kare kalmadıysa kapanır). Geri al, klasör açma ve
  içe aktarmada eskisi gibi sıfırlanır: geri gelen ya da yeni kareler gizlenmesin.
- Ekran okuyucu bazı düğme ve inceleme satırlarını sınıf adıyla okuyordu ("Avalonia.Controls.StackPanel"): İçe aktar,
  analizi durdur, karşılaştırmada Tut / Ele, inceleme listesinin satırları. "Tümünü ele / tut" artık grubun adını da söyler.
- Karşılaştırmada gece serisinin önerilen karesi daha düşük "Keskinlik" sayısı gösterebiliyor (114, diğeri 147); açıklama artık
  nedenini söylüyor. Sayılar değişmedi.

## Değiştirilmeyen

- Elenen karede verilen yıldız dosyaya yazılmaz ve Geri al'dan sonra gelmez (Aşama 29'un kararı: Ele kazanır).

## İnceleme

Bağımsız inceleme üç orta bulgu verdi, üçü de düzeltildi: uzayan karşılaştırma açıklaması tek satırda kesiliyordu; filtre Geri al'da
korununca dönen kare gizli kalabiliyordu; aynı klasöre ikinci içe aktarmada yeni kareler gizleniyordu. Düzeltmeler pencerede yeniden
denendi.

`Background_evaluation_of_a_folder_that_was_replaced_is_dropped` ara sıra kırılıyordu: testte arayüz iş parçacığı olmadığı için iki iş
üst üste biniyordu. Test tek sıraya alındı; uygulama kodu değişmedi.

Açık: tam takım yük altındayken `FolderReloadTests`'in geçici klasörü bir kez, test başlarken kayboldu. Tekrarlamadı, nedeni bulunamadı.
