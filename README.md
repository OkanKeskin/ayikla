# Ayıkla

**Daha az eleme işi, iyi karelere daha çok zaman.**

Fotoğraf çekimlerini incelemek, sorunlu kareleri bulmak ve seri çekimlerden seçim yapmak için geliştirilen masaüstü fotoğraf ayıklama uygulaması.

![Platform: Windows x64](https://img.shields.io/badge/platform-Windows%20x64-0078D4)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&logoColor=white)
![Avalonia 11](https://img.shields.io/badge/UI-Avalonia%2011-8B5CF6)
![Arayüz: Türkçe / English](https://img.shields.io/badge/aray%C3%BCz-T%C3%BCrk%C3%A7e%20%2F%20English-16A34A)

Ayıkla, fotoğraflarını **bilgisayarında analiz eder**, bulguları gerekçeleriyle gösterir ve dosya işlemlerini onayına sunar. Bulanıklık, pozlama ve göz açıklığı değerlendirmelerini kendi kararınla birleştirerek çekimini gözden geçirebilirsin.

[Başlangıç](#başlangıç) · [Kullanım](#kullanım) · [Kısayollar](#klavye-kısayolları) · [Testler](#testler) · [Hata bildir](https://github.com/OkanKeskin/ayikla/issues)

## Neler yapar?

| Özellik | Kullanım |
| --- | --- |
| **Bulanıklık ve pozlama analizi** | Odak dışı, hareket bulanıklığı olan, aşırı karanlık veya patlak kareleri incelemeye ayırır. |
| **Yüz ve göz kontrolü** | Yüz bölgelerini bulur; göz açıklığını seri içindeki ve uygun durumlarda aynı kişiye ait ölçülerle karşılaştırır. |
| **Önemli kişilere odaklanma** | Örneğin gelin ve damadı seçerek göz kontrolünü bu kişilerin olası eşleşmeleriyle sınırlar. |
| **Seri ve sahne gruplama** | Benzer kareleri karşılaştırır, seri içinden öneriler sunar; “Her andan en iyisi” görünümüyle sahneleri gözden geçirmeyi kolaylaştırır. |
| **Ayrıntılı inceleme** | Büyük önizleme, %100 yakınlaştırma, histogram, odak haritası ve seri karşılaştırması sunar. |
| **Yıldız, renk ve XMP** | Fotoğraflara yıldız ve renk etiketi verir; yandaki `.xmp` dosyalarında ve JPEG'lerin içinde yazılı olanları gösterir, yıldıza göre süzer; eleme nedenlerini XMP anahtar kelimelerine yazabilir. |
| **Birden fazla kamera** | Kamera saat farklarını gruplama hesabında düzeltmeye yardımcı olur. |
| **Eğik ufuk bilgisi** | Uygun karelerde ufuk eğimini inceleme notu olarak gösterir. |
| **SD karttan içe aktarma** | Dosyaları bilgisayara kopyalar ve içerik doğrulaması yapar; kaynak karta yazmaz. |
| **Geri alma ve kurtarma** | Dosya işlemlerini günlükle izler; yarım kalan işlemleri sonraki açılışta kurtarmaya sunar. |

Hassasiyet ayarları çekime göre değiştirilebilir. Analiz sonuçları önbelleğe alınır; aynı dosyayı yeniden açmak veya eşikleri değiştirmek her zaman yeniden görüntü çözmeyi gerektirmez.

## Desteklenen dosyalar

| Tür | Uzantılar |
| --- | --- |
| RAW | `CR2`, `CR3`, `NEF`, `ARW`, `RAF`, `ORF`, `RW2`, `DNG`, `PEF` |
| JPEG | `JPG`, `JPEG` |
| HEIF | `HEIC`, `HEIF`, `HIF` |
| PNG | `PNG` |

RAW dosyaları önizlemeleri üzerinden analiz edilir. Aynı adlı RAW ve eşlik eden görüntüler birlikte ele alınabilir. Bir uzantının desteklenmesi, o uzantıyı kullanan her kamera varyantının önizlemesinin okunacağını garanti etmez; okunamayan dosyalar hata olarak bildirilir.

## Başlangıç

### Kurulum paketi

[Son sürümden](https://github.com/OkanKeskin/ayikla/releases/latest) `AyiklaApp-win-Setup.exe` dosyasını indirip çalıştır; ayrıca .NET kurman gerekmez. Kurmadan denemek için `AyiklaApp-win-Portable.zip` dosyasını bir klasöre açabilirsin.

Paket dijital olarak imzalı değildir: Windows SmartScreen uyarı gösterebilir. Dosyanın SHA-256 değerini sürüm notundakiyle karşılaştırabilirsin.

### Kaynak koddan

Mevcut yerel kitaplıklar ve paketleme akışı **Windows x64** içindir. macOS/Linux bu sürümde doğrulanmış dağıtım hedefleri değildir.

Kaynak koddan çalıştırmak için Git ve **.NET 10 SDK** gerekir. Komutları PowerShell'de çalıştır:

```powershell
git clone https://github.com/OkanKeskin/ayikla.git
cd ayikla
dotnet restore Ayikla.sln
dotnet build Ayikla.sln -c Release --no-restore
dotnet run --project src/Ayikla.App -c Release --no-build
```

Yerel yüz/göz modelleri depoda bulunur ve derleme sırasında uygulama çıktısına kopyalanır. Model kaynakları ve doğrulama bilgileri [models/README.md](models/README.md) dosyasındadır.

### İsteğe bağlı RAW önizleme yedeği

LibRaw'ın önizleme çıkaramadığı bazı dosyalarda ExifTool yedek yöntem olarak kullanılabilir. Uygulamayı derlemeden önce indir:

```powershell
powershell -File tools/get-exiftool.ps1
```

ExifTool, `tools/exiftool/` altına indirilir; mevcutsa derleme çıktısına eklenir. İlk kurulumda bağımlılıkları indirmek internet gerektirir; fotoğraf analizi yerel çalışır.

## Kullanım

1. **Çekimini aç.** Fotoğrafları veya klasörü pencereye sürükle ya da klasör seçiciyi kullan. Çıkarılabilir sürücüdeki fotoğraflar için önce içe aktarma akışı açılır.
2. **Analizi incele.** Bulanık, karanlık, aşırı aydınlık ve olası kapalı göz bulgularına bak; hassasiyeti çekime göre ayarla.
3. **Karar ver.** Kareleri büyük önizlemede aç, serileri karşılaştır, tutacaklarını ve eleyeceklerini işaretle. İstersen yıldız veya renk ekle.
4. **İşlem modunu seç.** XMP etiketleme, `_Elenenler` klasörüne taşıma veya işletim sisteminin çöp kutusuna gönderme seçeneklerinden birini kullan.
5. **Özeti onayla.** “Uygula” işlem özetini açar. Dosyalara işlem yapılması için ayrıca onay vermen gerekir.

Son işlem **Geri al** ile geri çevrilebilir. Önceki oturumda yarım işlem varsa üstteki **Yarım işlemleri geri al** düğmesi kurtarma akışını açar.

### Dosya işlemleri

| Mod | Sonuç |
| --- | --- |
| XMP ile etiketle | Fotoğrafı yerinde bırakır; yanındaki XMP dosyasını oluşturur veya mevcut içerikle birleştirir. |
| `_Elenenler` klasörüne taşı | Elenen dosyaları çekimin alt klasörüne taşır. Eşleşen RAW, görüntü ve ilgili XMP birlikte işlenir. |
| Çöp kutusuna gönder | Dosyaları işletim sisteminin geri dönüşüm mekanizmasına gönderir. |

Uygulamada kalıcı silme komutu yoktur. Geri alma sırasında kaynak konumda başka bir dosya varsa üzerine yazılmaz. Kurtarmada içerik uyuşmazlığı veya erişim sorunu varsa işlem raporlanır; her koşulda otomatik kurtarma garanti edilmez.

## Klavye kısayolları

Fotoğraf inceleme ekranında:

| Kısayol | İşlem |
| --- | --- |
| Ok tuşları | Kareler arasında gezin |
| `Enter` | Büyük önizlemeyi aç/kapat |
| `P` / `X` / `U` | Tut / ele / kararı kaldır |
| `0`–`5` | Yıldız puanı ver; `0` ile kaldır |
| `6` / `7` / `8` / `9` | Kırmızı / sarı / yeşil / mavi renk etiketini değiştir |
| `Shift` + `1`–`5` | En az o kadar yıldızlı kareleri göster; `Shift` + `0` ile kapat (yalnızca ızgarada) |
| `C` | Seçili karenin serisini karşılaştır |
| `Alt` + `1`–`9` | Filtre seç (yalnızca ızgarada) |
| `Ctrl` + `Enter` | İşlem özetini aç |
| `Ctrl` + `Z` | Son dosya işlemini geri al |
| `Ctrl` + `,` | Ayarları aç |
| `Space` | Büyük önizlemede sığdırma / %100 yakınlaştırma |
| `F` | Büyük önizlemede odak haritasını aç/kapat |

## Analiz nasıl çalışır?

Ayıkla, klasik görüntü işleme ölçülerini küçük yerel yüz/göz modelleriyle birleştirir:

- **Keskinlik ve pozlama:** Görüntü ve uygun yüz/odak bölgelerinden ölçüler çıkarılır. Eşikler çekim segmentinin dağılımına göre değerlendirilir; tek bir sabit skor her çekime uygulanmaz.
- **Benzerlik ve seriler:** Görsel benzerlik ile çekim zamanları birlikte kullanılır. Kamera saat düzeltmeleri, birden fazla gövdeyle yapılan çekimleri sıralamaya yardımcı olur.
- **Yüzler ve gözler:** YuNet ve MediaPipe Face Mesh V2 modelleri OpenCV DNN üzerinden yerel çalışır. Model dosyaları bulunamazsa kural tabanlı yöntemlere dönülür.
- **Kişi eşleştirmesi:** Konum, kıyafet, saç ve ten görünümünden olası eşleşme kurulur. Biyometrik kimlik doğrulaması değildir; belirsiz eşleşmeler karşılaştırmadan çıkarılabilir.

**“Göz kapalı” bir olasılık uyarısıdır.** Tek başına otomatik eleme onayı sayılmaz. Gözlük, mimik, küçük yüzler, gürültü ve bilinçli hareket bulanıklığı gibi durumlar değerlendirmeyi zorlaştırabilir; son karar fotoğrafçıdadır.

## Gizlilik, önbellek ve tanılama

Fotoğraflar analiz için buluta gönderilmez. Varsayılan uygulama verileri Windows'ta `%LocalAppData%\Ayikla` altında tutulur:

| Konum | İçerik |
| --- | --- |
| `cache.db` ve `thumbs/` | Analiz önbelleği ve küçük resimler |
| `settings.json` | Kullanıcı ayarları |
| `journal/` | Dosya işlemleri ve geri alma kayıtları |
| `logs/` | Yerel uygulama günlükleri |

**Ayarlar → Tanılama raporu**, kaydetmeden önce raporu incelemene izin verir. Dışa aktarılan rapor sürüm, ortam, hata türü sayıları ve toplu analiz ölçümlerini içerir; fotoğraf, dosya yolu, EXIF ve ham günlükleri içermez. Rapor otomatik gönderilmez. Yerel ham günlükler ve işlem kayıtları ise dosya yolları içerebilir.

Geliştirme ve denemelerde ayrı bir veri klasörü kullanılabilir:

```powershell
$env:AYIKLA_DATA_DIR = Join-Path $PWD 'artifacts/local-profile'
dotnet run --project src/Ayikla.App
```

Bu ortam değişkeni mevcut PowerShell oturumu için geçerlidir.

## Testler

```powershell
dotnet test Ayikla.sln -m:1
```

Testler; analiz ve eşik kurallarını, RAW önizlemelerini, dosya işlemlerini, kurtarmayı, uygulama durumunu ve Avalonia Headless üzerinden gerçek pencere etkileşimlerini kapsar. Arayüz testlerini tek başına çalıştırmak için:

```powershell
dotnet test tests/Ayikla.Ui.Tests
```

Bazı görüntü testleri ayrıca örnek veri gerektirir. Örnekler Git'e eklenmez; indirme betikleri internet kullanır:

```powershell
powershell -File tests/get-samples.ps1
powershell -File tests/get-open-photos.ps1
```

Kullanıcıya ait etiketli çekim kümeleri depoda dağıtılmaz. İlgili veri bulunmadığında bu testler atlanır. Gerçek Windows çöp kutusu testleri varsayılan olarak kapalıdır; yalnız kendi geçici dosyalarıyla çalıştırmak için:

```powershell
$env:AYIKLA_RECYCLE_TESTS = '1'
dotnet test tests/Ayikla.Infrastructure.Tests --filter FullyQualifiedName~RecycleBinIntegrationTests
Remove-Item Env:AYIKLA_RECYCLE_TESTS
```

Etiketli veri üzerinde önce/sonra kalite raporları `tests/compare-quality.ps1` ile karşılaştırılabilir. Kararlılık çalışmasının ölçümleri, test sonuçları ve bilinen sınırları [geliştirme notlarında](docs/stability-culling.txt) açıklanır. Test sayısı ve atlanan testler makinedeki örnek verilere göre değişebilir.

## Windows paketi oluşturma

```powershell
powershell -File tools/publish.ps1 -Version 0.9.0
```

Betik self-contained uygulamayı `artifacts/publish/`, Velopack kurulum paketlerini `artifacts/release/` altında üretir. Son kullanıcı makinesinde ayrıca .NET kurulması gerekmez. Betik bu iki çıktı klasörünü yeniden oluşturur; kurulum paketini çalıştırmaz.

## Proje yapısı

```text
src/
  Ayikla.App/             Avalonia arayüzü ve görünüm modelleri
  Ayikla.Core/            Analiz modelleri, eşikler ve seçim kuralları
  Ayikla.Imaging/         Görüntü analizi, EXIF ve önizleme çıkarma
  Ayikla.Infrastructure/  SQLite, içe aktarma, XMP ve dosya işlemleri
  Ayikla.Benchmark/       Analiz hattı performans aracı
tests/                   Birim, entegrasyon, görüntü ve arayüz testleri
models/                  Yerel ONNX modelleri, kaynak ve lisans bilgileri
tools/                   Bağımlılık indirme ve paketleme betikleri
docs/                    Geliştirme notları ve bileşen lisansları
```

Temel teknolojiler: **C# / .NET 10**, **Avalonia 11**, **CommunityToolkit.Mvvm**, **OpenCvSharp**, **LibRaw**, **Magick.NET**, **MetadataExtractor**, **SQLite** ve **xUnit**. Paket sürümleri [Directory.Packages.props](Directory.Packages.props) dosyasında merkezi olarak yönetilir.

## Hata bildirimi ve katkı

[Issues](https://github.com/OkanKeskin/ayikla/issues) üzerinden sorunu, tekrar üretme adımlarını, beklenen davranışı ve kullanılan dosya türünü paylaşabilirsin. Gerekirse gözden geçirdiğin tanılama raporunu ekle. Özel çekimleri veya ham günlükleri herkese açık bir bildirime eklemek zorunda değilsin.

Kod değişikliklerinde ilgili testleri çalıştır; örnek fotoğrafları, uygulama verilerini ve derleme çıktılarını commit'e ekleme. Dosya güvenliğini ve kullanıcı onayı akışını koru.

## Lisans ve bileşenler

Üçüncü taraf bağımlılıklarının bildirimleri [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md), lisans metinleri [docs/LICENSES](docs/LICENSES) altında bulunur. Yerel modellerin kaynakları, lisansları ve SHA-256 değerleri [models/README.md](models/README.md) dosyasında listelenir.

Ayıkla uygulamasının kaynak kodu için ayrı bir proje lisansı henüz belirtilmemiştir; üçüncü taraf lisansları uygulamanın kendi lisansı olarak sunulmaz.
