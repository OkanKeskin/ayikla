# Üçüncü taraf bildirimleri

Ayıkla aşağıdaki bileşenleri kullanır ve yayın paketiyle birlikte dağıtır. Lisans metinlerinin tamamı `LICENSES/`
klasöründedir (kaynakta `docs/LICENSES/`). Lisans türleri her paketin NuGet tanımından (`nuspec`) alınmıştır.

| Bileşen | Sürüm | Lisans | Metin | Kaynak |
|---|---|---|---|---|
| Avalonia (Avalonia, Desktop, Win32, Skia, Themes.Fluent, Themes.Simple, Controls.ColorPicker, Remote.Protocol, FreeDesktop, Native, X11) | 11.3.23 | MIT | `MIT.txt` | https://github.com/AvaloniaUI/Avalonia |
| Avalonia.Controls.ItemsRepeater | 11.1.5 | MIT | `MIT.txt` | https://github.com/AvaloniaUI/Avalonia |
| Avalonia.Angle.Windows.Natives (ANGLE) | 2.1.25547 | BSD-3-Clause | `BSD-3-Clause.txt` | https://chromium.googlesource.com/angle/angle |
| MicroCom.Runtime | 0.11.0 | MIT | `MIT.txt` | https://github.com/kekekeks/MicroCom |
| Tmds.DBus.Protocol | 0.21.3 | MIT | `MIT.txt` | https://github.com/tmds/Tmds.DBus |
| SkiaSharp (+ Skia) | 2.88.9 | MIT (Skia: BSD-3-Clause) | `MIT.txt`, `BSD-3-Clause.txt` | https://github.com/mono/SkiaSharp |
| HarfBuzzSharp (+ HarfBuzz) | 8.3.1.1 | MIT (HarfBuzz: "Old MIT") | `MIT.txt` | https://github.com/mono/SkiaSharp, https://github.com/harfbuzz/harfbuzz |
| Inter yazı tipi (Avalonia.Fonts.Inter) | 11.3.23 | SIL OFL 1.1 — Copyright (c) 2016 The Inter Project Authors | `OFL-1.1.txt` | https://github.com/rsms/inter |
| CommunityToolkit.Mvvm | 8.4.2 | MIT | `MIT.txt` | https://github.com/CommunityToolkit/dotnet |
| OpenCvSharp4 (+ OpenCvSharpExtern) | 4.13.0.20260627 | Apache-2.0 | `Apache-2.0.txt` | https://github.com/shimat/opencvsharp |
| OpenCV (OpenCvSharpExtern içinde) | 4.13 | Apache-2.0 | `Apache-2.0.txt` | https://opencv.org |
| Sdcb.LibRaw | 0.21.1.7 | MIT | `MIT.txt` | https://github.com/sdcb/Sdcb.LibRaw |
| LibRaw (Sdcb.LibRaw.runtime.win64, `libraw.dll`) | 0.21.1 | LGPL-2.1-only veya CDDL-1.0 (seçimli) | `LGPL-2.1-only.txt`, `CDDL-1.0.txt` | https://www.libraw.org, kaynak: https://github.com/LibRaw/LibRaw |
| MetadataExtractor | 2.9.3 | Apache-2.0 | `Apache-2.0.txt` | https://github.com/drewnoakes/metadata-extractor-dotnet |
| XmpCore (Adobe XMP Core .NET bağlantı noktası) | 6.1.10.1 | BSD-3-Clause (Adobe XMP Toolkit) | `BSD-3-Clause.txt` | https://github.com/drewnoakes/xmp-core-dotnet |
| Microsoft.Data.Sqlite | 10.0.15 | MIT | `MIT.txt` | https://github.com/dotnet/efcore |
| SQLitePCLRaw (bundle, core, provider, lib.e_sqlite3) | 2.1.13 | Apache-2.0 | `Apache-2.0.txt` | https://github.com/ericsink/SQLitePCL.raw |
| SQLite (`e_sqlite3.dll`) | — | Kamu malı (public domain) | — | https://sqlite.org/copyright.html |
| System.IO.Hashing | 10.0.15 | MIT | `MIT.txt` | https://github.com/dotnet/runtime |
| Magick.NET (Magick.NET-Q8-AnyCPU, Magick.NET.Core) | 14.17.2 | Apache-2.0 | `Apache-2.0.txt` | https://github.com/dlemstra/Magick.NET |
| ImageMagick ve içerdiği kitaplıklar (libheif, libde265 — LGPL; diğerleri) | Magick.NET 14.17.2 ile | Bileşen başına (pakette gelen bildirim) | `Magick.NET-Notice.txt` | https://imagemagick.org |
| ExifTool (Phil Harvey) ve paketle gelen Perl | 13.63 | Perl ile aynı koşullar: Artistic License veya GPL 1+ | `Artistic-1.0-Perl.txt`, `GPL-1.0-or-later.txt` | https://exiftool.org |
| Velopack | 1.2.161 | MIT | `MIT.txt` | https://github.com/velopack/velopack |
| Lucide simgeleri | — | ISC (aşağıda) | `ISC.txt` | https://lucide.dev |
| .NET çalışma zamanı (self-contained yayın) | 10.0 | MIT | `MIT.txt` | https://github.com/dotnet/runtime |

## Notlar

- **LibRaw** yalnızca dinamik bağlı (`libraw.dll`) olarak kullanılır ve değiştirilmemiştir; kaynak kodu yukarıdaki
  adresten edinilebilir. LGPL 2.1 kapsamında kullanıcı bu kitaplığı kendi derlediği uyumlu bir sürümle değiştirebilir.
- **libheif / libde265** (ImageMagick yerel kitaplığı içinde, HEIC / HEIF çözme) GNU LGPL kapsamındadır; lisans
  metinleri ve sürümleri `Magick.NET-Notice.txt` içindedir, kaynaklar: https://github.com/strukturag/libheif,
  https://github.com/strukturag/libde265. HEVC çözümü bazı ülkelerde patent lisansına tabi olabilir; ticari dağıtımda
  ayrıca değerlendirilmelidir.
- **ExifTool** yalnızca LibRaw önizleme çıkaramazsa yedek olarak, ayrı bir süreç şeklinde çalıştırılır.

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
