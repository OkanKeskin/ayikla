# Aşama 39: bulanık işaretli kare seride önerilmesin

**Onay (2026-12-23):** kullanıcı seri önerisi düzeltmesini sıradaki iş olarak seçti.

**Sebep:** `BurstGrouper.Recommend` göz durumuna bakıyor, "bulanık" kararına bakmıyordu. Yüz skoru her adayda yoksa ham kare
skoru karşılaştırılır; o da karanlıkta düşer (Aşama 38). Aydınlık ama bulanık kare, karanlık ama net kareyi geçebiliyordu.

**Karar:** sıra göz → bulanık sayılmayan → keskinlik → pozlama. Seride (ve sahnede) bulanık sayılmayan kare varsa bulanık
sayılan önerilmez; hepsi bulanıksa eskisi gibi en keskini. "Bulanık" kategorisi kapalı olsa da seçimde kullanılır (göz
durumundaki gibi). Skoru seri içinde parlaklıkla telafi etmek seçilmedi: pozlama serisinde karanlık kareyi öne çıkarabilir.

**Ölçüm** (Orta; 19 temiz kareden karartılmış net + aydınlık bulanık ikilileri; karanlık net kare önerilen, önce → sonra):

| kopya | bulanık işaretli | −2 EV | −3 EV | −4 EV |
|---|---|---|---|---|
| σ 1 | 10 / 19 | 6 → 12 | 0 → 10 | 0 → 10 |
| σ 2 | 19 / 19 | 19 → 19 | 19 → 19 | 11 → 19 |
| σ 3 | 19 / 19 | 19 → 19 | 19 → 19 | 19 → 19 |

Etiketli set ve düğün setinde (üç hassasiyet) hiçbir seri / sahne önerisi değişmedi; açık setlerde çekim zamanı yok, seri oluşmuyor.

## Bilinen sınırlar

- "Bulanık" işaretlenmeyecek kadar hafif bulanık aydınlık kare, karanlık net kareye tercih edilebilir (σ 1'in yarısı).
- Doğru pozlanmış ama "bulanık" işaretlenen (hafif de olsa) kare, çok karanlık ama net kareye yenilir: istenen davranışın bedeli.
- "Karanlık" işaretlenmeyen koyu net kare incelemede "bulanık" görünürken önerilen olabilir (öneri telafili skora bakar).
- "Benzer" listesindeki şiddet ham skordan gelir; bu kuralla geri kalan kare listede sona düşer.
- Gözü açık ama bulanık kare, gözü kapalı (olası) ama net kareye tercih edilir (Bölüm 5.6: önce göz durumu).

## İnceleme

Bağımsız inceleme iki gerçek sorun buldu; ikisi de kırmızı testle gösterilip düzeltildi:

- Her adayda yüz varken de kare skoruyla "bulanık" sayılan eleniyordu: yüzü net, fonu yumuşak kare, odağı fona kaçmış kareye
  yeniliyordu. Artık her adayda yüz varsa süzgeç uygulanmaz.
- Telafi yalnız "karanlık" işaretlilere uygulandığı için eşit netlikte iki kareden daha karanlığı öneriliyordu. Seçimde telafi
  artık işarete bağlı değil; gösterilen işaretler değişmedi. "Karanlık" kategorisi kapalıyken de doğru kare önerilir.

Karşılaştırma ekranındaki açıklama yeni sıraya göre güncellendi.
