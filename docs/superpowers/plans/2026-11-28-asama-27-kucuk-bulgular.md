# Aşama 27: Küçük bulguların toparlanması

**Kullanıcı onayı (2026-11-27):** "3: Bunları uygula" (Nikon Z bayt sırası, %100'de kalın odak çerçevesi, önerinin yeniden
çıkması, Aşama 19'un içe aktarma çubuğu ve büyük önizleme EXIF'i) ve önceki incelemelerin küçük sağlamlık bulguları.

## Yapılanlar (her biri önce kırmızı test)

- İçe aktarma: doğrulanamayan kopya yeniden denenince çubuk geri gidiyordu → dosya içi ilerleme tekrar denemede düşmez.
- Büyük önizleme: EXIF yalnız analiz değişince yenileniyordu → karonun meta verisi değişince de (analiz sürerken).
- Hassasiyet önerisi: Uygula'dan sonra kaydırıcı elle geri alınınca aynı öneri yeniden çıkıyordu → kategori başına bir öneri.
- Nikon Z AFInfo2: büyük-endian kayıt küçük-endian okununca da aralığa sığıyordu → AF görüntüsü bilinen sensör oranına uyan
  bayt sırası seçilir.
- Odak çerçevesi: %100'de ~20 px çizgi → yakın görünümde sabit 3 px; işlemeyen ipucu kaldırıldı.
- Önbellek: bozuk yüz / odak JSON'u analizin tamamını durduruyordu → satır yok sayılır, kare yeniden analiz edilir.
- Yerel modeller: yüklerken SHA-256 denetimi (aynı adla başka model yüklenmez); kalabalıkta kural yüzü en yakın model
  yüzüne; Face Mesh varlık çıktısı adıyla seçilir; model denetim testi ek model biçimlerini ve ML paketlerini de tarar.

## İnceleme düzeltmeleri

- Analiz sürümü 14: Nikon ve kalabalık eşleşmesi düzeltmeleri önbellekteki eski sonuçlara da uygulanır.
- Bozuk JSON "yüzsüz" sayılmaz, önbellek kaçırması olur (göz / kişi sonucu sessizce kaybolmaz).
- Model SHA-256 uyuşmazlığı günlükte "bulunamadı" değil, kendi nedeniyle yazılır; izin listesi testi aynı sabitleri kullanır.
- Geçici küçük resim hatasının boş meta verisi bilinen EXIF'i silmez.

## Ertelenenler

- İnceleme küçükleri: odak çerçevesi XAML bağlantısı testte yok; EXIF testleri zamanlamaya dayalı (Task.Delay); paket
  denetimi `Update=` / `.targets` biçimlerini taramıyor; Face Mesh çıktı adının "Identity_1" olduğu testle sabitlenmedi;
  kabul edilen öneriden sonra aynı kategoride daha alt düzey önerisi bu çekimde çıkmaz (bilinçli).

- Ters (baş aşağı) yüzde göz sırası: YuNet ters yüzü hiç bulmuyor (denendi); sorun uygulamada oluşmuyor.
- MetadataReader'da odak ayrıştırıcısı hatası diğer meta veriyi düşürür (bugün hata yolu yok); büyük önizlemede yakın plan
  sıfırlama sırası ve boyutun JPEG başlığından alınması (zararsız); Aşama 22 çöp kutusu küçükleri; Aşama 21 önbellek
  temizliği küçükleri.
