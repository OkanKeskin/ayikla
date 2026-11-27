# Üçüncü taraf bildirimleri

Ayıkla aşağıdaki bileşenleri kullanır ve yayın paketiyle birlikte dağıtır. Lisans türleri her paketin NuGet tanımından
(`nuspec`) alınmıştır; yerel (native) kitaplıklar yayın klasöründeki dosya adlarıyla listelenmiştir. Standart lisans
metinleri `LICENSES/`, her projenin kendi telif bildirimini taşıyan lisans dosyası `LICENSES/components/` altındadır
(kaynakta `docs/LICENSES/`).

| Bileşen (yayındaki dosya) | Sürüm | Lisans | Telif / lisans dosyası (`LICENSES/components/`) | Kaynak |
|---|---|---|---|---|
| Avalonia (Avalonia, Desktop, Win32, Skia, Themes.Fluent, Themes.Simple, Controls.ColorPicker, Remote.Protocol, FreeDesktop, Native, X11) | 11.3.23 | MIT | `Avalonia.txt` | https://github.com/AvaloniaUI/Avalonia |
| Avalonia.Controls.ItemsRepeater | 11.1.5 | MIT | `Avalonia.txt` | https://github.com/AvaloniaUI/Avalonia |
| ANGLE (`av_libglesv2.dll`, Avalonia.Angle.Windows.Natives) | 2.1.25547 | BSD-3-Clause | `ANGLE.txt` | https://chromium.googlesource.com/angle/angle |
| MicroCom.Runtime | 0.11.0 | MIT | `MicroCom.txt` | https://github.com/kekekeks/MicroCom |
| Tmds.DBus.Protocol | 0.21.3 | MIT | `Tmds.DBus.txt` | https://github.com/tmds/Tmds.DBus |
| SkiaSharp (`libSkiaSharp.dll`) + Skia | 2.88.9 | MIT; Skia: BSD-3-Clause | `SkiaSharp.txt`, `Skia.txt` | https://github.com/mono/SkiaSharp |
| HarfBuzzSharp (`libHarfBuzzSharp.dll`) + HarfBuzz | 8.3.1.1 | MIT; HarfBuzz: "Old MIT" | `SkiaSharp.txt`, `HarfBuzz.txt` | https://github.com/harfbuzz/harfbuzz |
| Inter yazı tipi (Avalonia.Fonts.Inter) | 11.3.23 | SIL OFL 1.1 | `Inter.txt` | https://github.com/rsms/inter |
| CommunityToolkit.Mvvm | 8.4.2 | MIT | `CommunityToolkit.Mvvm-License.md`, `CommunityToolkit.Mvvm-ThirdPartyNotices.txt` | https://github.com/CommunityToolkit/dotnet |
| OpenCvSharp4 (`OpenCvSharpExtern.dll`) | 4.13.0.20260627 | Apache-2.0 | `OpenCvSharp.txt` | https://github.com/shimat/opencvsharp |
| OpenCV (`OpenCvSharpExtern.dll` içinde) | 4.13 | Apache-2.0 | `OpenCV.txt` | https://opencv.org |
| Sdcb.LibRaw | 0.21.1.7 | MIT | `Sdcb.LibRaw.txt` | https://github.com/sdcb/Sdcb.LibRaw |
| LibRaw (`raw_r.dll`, Sdcb.LibRaw.runtime.win64) | 0.21.1 | LGPL-2.1-only veya CDDL-1.0 (seçimli) | `LibRaw-COPYRIGHT.txt` (+ `../LGPL-2.1-only.txt`, `../CDDL-1.0.txt`) | https://www.libraw.org, kaynak: https://github.com/LibRaw/LibRaw |
| libjpeg-turbo (`jpeg8.dll`, Sdcb.LibRaw.runtime.win64) | — | IJG + BSD-3-Clause + zlib | `libjpeg-turbo.txt`, `libjpeg-turbo-README.ijg.txt` | https://libjpeg-turbo.org — *This software is based in part on the work of the Independent JPEG Group.* |
| Little CMS (`lcms2.dll`, Sdcb.LibRaw.runtime.win64) | — | MIT | `LittleCMS.txt` | https://www.littlecms.com |
| zlib (`zlib1.dll`, Sdcb.LibRaw.runtime.win64) | — | Zlib | `zlib.txt` | https://zlib.net |
| MetadataExtractor | 2.9.3 | Apache-2.0 | `MetadataExtractor.txt` | https://github.com/drewnoakes/metadata-extractor-dotnet |
| XmpCore (Adobe XMP Core .NET bağlantı noktası) | 6.1.10.1 | Adobe XMP BSD lisansı | https://www.adobe.com/devnet/xmp/library/eula-xmp-library-java.html | https://github.com/drewnoakes/xmp-core-dotnet |
| Microsoft.Data.Sqlite | 10.0.15 | MIT | `Microsoft.Data.Sqlite.txt` | https://github.com/dotnet/efcore |
| SQLitePCLRaw (bundle, core, provider, lib.e_sqlite3) | 2.1.13 | Apache-2.0 | `SQLitePCLRaw.txt` | https://github.com/ericsink/SQLitePCL.raw |
| SQLite (`e_sqlite3.dll`) | — | Kamu malı (public domain) | — | https://sqlite.org/copyright.html |
| System.IO.Hashing ve .NET çalışma zamanı (self-contained yayın) | 10.0 | MIT | `dotnet-runtime.txt` | https://github.com/dotnet/runtime |
| Magick.NET (Magick.NET-Q8-AnyCPU, Magick.NET.Core) | 14.17.2 | Apache-2.0 | `Magick.NET.txt` | https://github.com/dlemstra/Magick.NET |
| ImageMagick ve içerdiği kitaplıklar (`Magick.Native-Q8-x64.dll`: libheif, libde265 — LGPL; diğerleri) | Magick.NET 14.17.2 ile | Bileşen başına | `../Magick.NET-Notice.txt` | https://imagemagick.org |
| YuNet yüz bulucu modeli (`models/face_detection_yunet_2023mar.onnx`, Aşama 26) | 2023mar | MIT (telif Shiqi Yu) | `YuNet.txt` | https://github.com/opencv/opencv_zoo/tree/main/models/face_detection_yunet |
| MediaPipe Face Mesh V2 modeli (`models/face_landmarks_v2.onnx`, Aşama 26; Google MediaPipe'ın ONNX dönüşümü) | V2 | Apache-2.0 | `MediaPipe-NOTICE.txt` (+ `../Apache-2.0.txt`) | https://developers.google.com/mediapipe, dönüşüm: https://huggingface.co/fernandotonon/QtMeshEditor-facemesh-onnx |
| ExifTool (Phil Harvey) ve paketle gelen Perl (`exiftool/`) | 13.63 | Perl ile aynı koşullar: Artistic License veya GPL 1+ | `../Artistic-1.0-Perl.txt`, `../GPL-1.0-or-later.txt` | https://exiftool.org |
| Velopack | 1.2.161 | MIT | `Velopack.txt` | https://github.com/velopack/velopack |
| Lucide simgeleri | — | ISC | `Lucide.txt` | https://lucide.dev |
## Notlar

- **LibRaw** yalnızca dinamik bağlı (`raw_r.dll`) olarak kullanılır ve değiştirilmemiştir; kaynak kodu yukarıdaki
  adresten edinilebilir. LGPL 2.1 kapsamında kullanıcı bu kitaplığı kendi derlediği uyumlu bir sürümle değiştirebilir.
- **libheif / libde265** (ImageMagick yerel kitaplığı içinde, HEIC / HEIF çözme) GNU LGPL kapsamındadır; lisans
  metinleri ve sürümleri `Magick.NET-Notice.txt` içindedir, kaynaklar: https://github.com/strukturag/libheif,
  https://github.com/strukturag/libde265. HEVC çözümü bazı ülkelerde patent lisansına tabi olabilir; ticari dağıtımda
  ayrıca değerlendirilmelidir.
- **ExifTool** yalnızca LibRaw önizleme çıkaramazsa yedek olarak, ayrı bir süreç şeklinde çalıştırılır.
- **YuNet** ve **MediaPipe Face Mesh V2** (Aşama 26) yalnız yüz ve göz için, bilgisayarda (OpenCV DNN ile, çevrimdışı)
  çalışır; fotoğraflar dışarı gönderilmez. Kaynak, lisans ve SHA-256: `models/README.md`.

## Lucide simgeleri

`src/Ayikla.App/Theme/Icons.axaml` içindeki simge yolları Lucide projesinden (https://lucide.dev) alınmıştır.

ISC License — Copyright (c) for portions of Lucide are held by Cole Bemis 2013-2022 as part of Feather (MIT).
All other copyright (c) for Lucide are held by Lucide Contributors 2022.

Permission to use, copy, modify, and/or distribute this software for any purpose with or without fee is hereby
granted, provided that the above copyright notice and this permission notice appear in all copies.

THE SOFTWARE IS PROVIDED "AS IS" AND THE AUTHOR DISCLAIMS ALL WARRANTIES WITH REGARD TO THIS SOFTWARE INCLUDING
ALL IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS. IN NO EVENT SHALL THE AUTHOR BE LIABLE FOR ANY SPECIAL,
DIRECT, INDIRECT, OR CONSEQUENTIAL DAMAGES OR ANY DAMAGES WHATSOEVER RESULTING FROM LOSS OF USE, DATA OR PROFITS,
WHETHER IN AN ACTION OF CONTRACT, NEGLIGENCE OR OTHER TORTIOUS ACTION, ARISING OUT OF OR IN CONNECTION WITH THE
USE OR PERFORMANCE OF THIS SOFTWARE.
