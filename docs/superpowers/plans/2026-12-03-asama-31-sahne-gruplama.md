# Aşama 31: Sahne gruplama, "her andan en iyisi"

**Amaç:** Seri gruplama (Bölüm 5.6) yalnız ≤ 3 sn arayla, neredeyse aynı kareleri birleştirir. Fotoğrafçı bir anı
(pasta kesme, ilk dans figürü, grup pozu) 20–60 saniye boyunca, kadrajı biraz değiştirerek çok kez çeker. Bu kareler ayrı
serilere düşer, "önerilen" her seriden bir tane çıkar. Aşama 31 bir **anı** (sahne) bulur ve her andan en iyi kareyi
gösteren bir filtre ekler. Sahne bir eleme sebebi değildir: hiçbir kare yalnız sahne yüzünden incelemeye düşmez.

**Spec:** `CLAUDE.md` (5.6 seri gruplama, 9.2 filtreler, 9.4 kısayollar, 2.5 onaysız işlem yok).

## Global Constraints

- Model yok; kural tabanlı (zaman + dHash). Dosyalara dokunulmaz, eleme sebebi eklenmez.
- Seri (Bölüm 5.6) davranışı değişmez; her seri tek bir sahnenin içindedir.
- Filtre değişince yeniden analiz yok; eşik motorunun aynı çalışmasında hesaplanır (< 100 ms, Bölüm 6.7).

## Yöntem

- Birimler: seriler ve seride olmayan tekil kareler, ilk çekim zamanına göre sıralı.
- Bir birim mevcut sahneye katılır, eğer: sahnenin son karesiyle arası ≤ **20 sn**, sahnenin başlangıcından ≤ **60 sn**
  sonra başlıyor ve sahnenin son 5 karesinden birine dHash Hamming mesafesi ≤ **20** (seri eşiğinin iki katı: kadraj
  biraz değişebilir). Aksi halde yeni sahne başlar. Seri bir birim olduğu için asla bölünmez.
- Çekim zamanı olmayan kare kendi başına bir sahnedir (filtrede görünür kalır).
- Sahnenin en iyi karesi seri önerisiyle aynı kuralla seçilir (göz açık, keskinlik, pozlama): `BurstGrouper.Recommend`.

## Görevler (her biri önce kırmızı test)

1. Core: `SceneGrouper.Group(photos, closedEyes, bursts) → IReadOnlyList<BurstGroup>` (tekil sahneler dahil, her kare
   tam bir kez); `ThresholdResult.Scenes`; `ReviewSession.IsSceneBest / SceneBestCount / SceneOf`.
   Testler: aynı sahne 20 sn'ye yayılır; farklı kadraj (Hamming 32) ayırır; 25 sn ara ayırır; sahne ≤ 60 sn; uzun seri
   bölünmez; en iyi kare gözü açık en keskin; zamansız kare tek; 5.000 karede < 100 ms; motor her kareyi bir sahneye koyar.
2. App: "Her andan en iyisi" filtresi (9. filtre, Alt+9; sayı = sahne sayısı); seride olmayan karede C sahneyi
   karşılaştırır (önerilen = sahnenin en iyisi).

## Review Focus

- Sürekli çekim (düğün dansı, 10 dk boyunca her 5 sn'de bir kare, aynı kadraj): sahneler 60 sn'yi aşmamalı.
- Çok kameralı çekim (Aşama 30 düzeltmesi sonrası): iki kameranın aynı anı tek sahnede birleşmeli (dHash yakınsa).
- Zamansız kareler filtrede kaybolmamalı.
- Karşılaştırma görünümünde seri kareleri ve sahne kareleri karışmamalı (seri varsa seri açılır).
- Filtre sayıları ve görünür kareler analiz sürerken tutarlı.

## İnceleme (Opus, 362394d)

Kritik yok. Önemli bulgular düzeltildi:
- İç içe çekilen iki kadraj (iki kamera, geniş / dar) her karede yeni sahne açıyordu → açık sahneler listesi; birim ona
  benzeyen en son açık sahneye katılır (`Interleaved_framings_keep_their_own_scenes` RED→GREEN).
- Sahnenin en iyisi serinin "benzer" dediği kare olabiliyordu → aday yalnız serinin önerileni ve tekil kareler
  (`Scene_best_is_never_a_burst_frame_the_burst_did_not_recommend` RED→GREEN).

Ertelenen küçük bulgular:
- İnceleme panelindeki "Karşılaştır" düğmesi yalnız serideki karede görünür; C kısayolu sahneyi de açar.
- Seride olmayan karelerin göz durumu sahneye göre değil tekil kurallarla değerlendirilir; sahnenin en iyisi serininkinden
  zayıf bir öneridir (bilgi metninde belirtilebilir).
- 55. saniyede başlayan uzun seri sahneyi 60 sn'nin ötesine uzatır (seri bölünmez; bilinçli).
- Karşılaştırma görünümü sanallaştırılmamış: uzun serili sahnede çok küçük resim birden açılır.
