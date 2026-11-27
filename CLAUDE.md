# Ayıkla: Fotoğrafçılar için Otomatik Ayıklama (Culling) Uygulaması

> Bu belge Claude Code için hazırlanmış proje şartnamesidir. Projeyi **aşamalar halinde** geliştir. Her aşamanın sonunda kabul kriterlerini ve testleri doğrula, kullanıcıya özet ver, onay almadan bir sonraki aşamaya geçme.

---

## 1. Projenin amacı

Fotoğrafçı SD kartını bilgisayara takar, fotoğrafları (veya klasörü) uygulamaya sürükler. Uygulama tüm kareleri tarar ve şu sorunlu kareleri tespit eder:

- Bulanık kareler (odak kaçması, hareket bulanıklığı)
- Aşırı karanlık (underexposed) kareler
- Aşırı aydınlık / patlamış (overexposed) kareler
- Gözü kapalı çıkan kişiler
- Seri çekimlerdeki benzer kareler (gruptaki en iyisi önerilir)

Tespit edilen kareler sağ panelde, **neden elendikleri ve skorlarıyla** birlikte kullanıcının onayına sunulur. Kullanıcı onaylamadan hiçbir dosyaya işlem yapılmaz.

---

## 2. Kesin kurallar (ihlal edilemez)

1. **Yapay zekâ kullanımı dar bir istisnayla sınırlıdır.** Tespitlerin temeli klasik görüntü işleme ve kural tabanlı yöntemlerdir. **İstisna (kullanıcı onayı, 2026-11-27):** yüz ve göz için yalnızca **yerel, çevrimdışı, açık lisanslı küçük modeller** (YuNet yüz bulucu, MediaPipe Face Mesh V2) OpenCV DNN ile kullanılabilir. Model dosyaları `models/` altında kaynak, lisans ve SHA-256 ile listelenir; testler başka model dosyasına izin vermez. Bulut / uzak API, ONNX Runtime, ML.NET, Haar/LBP cascade kullanılmaz; fotoğraflar bilgisayardan çıkmaz. Model dosyaları yoksa uygulama kural tabanlı yöntemlerle çalışmaya devam eder. Göz sonuçları yine "olası"dır ve tek başına otomatik eleme sebebi sayılmaz (5.5).
2. **SD karta asla yazılmayacak.** Kaynak çıkarılabilir bir sürücüyse dosyalar yalnızca salt okunur açılır (`FileAccess.Read`, `FileShare.Read`).
3. **Hiçbir dosya kalıcı olarak silinmeyecek.** `File.Delete` kullanılmayacak. Elenen dosyalar ya etiketlenir, ya ayrı klasöre taşınır, ya da işletim sisteminin çöp kutusuna gönderilir. Her işlem geri alınabilir olmalı.
4. **Eşikler sabit değil, çekim setine göre göreceli** hesaplanacak (bkz. Bölüm 6).
5. Kullanıcı onayı olmadan hiçbir dosya taşınmaz, etiketlenmez veya çöpe gönderilmez.

---

## 3. Teknoloji yığını

| Katman | Seçim | Not |
|---|---|---|
| Dil / çatı | C# / .NET 10 (LTS) | .NET 8 desteği 10 Kasım 2026'da bitti, 2026-11-11'de .NET 10'a geçildi |
| Arayüz | **Avalonia UI 11** | Windows ve macOS'ta çalışır, modern ve özelleştirilebilir görünüm |
| MVVM | CommunityToolkit.Mvvm | |
| Görüntü işleme | **OpenCvSharp4** | Yalnızca klasik fonksiyonlar (`imgproc`, `core`). DNN ve cascade yasak |
| RAW önizleme | **Sdcb.LibRaw** (LibRaw sarmalayıcı) | Güncel paket adını ve API'yi doğrula. Yedek yöntem: ExifTool |
| EXIF okuma | MetadataExtractor | Çekim zamanı, ISO, yön (orientation) vb. |
| Önbellek | Microsoft.Data.Sqlite | Analiz sonuçları ve küçük resimler |
| Hash | System.IO.Hashing (XxHash64) | Kopyalama doğrulaması |
| Test | xUnit | |
| Paketleme | `dotnet publish` self-contained, Windows için Velopack veya MSIX | |

**Öncelikli platform Windows**, ancak kod macOS'a taşınabilir yazılmalı (platforma özel kodlar arayüz arkasında soyutlanmalı).

---

## 4. Çözüm yapısı

```
Ayikla.sln
├── src/
│   ├── Ayikla.App/            # Avalonia arayüzü, ViewModel'ler, View'lar, tema
│   ├── Ayikla.Core/           # Modeller, arayüzler (interface), skorlama, eşik hesaplama
│   ├── Ayikla.Imaging/        # OpenCvSharp analizörleri, RAW önizleme çıkarma, dHash
│   └── Ayikla.Infrastructure/ # Dosya işlemleri, XMP, çöp kutusu, SQLite önbellek, içe aktarma
└── tests/
    ├── Ayikla.Core.Tests/
    ├── Ayikla.Imaging.Tests/  # Sentetik test görselleriyle metrik testleri
    └── Ayikla.Infrastructure.Tests/ # Dosya keşfi ve dosya güvenliği testleri (geçici klasörde)
```

Temel arayüzler (Core içinde):

```csharp
public interface IPreviewExtractor   { Task<PreviewImage> ExtractAsync(string path, CancellationToken ct); }
public interface ISharpnessAnalyzer  { SharpnessResult Analyze(Mat gray, IReadOnlyList<Rect>? faces); }
public interface IExposureAnalyzer   { ExposureResult Analyze(Mat bgr); }
public interface IFaceRegionFinder   { IReadOnlyList<FaceCandidate> Find(Mat bgr); }
public interface IEyeStateAnalyzer   { EyeResult Analyze(Mat bgr, FaceCandidate face); }
public interface ISimilarityHasher   { ulong ComputeDHash(Mat gray); }
public interface IThresholdEngine    { IReadOnlyList<Verdict> Evaluate(IReadOnlyList<PhotoMetrics> batch, CullSettings s); }
public interface IFileActionService  { Task<ActionJournal> ApplyAsync(IReadOnlyList<Verdict> approved, ActionMode mode); Task UndoAsync(ActionJournal j); }
public interface ITrashService       { void MoveToTrash(string path); }  // Windows ve macOS için ayrı uygulama
```

Her analizör bağımsız, test edilebilir ve değiştirilebilir olmalı.

---

## 5. Analiz yöntemleri

### 5.1 Ortak ön işleme

- Analiz **her zaman RAW içindeki gömülü JPEG önizleme** üzerinden yapılır (bkz. 7.1), RAW dosyası tam olarak açılmaz.
- EXIF `Orientation` bilgisine göre görüntü döndürülür.
- Görüntü uzun kenarı **1024 piksel** olacak şekilde küçültülür. Bu çok önemli: skorların farklı kameralar ve çözünürlükler arasında karşılaştırılabilir olması için tüm metrikler aynı çözünürlükte hesaplanmalı.
- Büyük JPEG'ler için `ImreadModes.ReducedColor2/4/8` ile çözümleme yapılarak hız kazanılır.

### 5.2 Keskinlik (bulanıklık)

1. Gri tonlamaya çevir, ISO gürültüsünün skoru şişirmemesi için 3x3 Gauss bulanıklığı uygula.
2. Görüntüyü **6x6 ızgaraya** böl, her hücre için **Laplacian varyansı** hesapla.
3. Kare skoru = **en keskin 3 hücrenin ortalaması**. (Portrelerde arka plan bilerek bulanık olduğu için tüm karenin ortalaması kullanılmaz.)
4. Yüz adayı bulunduysa (5.4), yüz bölgesinin keskinliği ayrıca hesaplanır ve ağırlıklı olarak kullanılır.
5. **Hareket bulanıklığı tespiti:** Gradyan yön histogramı (Sobel X/Y) hesapla. Keskinlik düşük ve gradyanlar tek bir yönde baskınsa etiket "hareket bulanıklığı" olur, değilse "odak dışı".
6. Hücre skorlarını sakla: arayüzde **odak haritası** (ısı haritası katmanı) olarak gösterilecek.
7. Skor dağılımı çarpık olduğu için eşik hesaplamasında `log(skor)` kullanılır.

### 5.3 Pozlama

Önizleme JPEG'i kamera tarafından işlendiği için doğrudan kullanılabilir.

- `ortParlaklık`: Luminans (Y) ortalaması
- `patlakOran`: Y ≥ 250 olan piksel oranı. Ayrıca kanal bazında (R, G, B) kırpılma kontrolü
- `karanlıkOran`: Y ≤ 5 olan piksel oranı
- Histogram (256 kutu) sonuç olarak saklanır, arayüzde gösterilir

Kurallar:
- **Mutlak uç değerler:** `patlakOran > %8` → aşırı aydınlık. `karanlıkOran > %45` veya `ortParlaklık < 25` → aşırı karanlık.
- **Göreceli:** `ortParlaklık` için çekim segmentine göre robust z-skoru hesaplanır (bkz. 6), z eşiği aşılırsa ve ek olarak `patlakOran > %2` (veya `karanlıkOran > %20`) ise işaretlenir.
- Bilinçli low-key / high-key çekimleri yanlış elememek için: segmentin çoğunluğu karanlıksa tek bir kare "karanlık" diye işaretlenmez, göreceli kural öncelikli olur.

### 5.4 Yüz bölgesi bulma (kural tabanlı, model yok)

> Aşama 26: model dosyaları varsa yüzler önce YuNet ile bulunur (Kural 1 istisnası); aşağıdaki kural tabanlı bulucu yedek
> olarak çalışır ve YuNet'in bulmadığı yüzleri ekler.

1. Görüntüyü YCrCb'ye çevir. Ten maskesi: `133 ≤ Cr ≤ 173`, `77 ≤ Cb ≤ 127` (değerler ayarlardan değiştirilebilir olmalı).
2. Morfolojik açma/kapama uygula, bağlı bileşenleri (connected components) bul.
3. Aday filtreleri: alan > görüntünün %0.5'i, yükseklik/genişlik oranı 1.0 ile 1.8 arası, elips doluluk oranı > 0.5.
4. **Yüz onayı:** Bileşenin üst yarısında, yatayda yaklaşık simetrik, benzer büyüklükte **en az iki ten olmayan boşluk** (göz bölgeleri) olmalı. Boşluklar arası mesafe yüz genişliğinin %25 ile %55'i arasında olmalı.
5. Yüz genişliği analiz çözünürlüğünde 60 pikselden küçükse göz analizi yapılmaz (keskinlik için yine kullanılabilir).

### 5.5 Göz durumu (kural tabanlı, model yok)

> Aşama 26: model dosyaları varsa göz açıklığı MediaPipe Face Mesh V2 göz kapağı noktalarından (göz açıklık oranı, EAR)
> ölçülür; göreceli karşılaştırma ve "olası" etiketi (madde 3–4) aynen geçerlidir.

> Not: Bu modül uygulamanın en az güvenilir kısmıdır. Sonuçlar her zaman "olası" etiketiyle sunulur ve **asla tek başına otomatik eleme sebebi sayılmaz**, sadece incelemeye düşürür.

1. Göz bölgeleri, 1024 pikselik görüntüden değil **tam çözünürlüklü önizlemeden kırpılarak** analiz edilir (daha fazla detay için).
2. Her göz için **açıklık skoru (0–1)** şu metriklerin ağırlıklı birleşimidir:
   - **Sklera (göz akı) varlığı:** HSV'de düşük doygunluk (S < 50) ve yüksek parlaklık (V > 160) piksel oranı. Açık gözde göz akı görünür, kapalı gözde görünmez.
   - **Koyu iris/göz bebeği bloğu:** Bölgedeki en koyu kompakt blob. Yüksekliği genişliğinin en az %25'i ise açık göz lehine. Kapalı gözde koyu bölge ince yatay bir çizgidir. `HoughCircles` ile dairesel iris araması ek kanıt olarak kullanılır.
   - **Dikey yoğunluk profili:** Açık gözde ortada belirgin koyu bir çukur ve iki yanda parlak bölge olur. Kapalı gözde profil düz ve tek bir koyu çizgidir.
3. **Göreceli karşılaştırma (asıl güvenilir yöntem):** Aynı seri çekim grubundaki (5.6) karelerde, konumuna göre eşleşen aynı yüzün açıklık skoru karşılaştırılır. Bir karedeki skor, gruptaki en yüksek skorun %50'sinin altındaysa → "göz kapalı (olası)".
4. Grubu olmayan tekil karelerde yalnızca çok düşük mutlak skor (< 0.15) işaretlenir ve "düşük güven" etiketi taşır.
5. Bilinen sınırlamalar arayüzde bilgi metni olarak belirtilmeli: güneş gözlüğü, profil yüz, çok küçük yüz, karışık ışıkta ten rengi kayması.

### 5.6 Seri çekim / benzer kare gruplama

- Her kare için 64 bitlik **dHash** hesapla (9x8 gri ölçekli, komşu piksel karşılaştırması).
- İki kare aynı gruba girer eğer: **Hamming mesafesi ≤ 10** ve EXIF `DateTimeOriginal` + `SubSecTimeOriginal` farkı **≤ 3 saniye** ise.
- Gruptaki en iyi kare: önce göz durumu, sonra keskinlik, sonra pozlama skoruna göre seçilir ve "⭐ Önerilen" olarak işaretlenir.
- Diğerleri "benzer kare" sebebiyle incelemeye düşer (varsayılan olarak bu kategori kapalı ya da düşük hassasiyette olsun, çünkü fotoğrafçı birden fazla kareyi tutmak isteyebilir).

---

## 6. Göreceli eşik motoru

Sabit eşikler kullanılmaz çünkü gece çekimiyle stüdyo çekiminin değerleri tamamen farklıdır.

1. **Segmentleme:** Çekim seti, çekim zamanları arasında **15 dakikadan uzun boşluk** olan yerlerden segmentlere bölünür (örn. düğünde nikah, dış çekim, salon). 30 kareden az olan segmentler komşu segmentle birleştirilir.
2. Her segment için her metriğin **medyanı** ve **MAD** (medyan mutlak sapma) hesaplanır.
3. **Robust z-skoru:** `z = (x − medyan) / (1.4826 × MAD)`. MAD sıfırsa küçük bir epsilon kullan.
4. Kare, `z < −k` (keskinlik için) veya `|z| > k` (parlaklık için) ise aday olur.
5. `k`, kullanıcının **hassasiyet kaydırıcısından** gelir:

| Hassasiyet | k |
|---|---|
| Düşük | 3.5 |
| Orta (varsayılan) | 2.5 |
| Yüksek | 1.8 |

6. Mutlak uç değerler (5.3'teki gibi) göreceli kuraldan bağımsız olarak her zaman işaretlenir.
7. Kaydırıcı değiştiğinde **yeniden analiz yapılmaz**, sadece eşik motoru önbellekteki metriklerle tekrar çalışır. Sonuç anında (< 100 ms) güncellenmeli.

Her `Verdict` şunları içerir: dosya, sebep(ler), ham skor, z-skoru, güven seviyesi (Yüksek / Orta / Düşük) ve kullanıcıya gösterilecek açıklama metni ("Keskinlik bu segmentin %94'ünden düşük").

---

## 7. Performans

### 7.1 RAW içindeki gömülü JPEG'i kullanma

- Desteklenen RAW formatları: CR2, CR3, NEF, ARW, RAF, ORF, RW2, DNG, PEF.
- LibRaw'ın küçük resim (thumbnail) çıkarma fonksiyonuyla **en büyük gömülü önizleme** alınır. Tam RAW çözümlemesi (demosaic) yapılmaz.
- Önizleme uzun kenarı 1000 pikselden küçükse: LibRaw `half_size` modunda RAW çözülür (daha yavaş, kullanıcıya log'da bilgi verilir).
- LibRaw başarısız olursa yedek: ExifTool (`-b -JpgFromRaw`, sonra `-PreviewImage`), ExifTool uygulamayla birlikte paketlenir.
- **RAW + JPEG çiftleri:** Aynı isimli (uzantı hariç) dosyalar tek fotoğraf sayılır, bir kez analiz edilir, işlemler her ikisine birlikte uygulanır.

### 7.2 İşlem hattı (pipeline)

`System.Threading.Channels` ile aşamalı hat:

```
Dosya keşfi → Önizleme çıkarma (G/Ç ağırlıklı, 4 paralel)
           → Analiz (CPU ağırlıklı, işlemci çekirdeği − 1 paralel)
           → Önbelleğe yazma → Arayüze toplu güncelleme (her 250 ms'de bir)
```

- Tüm işlem `CancellationToken` ile iptal edilebilir olmalı.
- OpenCV `Mat` nesneleri `using` ile mutlaka serbest bırakılmalı (bellek sızıntısı riski yüksek).
- Arayüz iş parçacığı hiçbir zaman bloklanmamalı.

### 7.3 Önbellek

- SQLite veritabanı uygulama veri klasöründe (`%LocalAppData%/Ayikla/cache.db`).
- Anahtar: tam yol + dosya boyutu + değiştirilme zamanı.
- Saklananlar: tüm metrikler, ızgara keskinlik skorları, dHash, histogram, EXIF özetleri.
- Küçük resimler (uzun kenar 320 px, JPEG kalite 85) diskte önbellek klasöründe tutulur.
- Aynı klasör tekrar açıldığında analiz önbellekten anında yüklenir.

### 7.4 Arayüz performansı

- Fotoğraf ızgarası **sanallaştırılmış** olmalı (`ItemsRepeater` veya sanallaştırılmış panel), 5.000 karede bile akıcı kaydırma.
- Küçük resimler tembel (lazy) ve görünür alana göre önceliklendirilerek yüklenir.

### 7.5 Hedef

- 1.000 RAW dosyası, SSD üzerinde, 8 çekirdekli bir makinede **60 saniyenin altında** analiz edilmeli.
- Aşama 3 sonunda bir benchmark komutu eklenmeli (`Ayikla.Benchmark` konsol projesi veya test).

---

## 8. Dosya güvenliği

### 8.1 İçe aktarma (SD karttan)

- Kaynak `DriveInfo.DriveType == DriveType.Removable` ise uygulama **"Kopyala ve içe aktar"** moduna geçer, kart üzerinde analiz yapılmaz.
- Kullanıcı hedef klasör seçer. Varsayılan yapı: `Hedef/YYYY-MM-DD/`.
- Her dosya kopyalandıktan sonra **XxHash64 ile doğrulanır**. Uyuşmazlık varsa tekrar denenir, yine olmazsa hata raporlanır.
- Hedefte aynı hash'e sahip dosya zaten varsa atlanır.
- Kopyalama ilerlemesi ve hızı (MB/s) gösterilir. Analiz, kopyalanan dosyalar üzerinde kopyalama devam ederken başlayabilir.

### 8.2 Eleme işlem modları

Kullanıcı ayarlardan seçer:

1. **Sadece etiketle (XMP):** Dosyalara dokunulmaz, yanına `.xmp` sidecar yazılır.
   - Elenen: `xmp:Rating="-1"` ve `xmp:Label="Red"`
   - Gruptaki önerilen: `xmp:Label="Green"`
   - Mevcut bir `.xmp` varsa **üzerine yazılmaz, birleştirilir** (diğer etiketler korunur).
   - Not: Lightroom'un "Reject" bayrağı XMP'de saklanmaz. Lightroom'da en güvenilir yol renk etiketidir. Bu bilgi ayarlar ekranında gösterilmeli.
2. **"_Elenenler" klasörüne taşı (varsayılan):** Dosyalar aynı klasördeki `_Elenenler` alt klasörüne taşınır (RAW+JPEG+XMP birlikte).
3. **Çöp kutusuna gönder:** Windows'ta `Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(..., RecycleOption.SendToRecycleBin)`. macOS'ta `NSFileManager.trashItemAtURL` (ayrı `ITrashService` uygulaması).

### 8.3 Geri alma

- Her işlem bir **işlem günlüğüne** (JSON, uygulama veri klasöründe) kaydedilir: dosya, eski konum, yeni konum, zaman.
- Arayüzde "Son işlemi geri al" butonu ve `Ctrl+Z` kısayolu bulunur.
- İşlem öncesinde özet onay penceresi: "143 fotoğraf _Elenenler klasörüne taşınacak (87 bulanık, 31 karanlık, 25 göz kapalı). Devam edilsin mi?"

---

## 9. Arayüz ve tasarım

### 9.1 Tasarım ilkeleri

- **Koyu, nötr gri tema.** Fotoğrafçılar renkleri doğru değerlendirmek için renksiz gri arayüz ister, renkli tonlu arka plan kullanılmaz.
  - Arka plan `#161616`, paneller `#1F1F1F`, yüzeyler `#2A2A2A`, kenarlıklar `#333333`
  - Metin `#EDEDED`, ikincil metin `#9A9A9A`
  - Tek vurgu rengi (ör. `#4C8DFF`), uyarı rengi turuncu `#F5A524`, eleme rengi kırmızı `#E5484D`, önerilen yeşil `#30A46C`
- Açık tema da sunulabilir ama varsayılan koyu.
- Yazı tipi: **Inter** (uygulamaya gömülü), başlıklarda yarı kalın.
- Köşe yarıçapı 8 px, bol boşluk, ince çizgiler, gölgeler çok hafif.
- Geçişlerde kısa (150–200 ms) ve sade animasyonlar. Abartılı animasyon yok.
- Simgeler: tek bir tutarlı simge seti (ör. Lucide veya Fluent System Icons).

### 9.2 Ekran düzeni

```
┌──────────────────────────────────────────────────────────────────────┐
│  Üst çubuk: Proje adı · İçe aktar · Analiz durumu · Ayarlar           │
├──────────┬───────────────────────────────────────┬───────────────────┤
│ Sol      │  Orta: Fotoğraf ızgarası              │ Sağ: İnceleme     │
│ filtre   │  (küçük resimler + sorun rozetleri)   │ paneli            │
│ paneli   │                                       │                   │
│          │  Çift tık → büyük önizleme (loupe)    │ Sebebe göre       │
│ Tümü     │                                       │ gruplanmış liste: │
│ Bulanık  │                                       │ • Bulanık (87)    │
│ Karanlık │                                       │ • Karanlık (31)   │
│ Patlak   │                                       │ • Göz kapalı (25) │
│ Göz      │                                       │ • Benzer (40)     │
│ Benzer   │                                       │                   │
│ Önerilen │                                       │ [Tümünü onayla]   │
├──────────┴───────────────────────────────────────┴───────────────────┤
│  Durum çubuğu: 642/1200 analiz edildi · 38 kare/sn · Kalan ~15 sn     │
└──────────────────────────────────────────────────────────────────────┘
```

### 9.3 Bileşenler

- **Boş durum ekranı:** Büyük, kesik çizgili sürükle-bırak alanı. "SD kart klasörünü veya fotoğrafları buraya sürükle". Sürükleme sırasında alan vurgu rengiyle belirginleşir.
- **Izgara hücresi:** Küçük resim, alt köşede sorun rozetleri (simge: bulanık, güneş, ay, göz, katmanlar), seçiliyken vurgu çerçevesi, elenen karelerde hafif karartma. Hücre boyutu kaydırıcıyla ayarlanabilir.
- **Sağ inceleme paneli:** Her öğede küçük resim, sebep, skor çubuğu, güven etiketi, açıklama metni ve "Tut" / "Ele" butonları. Grup başlıklarında "Bu grubun tümünü ele / tut".
- **Büyük önizleme (loupe):**
  - `Space` ile **%100 yakınlaştırma**, otomatik olarak en keskin ızgara hücresine veya yüze odaklanır (odak kontrolü için).
  - `F` ile **odak haritası** katmanı açılır/kapanır (5.2'deki hücre skorlarından ısı haritası).
  - Sağ altta histogram ve EXIF özeti (ISO, enstantane, diyafram, odak uzaklığı).
- **Karşılaştırma görünümü:** Seri çekim grubundaki kareler yan yana, önerilen kare yeşil çerçeveli.
- **Ayarlar paneli:** Her kategori için açık/kapalı anahtarı ve hassasiyet kaydırıcısı (Düşük / Orta / Yüksek), işlem modu seçimi, XMP seçenekleri, segment boşluk süresi.

### 9.4 Klavye kısayolları

| Tuş | İşlem |
|---|---|
| ← → ↑ ↓ | Kareler arasında gezin |
| P | Tut |
| X | Ele |
| U | İşareti kaldır |
| Space | %100 yakınlaştır / geri dön |
| F | Odak haritası |
| C | Karşılaştırma görünümü |
| Enter | Büyük önizlemeyi aç/kapat |
| Ctrl+Z | Geri al |
| Ctrl+Enter | Onaylananları uygula |

Fare kullanmadan tüm iş akışı tamamlanabilmeli.

---

## 10. Geliştirme aşamaları

Her aşama sonunda: derleme hatasız, testler geçiyor, kısa özet ve ekran görüntüsü/çıktı ile kullanıcıya rapor.

**Aşama 1: İskelet**
- Çözüm yapısı, NuGet paketleri, Avalonia penceresi, koyu tema, boş durum ekranı, sürükle-bırak ile dosya listesinin alınması.
- Kabul: Klasör sürüklenince desteklenen dosyalar listelenir, RAW+JPEG çiftleri tek öğe olarak görünür.

**Aşama 2: Önizleme çıkarma ve önbellek**
- `IPreviewExtractor` (LibRaw + ExifTool yedeği), EXIF okuma, yön düzeltme, küçük resim üretimi, SQLite önbellek.
- Kabul: Tüm desteklenen RAW formatlarından önizleme alınır, ızgara sanallaştırılmış ve akıcıdır.

**Aşama 3: Analizörler ve pipeline**
- Keskinlik, pozlama, dHash. Channels tabanlı pipeline, ilerleme göstergesi, iptal.
- Kabul: Sentetik testler geçer (5.2 ve 11), benchmark hedefi (7.5) ölçülür ve raporlanır.

**Aşama 4: Eşik motoru ve inceleme paneli**
- Segmentleme, robust z-skoru, hassasiyet kaydırıcıları, sağ inceleme paneli, filtreler.
- Kabul: Kaydırıcı değişince sonuçlar yeniden analiz olmadan anında güncellenir.

**Aşama 5: Seri çekim gruplama ve göz durumu**
- Gruplama, önerilen kare seçimi, yüz bölgesi bulma, göz açıklık skoru, karşılaştırma görünümü.
- Kabul: Göz sonuçları "olası" etiketiyle sunulur, hiçbir model dosyası kullanılmaz.

**Aşama 6: Dosya işlemleri ve güvenlik**
- SD karttan doğrulamalı içe aktarma, üç işlem modu, XMP birleştirme, işlem günlüğü ve geri alma, onay penceresi.
- Kabul: Hiçbir kod yolunda `File.Delete` yok (kod içinde arama ile doğrula), geri alma tüm modlarda çalışır.

**Aşama 7: Cilalama ve paketleme**
- Loupe, odak haritası, klavye kısayolları, animasyonlar, ayarların kalıcı saklanması, self-contained yayın, kurulum paketi.

---

## 11. Test stratejisi

- **Sentetik keskinlik testi:** Keskin bir test görseline artan sigma ile Gauss bulanıklığı uygulandığında keskinlik skoru **monoton olarak azalmalı**.
- **Hareket bulanıklığı testi:** Yönlü çekirdekle (motion kernel) bulanıklaştırılan görselde etiket "hareket bulanıklığı" olmalı.
- **Pozlama testi:** Görselin parlaklığı yapay olarak artırılıp azaltıldığında doğru bayraklar çıkmalı.
- **dHash testi:** Hafif kırpılmış/ölçeklenmiş kopyalar ≤ 10 Hamming mesafesinde, farklı sahneler > 20 olmalı.
- **Eşik motoru testi:** Bilinen dağılımlı sahte metriklerle z-skoru ve segmentleme doğrulanmalı.
- **Dosya güvenliği testi:** Geçici klasörde taşı → geri al döngüsü sonrası dosyalar ve hash'leri birebir aynı olmalı.
- Gerçek test seti için `tests/samples/` klasörü (git'e eklenmez, `.gitignore`), kullanıcı kendi örnek fotoğraflarını koyar.

---

## 12. Sonraki sürümler için fikirler (şimdi yapılmayacak)

- Yıldız puanı ve renk etiketlerini uygulama içinden verme
- Seçilen kareleri Lightroom koleksiyonu olarak dışa aktarma
- Çoklu dil desteği (Türkçe / İngilizce)
- Eğilmiş ufuk çizgisi tespiti (Hough doğruları ile)
