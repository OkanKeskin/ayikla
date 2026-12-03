# Aşama 33: Eleme sebepleri XMP anahtar kelimesi olarak

**Amaç:** "Sadece etiketle (XMP)" modunda (Bölüm 8.2.1) elenen kare Lightroom'da yalnız kırmızı etiket ve −1 puan taşır;
fotoğrafçı *neden* elendiğini göremez. Aşama 33 sebepleri `dc:subject` anahtar kelimeleri olarak yazar: Lightroom,
Bridge, Capture One, darktable ve digiKam bu alanı okur; fotoğrafçı "Ayıkla: Bulanık" ile süzebilir.

**Spec:** `CLAUDE.md` 8.2.1 (mevcut XMP'nin üzerine yazılmaz, birleştirilir), 8.3 (geri alma), 2.5 (onaysız işlem yok).

## Global Constraints

- Yalnız XMP modunda; taşıma / çöp modlarında dosyaya yazılmaz (sidecar dosyayla birlikte taşınır, değişmez).
- Kullanıcının kendi anahtar kelimeleri ve diğer tüm alanlar aynen kalır. Yalnız "Ayıkla: " ile başlayanlar uygulamanındır.
- İşlem günlüğü önceki içeriği zaten saklar: geri alma değişmeden çalışır.

## Kararlar

| Durum | Yazılan anahtar kelimeler |
|---|---|
| Elenen | `Ayıkla: Elendi` + her sebep: `Ayıkla: Bulanık`, `Ayıkla: Karanlık`, `Ayıkla: Patlak`, `Ayıkla: Göz kapalı (olası)`, `Ayıkla: Benzer kare` |
| Önerilen (yeşil) | `Ayıkla: Önerilen` |
| Yıldız / renk, önceki "elendi" kaldırılıyorsa | Ayıkla'nın eleme kelimeleri silinir |
| Yıldız / renk, diğer | dokunulmaz |

- Yeniden ayıklamada önceki "Ayıkla: " kelimeleri yenisiyle değiştirilir (bayat sebep kalmaz).
- Yalnız düz `dc:subject` (`rdf:Bag`); `lr:hierarchicalSubject` yazılmaz (YAGNI; düz kelime her programda görünür).
- Ruling: ayarlara aç/kapa anahtarı eklenmedi — XMP modunu seçen zaten sidecar yazılmasını istiyor, kelimeler birleşir ve
  geri alınır. Bedeli: kelime istemeyen kullanıcı Lightroom'da "Ayıkla" kelimelerini silmek zorunda.

## Görevler (her biri önce kırmızı test)

1. Core: `CullKeywords.For(ActionKind, IReadOnlyList<CullReason>) → IReadOnlyList<string>`, `CullKeywords.IsOwn(string)`.
2. Infrastructure: `XmpSidecar.Create / Merge` yeni `reasons` parametresi; `FileActionService.Tag` sebepleri geçirir.
   Testler: yeni sidecar'da elenen kelimeleri; mevcut Bag'deki "düğün, nikah" korunur; bayat "Ayıkla: Karanlık" yenisiyle
   değişir; önerilen kare; yıldız elenmeyi kaldırınca kelimeler gider, kullanıcınınkiler kalır; Bag boşalınca
   `dc:subject` kalkar; öznitelik biçimli `dc:subject="x"` korunur; uygula → geri al sonrası sidecar bayt bayt aynı.

## Review Focus

- Lightroom'un yazdığı farklı biçimler: `dc:subject` ikinci bir `rdf:Description` içinde, `rdf:Seq`, boş Bag.
- Türkçe karakterler ve XML kaçışları (`&`, `<`) içeren kullanıcı kelimeleri.
- Aynı kelimenin iki kez yazılmaması (sebep listesi tekrarlı gelirse).
- Geri alma sonrası sidecar'ın birebir önceki hali.
- RAW + JPEG çiftinde tek sidecar.

## Uygulama kararları

- Ruling: `Attribute_form_keyword_is_kept_as_a_list_item` uygulamadan sonra yazıldı ve ilk çalıştırmada geçti (kırmızısı
  görülmedi); öznitelik biçimini çeviren kod aynı adımda eklenmişti. Bedeli: test o yolu yanlış nedenle doğruluyor
  olabilir (incelemede bakılacak).
- Ruling: `XmpSidecarTests.Merge_keeps_develop_settings_and_keywords` artık "Ayıkla: Elendi" kelimesini de bekliyor
  (davranış bilerek değişti; kullanıcının kelimeleri sırasıyla korunuyor).
- Ayarlar panelindeki XMP bilgi metnine anahtar kelimeler eklendi.

## İnceleme (Opus, f0a5076)

Kritik yok. Önemli bulgular düzeltildi (her biri RED→GREEN):
- Düz metin `<dc:subject>gelin</dc:subject>` karışık içeriğe dönüşüyordu → metin liste öğesi olur
  (`Plain_text_subject_becomes_a_list_item`).
- Lightroom'un geri yazdığı `lr:hierarchicalSubject` içinde bayat "Ayıkla: " kelimeleri kalıyordu → oradan da silinir,
  oraya yazılmaz (`Stale_keywords_are_removed_from_the_lightroom_hierarchy_too`).
- Önceden elenmiş kare önerilince −1 puan ile "Önerilen" çelişiyordu → önerme de −1 puanı kaldırır
  (`Recommending_an_earlier_rejected_frame_clears_the_reject`).
- Arayüz dili kelime tanımayı bozabilirdi → önek dosyaya yazılmış veri olarak sabit; "Önerilen" `IsRecommended` ile
  tanınır, Aşama 34 İngilizcesini ekler (`Prefix_is_stored_data_and_never_changes`).

Ertelenen küçük bulgular:
- Öznitelik biçimli kelime kırpılmıyor (`" Ayıkla: Elendi"` iki kez kalabilir).
- `rdf:Alt` korunuyor; yalnız x-default okuyan program kelimelerimizi görmeyebilir.
- `dc` önekini başka ad alanına bağlayan Description'da yazma hatası (dosyaya dokunulmaz, hata raporlanır).
- Silinen öğelerden boş girinti satırları kalır (geçerli XML).
- Yıldız verilen önerilen kare yeşil etiket alır ama "Ayıkla: Önerilen" kelimesini almaz.
- Yeni bir eleme sebebi eklenirse `CullKeywords` İngilizce enum adını yazar (tüm değerleri eşleyen test yok).
