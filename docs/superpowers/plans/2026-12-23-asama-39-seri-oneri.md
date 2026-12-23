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
- "Karanlık" kategorisi kapalıysa karanlık net kare de "bulanık" görünebilir; ikisi de işaretliyse ham skor belirler.
- Gözü açık ama bulanık kare, gözü kapalı (olası) ama net kareye tercih edilir (Bölüm 5.6: önce göz durumu).
