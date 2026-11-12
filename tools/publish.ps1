# Self-contained Windows yayını ve Velopack kurulum paketi (Aşama 7).
#   artifacts/publish  : .NET kurulu olmayan makinede çalışan uygulama klasörü
#   artifacts/release  : Ayikla-win-Setup.exe, Ayikla-<sürüm>-full.nupkg, RELEASES / releases.win.json
# Kurulum paketi bu betikte ÇALIŞTIRILMAZ (kullanıcının bilgisayarına uygulama kurar).
param(
    [string] $Version = '0.7.0',
    [string] $Runtime = 'win-x64'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$publish = Join-Path $root 'artifacts/publish'
$release = Join-Path $root 'artifacts/release'
$icon = Join-Path $root 'src/Ayikla.App/Assets/ayikla.ico'

Push-Location $root
try {
    if (-not (Test-Path 'tools/exiftool/exiftool.exe')) {
        Write-Host 'ExifTool indiriliyor (RAW önizleme yedeği)...'
        & (Join-Path $PSScriptRoot 'get-exiftool.ps1')
    }

    # Yalnızca bu betiğin ürettiği klasörler temizlenir (eski dosyalar yayına karışmasın).
    foreach ($dir in $publish, $release) {
        if (Test-Path $dir) { Remove-Item -Recurse -Force $dir }
    }

    dotnet publish src/Ayikla.App -c Release -r $Runtime --self-contained true -o $publish -p:Version=$Version
    if ($LASTEXITCODE -ne 0) { throw 'dotnet publish başarısız' }

    # Yerel kitaplıklar ve yedekler yerinde mi?
    $required = @(
        'Ayikla.exe',
        'OpenCvSharpExtern.dll',
        'raw_r.dll',
        'Magick.Native-Q8-x64.dll',
        'e_sqlite3.dll',
        'exiftool/exiftool.exe',
        'THIRD-PARTY-NOTICES.md',
        'LICENSES/Magick.NET-Notice.txt'
    )
    $missing = $required | Where-Object { -not (Test-Path (Join-Path $publish $_)) }
    if ($missing) { throw "Yayında eksik: $($missing -join ', ')" }

    dotnet tool restore | Out-Null
    # packId kurulum klasörünü belirler (%LocalAppData%\{packId}); Velopack kurulum / kaldırmada bu klasörü temizler.
    # Uygulama verisi %LocalAppData%\Ayikla'da (Bölüm 7.3): aynı ad olursa ayarlar, önbellek ve geri alma günlüğü silinir.
    dotnet tool run vpk pack --packId AyiklaApp --packVersion $Version --packDir $publish --mainExe Ayikla.exe `
        --packTitle 'Ayıkla' --packAuthors 'Ayıkla' --icon $icon --outputDir $release
    if ($LASTEXITCODE -ne 0) { throw 'vpk pack başarısız' }

    $size = (Get-ChildItem $publish -Recurse -File | Measure-Object Length -Sum).Sum
    Write-Host ("Yayın klasörü: {0:N1} MB ({1} dosya)" -f ($size / 1MB), (Get-ChildItem $publish -Recurse -File).Count)
    Get-ChildItem $release -File | ForEach-Object { Write-Host ("  {0,-40} {1,8:N1} MB" -f $_.Name, ($_.Length / 1MB)) }
}
finally {
    Pop-Location
}
