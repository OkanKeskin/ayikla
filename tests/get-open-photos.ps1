# Aşama 7.2 açık lisanslı ölçüm seti: tests/open-photos.json'daki Wikimedia Commons fotoğraflarını
# tests/samples/acik/<set>/ altına indirir (git dışı). Var olan ve SHA1'i tutan dosya atlanır.
# Fotoğraflar dağıtılmaz; yazar ve lisans manifestte. Kullanım: powershell -File tests/get-open-photos.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$manifest = Get-Content -Raw -Encoding UTF8 (Join-Path $PSScriptRoot 'open-photos.json') | ConvertFrom-Json
$target = Join-Path $PSScriptRoot 'samples/acik'
$userAgent = 'AyiklaTestFetcher/1.0 (test fixture download)'

function Get-Sha1([string] $path) {
    (Get-FileHash -Algorithm SHA1 -LiteralPath $path).Hash.ToLowerInvariant()
}

$downloaded = 0; $skipped = 0; $mismatch = 0
foreach ($photo in $manifest.photos) {
    $folder = Join-Path $target $photo.set
    New-Item -ItemType Directory -Force $folder | Out-Null
    $path = Join-Path $folder $photo.file
    if ((Test-Path -LiteralPath $path) -and (Get-Sha1 $path) -eq $photo.sha1) {
        $skipped++
        continue
    }

    Invoke-WebRequest -Uri $photo.url -OutFile $path -UserAgent $userAgent -UseBasicParsing
    Start-Sleep -Milliseconds 500
    $downloaded++
    if ((Get-Sha1 $path) -ne $photo.sha1) {
        # Commons küçük resimleri zamanla yeniden üretilebilir; görüntü aynıdır, etiketler geçerli kalır.
        Write-Warning "$($photo.set)/$($photo.file): SHA1 farklı (küçük resim yeniden üretilmiş olabilir)"
        $mismatch++
    }
}

$sets = ($manifest.photos | Select-Object -ExpandProperty set -Unique).Count
Write-Host "$($manifest.photos.Count) dosya, $sets set: $downloaded indirildi, $skipped zaten vardı, $mismatch SHA1 uyarısı"
