# Aşama 7.2 uzun çalışma klasörü: bir kaynak klasördeki JPEG'lere sabit bağlantı (hard link) vererek N dosyalık bir
# klasör kurar. Kopya yok, disk harcamaz; kaynak dosyalar değişmez (yalnız bağlantı sayısı artar). Aynı birimde olmalı.
#   powershell -File tools/make-long-run.ps1 -Source tests/samples/ayiklama -Count 5000
#   powershell -File tools/make-long-run.ps1 -Remove     (yalnız bu betiğin kurduğu klasörü kaldırır; kaynaklar kalır)
param(
    [string] $Source = 'tests/samples/ayiklama',
    [int] $Count = 5000,
    [switch] $Remove
)

$ErrorActionPreference = 'Stop'
$target = Join-Path $env:TEMP 'ayikla-uzun-calisma'

if ($Remove) {
    if (Test-Path $target) {
        # Sabit bağlantı silmek yalnız o adı kaldırır; kaynak fotoğraf diskte kalır.
        Remove-Item -Recurse -Force $target
    }

    Write-Host "Kaldırıldı: $target"
    return
}

$sources = @(Get-ChildItem -LiteralPath (Resolve-Path $Source) -File | Where-Object { $_.Extension -match '^\.jpe?g$' })
if ($sources.Count -eq 0) { throw "Kaynakta JPEG yok: $Source" }
if (Test-Path $target) { throw "Hedef zaten var: $target (önce -Remove)" }
New-Item -ItemType Directory $target | Out-Null

for ($i = 0; $i -lt $Count; $i++) {
    $src = $sources[$i % $sources.Count]
    $link = Join-Path $target ('IMG_{0:D5}{1}' -f $i, $src.Extension.ToUpperInvariant())
    New-Item -ItemType HardLink -Path $link -Target $src.FullName | Out-Null
}

Write-Host "$Count bağlantı: $target ($($sources.Count) kaynak dosya)"
