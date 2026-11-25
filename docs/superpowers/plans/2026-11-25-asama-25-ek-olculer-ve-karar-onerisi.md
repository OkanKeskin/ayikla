# Aşama 25: Ek keskinlik ölçüleri (ölçüm) ve kararlardan hassasiyet önerisi

**Kullanıcı onayı (2026-11-25):** "kuralları bozmadan yapılabilecekleri en etkili sıra ile ilerlet. Önerdiğin sıraya uy."
Sıradaki madde 5'in kalanı (kare düzeyinde ek keskinlik ölçüleri) ve madde 6 (kararlardan eşik ayarı).

## Madde 5 (kare düzeyi): ölçüldü, uygulanmadı

Açık lisanslı sette (22 bulanık, 107 iyi kare) bulanık / iyi ayrımı (AUC): mevcut kare keskinliği (en keskin 3 hücrenin
Laplacian varyansı) 0,875; Aşama 24'ün ayrıntı oranının en iyi 3 hücre ortalaması 0,496 (yazı tura). Kontrasttan bağımsız
oran "karede bir yer net mi" sorusunda bilgi vermiyor: güçlü bulanık karelerde gürültü / JPEG tabanı oranı yüksek tutuyor
(ör. keskinlik 2, oran 9,7). Parlak tonlu (high-key) karelerin yanlış "bulanık" sorununu da çözmüyor (anahtar-yuksek
karelerinin oranı 4,0–11,3, iyi karelerle aynı aralık). Tenengrad / FFT, Laplacian varyansıyla aynı bilgiyi taşır; ölçülebilir
kazanç görülmediği için eklenmedi.

## Madde 6: kararlardan hassasiyet önerisi (uygulandı)

- `SensitivityAdvisor.Suggest(verdicts, decisionOf, settings, dismissed)` (Core): bulanık / karanlık / patlak / göz kapalı
  kategorisinde karar verilen öneri ≥ 8 ve "Tut" payı ≥ %70 ise bir düzey düşük hassasiyet önerir (Düşük'teyse ya da kategori
  kapalıysa önermez; benzer kare hiç). Birden çok uygunsa "Tut" payı en yüksek olan.
- Metin: "Karar verdiğiniz 9 bulanık öneriden 7'sini tuttunuz. Bulanık hassasiyeti Düşük'e alınsın mı? Ayar kaydedilir,
  sonraki çekimlerde de geçerli olur." (`TurkishText.PossessiveAccusative`). Kaydırıcı kalıcı ayardır: son incelemeden sonra
  "bu çekim için" ifadesi kaldırıldı.
- Yalnız tek sebebi o kategori olan kareler (benzer kare işareti hariç) ve o kategori için verilen kararlar sayılır: başka bir
  grubun "Tümünü tut / ele" düğmesiyle verilen karar sayılmaz (`ReviewSession.DecisionFor`).
- İnceleme paneli: özetin altında öneri şeridi (Kapat / Uygula). Uygula ilgili kaydırıcıyı bir düzey indirir; Kapat o kategoriyi
  bu klasörde bir daha sormaz; yeni klasörde sıfırlanır.
- Kural 1: yalnız sayım, öğrenilen ağırlık yok. Kural 5: ayar kullanıcı onaylamadan değişmez.
