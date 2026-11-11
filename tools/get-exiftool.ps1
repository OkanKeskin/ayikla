# ExifTool'u (Windows 64 bit) indirir, resmi SHA-256 ile doğrular ve tools/exiftool altına açar.
# Uygulama, LibRaw önizleme çıkaramazsa yedek olarak bu ExifTool'u kullanır (CLAUDE.md 7.1).
# Kullanım:  powershell -ExecutionPolicy Bypass -File tools/get-exiftool.ps1
$ErrorActionPreference = 'Stop'

$version = '13.63'
$sha256 = '7a4bff4b1d6ee15adef882837847f76c0ed23228d294feed285939b6c9b293bd'
$url = "https://sourceforge.net/projects/exiftool/files/exiftool-${version}_64.zip/download"

$target = Join-Path $PSScriptRoot 'exiftool'
if (Test-Path (Join-Path $target 'exiftool.exe')) {
    Write-Host "ExifTool zaten kurulu: $target"
    exit 0
}

$work = Join-Path ([IO.Path]::GetTempPath()) "ayikla-exiftool-$version"
New-Item -ItemType Directory -Force $work | Out-Null
$zip = Join-Path $work "exiftool-${version}_64.zip"

Write-Host "İndiriliyor: $url"
Invoke-WebRequest -Uri $url -OutFile $zip -UserAgent 'Wget/1.21' -UseBasicParsing

$actual = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
if ($actual -ne $sha256) { throw "SHA-256 uyuşmuyor. Beklenen $sha256, gelen $actual" }

Expand-Archive $zip -DestinationPath $work -Force
$extracted = Join-Path $work "exiftool-${version}_64"
New-Item -ItemType Directory -Force $target | Out-Null
Copy-Item (Join-Path $extracted 'exiftool_files') $target -Recurse -Force
Copy-Item (Join-Path $extracted 'exiftool(-k).exe') (Join-Path $target 'exiftool.exe') -Force

Write-Host "ExifTool $version kuruldu: $target"
