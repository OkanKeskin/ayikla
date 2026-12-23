# Aşama 38: karanlık ama net kare "bulanık" sayılmasın

**Onay (2026-12-23):** kullanıcı `ÇOK KARANLIK NET3` için "karanlık ama net" dedi ve düzeltmeyi istedi.

**Sebep:** kare keskinliği Laplacian varyansıdır; kontrastla, o da parlaklıkla küçülür. NET3'ün parlaklığı 34 (çekim ~150),
skoru bu yüzden 28. Yüz keskinliği zaten parlaklığa bölünüyordu, kare keskinliği bölünmüyordu; karanlıkta yüz keskinliği
çoğu zaman ölçülemediği için yalnız kare kuralı kalıyordu.

**Ölçüm** (18 civarı temiz kare, karartma + hafif gürültü; "bulanık" oranı, Orta / Yüksek):

| kopya | telafisiz | kuvvet 1 | kuvvet 1,5 | kuvvet 2 |
|---|---|---|---|---|
| net, −3 EV | 68 / 89 | 0 / 5 | 0 / 0 | 0 / 0 |
| net, −4 EV | 100 / 100 | 0 / 31 | 0 / 0 | 0 / 0 |
| σ 2 bulanık, −4 EV | 100 / 100 | 100 / 100 | 100 / 100 | 0 / 10 |
| σ 1 bulanık, −4 EV | 100 / 100 | 84 / 100 | 0 / 15 | 0 / 0 |

Net karelerde ölçülen kuvvet 1,37–1,55. **Karar:** 1,5; yalnız "karanlık" işaretlenen karelerde: düşük skorun
açıklaması karanlıktır ve kare her durumda incelemede kalır. Eşik motorunda
yapılır: yeniden analiz ve önbellek değişikliği gerekmez.

**Gerçek kareler:** NET3 dışında düğün setinden DSC02950, DSC02971, DSC03380 (Orta'da da) ve açık setten bir kare yanlış
"bulanık"tı; beşi de gözle net. Hepsi "karanlık" işaretini korur.

## Bilinen sınırlar

- Çok karanlık karede hafif bulanıklık (σ ~1) artık ayrıca söylenmez; kare "karanlık" sebebiyle incelemeye yine düşer.
- "Karanlık" işaretlenmeyen koyu ama net kare (kategori kapalı, low-key bölüm, dağınık ışıkta ara değer) eskisi gibi
  "bulanık" görünebilir: kareyi gözden kaçırmaktansa fazladan göstermek seçildi.
- Seride önerilen kare seçimi (yüz keskinliği yoksa) ham skoru kullanır: karanlık net kare, aydınlık bulanığa yenilebilir.
  Eski davranış, bu aşamada değişmedi.
- −1 / −2 EV'de birkaç net karede yüz keskinliğinden gelen "bulanık" kalır (bu aşamadan önce de vardı).

## İnceleme

Bağımsız inceleme: telafi, kullanıcının "karanlık" ayarından bağımsız bir koşula bağlıydı; dağınık ışıkta ve low-key bölümde
açıkça bulanık kare ne "bulanık" ne "karanlık" sayılıp incelemeden kayboluyordu. Kırmızı testle gösterildi, koşul "karanlık
işaretlendi" yapıldı. Kanıtlamadığı söylenen bir test de değiştirildi.
