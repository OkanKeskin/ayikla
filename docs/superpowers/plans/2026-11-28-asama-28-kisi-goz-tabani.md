# Aşama 28: Kişiye özel göz açıklığı tabanı

**Karar (2026-11-28):** kullanıcı "Sen karar ver ve devam et" dedi; Aşama 27 sonundaki seçeneklerden kullanıcı kararı ya da
bulut gerektirmeyen tek seçenek seçildi.

**Amaç:** Seri çekimi olmayan tekil karelerde kapalı gözü yakalamak. Aşama 26'da mutlak model ölçüsü gülen / dar gözlü /
gözlüklü kişilerde yanlış alarm verdiği için tekil karede kural ölçüsünün de onayı aranıyordu; bu yüzden çoğu tekil kapalı göz
kaçıyor. Çözüm: aynı kişinin çekimdeki olağan açıklığıyla karşılaştırmak (Bölüm 5.5.3'ün göreceli ilkesinin seriden çekime
genişletilmesi).

## Ölçüm (geçici deneme, commit edilmedi)

Kişi = görünüm imzası (kıyafet / saç / ten, Aşama 15) ile açgözlü küme, karede kişi başına bir yüz. Taban = açıklığın üst
çeyreği (p75), en az 4 kare, taban ≥ 0,5. İşaret: açıklık < oran × taban ve taban − açıklık ≥ 0,15.

- Etiketli set (tek kişi, 21 kare, taban 0,87): "GÖZ KAPALI" 3/3 (şu an 2/3), ayrıca iki göz kırpma (AĞIZ YÜZ YAMUK NET1,
  NET2) ve bir kahkaha (NET6, gözler kısık). "GÖZ AÇIK" karelerinin hiçbiri işaretlenmedi.
- Düğün seti: Orta'da yalnız DSC03301 (gerçek kapalı). Oran 0,6'da DSC03358 (açık, 0,38 / 0,67) yanlış işaretlendi.
- Açık lisanslı setler (202 model yüzü): hiç işaret yok; tek 4+ karelik kişi tabanı 0,5'in altında.

## Kararlar

- Oran seri kuralından 0,1 sıkı: Düşük 0,30 · Orta 0,40 · Yüksek 0,50 (kanıt seriden zayıf: başka sahne, görünümle eşleşme).
- Yalnız model yüzleri (göz kapağı ölçüsü kişiler arası değil, kişi içinde karşılaştırılabilir). Kural yüzlerine uygulanmaz.
- Yalnız seri karşılaştırması yapılamayan yüzlere (tekil kare ya da serideki tek ölçüm). Güven Düşük, "olası".
- Taban tüm çekimden (segmentten değil: kıyafet gün boyu aynı); önemli kişi odağından önce hesaplanır.
- Hız: taban metrik listesi başına bir kez hesaplanıp saklanır; kaydırıcı değişikliği < 100 ms kalır.
- Analiz ve önbellek değişmez (AnalysisVersion aynı).

## Görevler (her biri önce kırmızı test)

1. `PersonBaselines.For(batch)`: kişi kümeleri, p75 taban, en az 4 kare, karede kişi başına bir yüz, taban ≥ 0,5.
2. `EyeRules`: tekil model yüzünde kişi tabanı kuralı; açıklama "Göz açıklığı 0,00; bu kişinin çekimdeki olağan açıklığı
   0,85 (olası)".
3. `ThresholdEngine`: tabanı geçirir; 5000 karelik, yüzlü oturumda kaydırıcı < 100 ms.
4. Arayüz bilgi metni (sınırlamalar) ve örnek set testleri: etiketli set "GÖZ KAPALI" 3/3, "GÖZ AÇIK" 0.

## İnceleme düzeltmeleri

- Kişi karışması: kıyafeti görünmeyen yakın plan yüz kümenin ilk üyesi olunca farklı kişiler (gelinlik / koyu takım) tek kişi
  oluyor, dar gözlü kişinin açık gözleri işaretleniyordu. Artık yalnız kıyafeti görünen yüzler, en yakın kişiye; iki kişiye
  neredeyse eşit yakın (fark < 0,05) yüz kimseye verilmez. Liste uzarsa taban yeniden hesaplanır.
- Hız: ilk değerlendirme (20 bin yüz, binlerce kişi: saniyeler) arayüz iş parçacığındaydı. Analiz bitince / durunca taban
  arka planda hesaplanır, eşik motoru sonra çalışır; arada yeni klasör açılırsa sonuç bırakılır.

## Ertelenenler (inceleme küçükleri)

- Karışık izde (model + kural) kural ölçüsü olmayan model yüzleri ne seri ne kişi kuralına girer (önceden de vardı).
- Seride hiç açık kare yoksa (herkes kırpmış) kişi tabanına düşülmez.
- Kahkahada kısılan göz, kural ölçüsü açık dese de işaretlenir (bilgi metninde yazılı).
- Aynı kıyafetli farklı kişiler (nedimeler, sağdıçlar) farklı karelerde yine karışabilir; yüz tanıma yok (Kural 1).
