# Aşama 41: Açık veri setleriyle ölçüm ve gece serisinde önerilen kare

**Kullanıcı isteği (2026-12-23):** "Önerilerinden devam et, şu an sana örnek veremiyorum. Hugging Face'den veri seti falan
bulabilir misin". Gerçek çekim yerine açık lisanslı veri setleri kullanıldı.

## Kullanılan setler (git'e eklenmez, yalnız ölçüm için indirildi)

| Set | Lisans | Ne ölçüldü |
|---|---|---|
| `Illaitar/deblurring-test-sets`, `realblur_j_test` | CC BY 4.0 | 50 sahne, 980 gerçek net / sarsıntılı çift (her karenin CRC'si doğrulandı) |
| `khangly/z30-moon-burst` | CC BY 4.0 | Nikon Z30, 173 JPEG'lik gerçek seri + 4 NEF, EXIF zamanlarıyla |
| `MichalMlodawski/closed-open-eyes` | ODC-BY | 300 kapalı + 300 açık göz; **yapay zekâyla üretilmiş**, gerçek fotoğraf kanıtı sayılmaz |

Setler yalnız ölçüm içindir; hiçbir model eğitilmedi (Kural 1).

## Bulgular

1. **Gece serisinde sarsıntılı kare öneriliyordu (düzeltildi).** 976 seri çiftinin 40'ında. Sarsıntıda uzayan ışık izleri en
   keskin 3 hücreyi şişiriyor (scene118: net 113, sarsıntılı 224); çok karanlık sahnede de iki kare berabere kalıp biraz daha
   parlak olan kazanıyor (scene230).
2. **Yüzde göz kuralı bulanık kareyi öne geçirebiliyor (değiştirilmedi).** scene130'daki afişte gülümseyen yüz net karede
   "gözü kapalı (olası)" sayılıyor, bulanık karede sayılmıyor; 4 çift. Bölüm 5.6 "önce göz durumu" diyor: kullanıcı kararı.
3. **Bulanık yakalama düşük (değiştirilmedi).** 50 farklı gece sahnesi tek segment sayılınca sarsıntılı karelerin 259 / 980'i
   Orta'da işaretleniyor, net karelerin 36'sı (3 sahne) yanlış işaretleniyor. Bilerek zor bir kurulum: gerçek çekimde sahneler
   daha benzer.
4. **Tekil karede kapalı göz neredeyse hiç işaretlenmiyor (değiştirilmedi).** 300 kapalı gözün 1'i; açık gözlerin hiçbiri yanlış
   işaretlenmedi. Aşama 26'nın bilinçli kararı (kural tabanlı ölçü de düşük olmalı).
5. **Nikon Z30 dosyaları sorunsuz.** NEF ve JPEG zamanları aynı, 173 kare okundu.

## Düzeltme

- `PhotoMetrics.OverallSharpness`: odak haritası hücrelerinin geometrik ortalaması. Önbellekteki hücrelerden hesaplanır, analiz
  sürümü değişmez. 980 çiftin hepsinde net kare daha yüksek (en keskin 3 hücre 22 çiftte ters).
- `BurstGrouper`: ortanca parlaklığı 64'ün altındaki seride, geneli 1,3 kat daha net (parlaklık farkı telafi edilmiş) başka kare
  varsa kare önerilmez. Yalnız kadrajı aynı (dHash ≤ 10) iki kare
  karşılaştırılır; sahne önerisinde de geçerli. Yüzü ölçülen kare, yüzü ölçülemeyen için elenmez. "Bulanık" elemesinden önce
  çalışır. Gündüz uygulanmaz: konusu net, fonu
  bilerek yumuşak kare elenirdi.

## Sonuç

Sarsıntılı kare önerilen çift: 40 → 7 (4'ü bulgu 2, 3'ü çok hafif sarsıntı). Etiketli çekim, düğün seti ve Nikon serisinde
hiçbir öneri değişmedi (düğün setinde 2, Nikon'da 6 karanlık seri var).

**Sınırlar:** 64 ve 1,3 eşikleri aynı sette seçildi, bağımsız bir sette doğrulanmadı. Karanlıkta konusu net, fonu yumuşak ve
yüzü bulunamayan kare, odağı fona kaçmış kareye yenilebilir.

## Atlanan testler: açık fotoğraf seti eksikti

`tests/samples/acik` setinin 286 fotoğrafından 161'i diskte yoktu; bu yüzden 13 doğruluk testi sessizce atlanıyordu ve Aşama
38–40 onlar çalışmadan birleştirildi. Eksikler manifestteki adreslerden indirildi, hepsinin SHA-1'i tuttu. Biri Commons'ta
yeniden adlandırılmıştı; `open-photos.json` güncellendi.

12'si geçti, biri Aşama 38'in etkisini gösterdi: gerçek bulanık karelerin Orta'da yakalanması %50'den %45'e (11 → 10 / 22), Yüksek'te %59'dan %55'e
inmiş. Kaybolan kare soyut, koyu bir ışık izi karesi; "karanlık" sebebiyle incelemede kalıyor. Aynı telafi Orta'da "bulanık"
olmaması gereken 7 net karanlık kareyi düzeltiyor. Kural değişmedi, test alt sınırı ölçülen değere çekildi.

## Sonraki aday

> Aşama 42'de denendi ve **uygulanmadı**: bağımsız setlerde (düğün, GoPro) daha kötü.

Kontrasttan bağımsız ayrıntı oranı RealBlur'da çok daha iyi ayırıyor (AUC 0,97; şimdiki 0,83) ama fonu bilerek yumuşak
fotoğraflar içeren açık sette daha kötü (0,78; şimdiki 0,85). Logaritmik tonda ölçülen keskinlik ikisinde de daha iyi
(0,93 ve 0,89). Python denemesi; uygulanırsa analiz sürümü artar ve tüm çekimler yeniden analiz edilir.

## İnceleme

Bağımsız inceleme beş sorun buldu, hepsi önce başarısız testle gösterilip düzeltildi: net karenin önce "bulanık" diye elenmesi,
5.000 karelik gece serisinde 510 ms, yüzü ölçülen karenin elenmesi, kayan kadraj, sahne önerisinin kural dışında kalması.
