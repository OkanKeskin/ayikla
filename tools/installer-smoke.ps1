# Aşama 7.2 kurulum paketi duman testi: artifacts/release/AyiklaApp-win-Setup.exe ile kur → çalıştır → kapat → kaldır.
# Kullanıcının uygulama verisi (%LocalAppData%\Ayikla: ayarlar, önbellek, geri alma günlüğü) önce salt kopyayla
# yedeklenir; kaldırmanın ona dokunmadığı SHA256 ile denetlenir. Bu betik yalnız kurulum klasörünü
# (%LocalAppData%\AyiklaApp) kaldırır; veri klasöründe hiçbir şeyi silmez ya da değiştirmez.
#   powershell -File tools/installer-smoke.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$setup = Join-Path $root 'artifacts/release/AyiklaApp-win-Setup.exe'
$installDir = Join-Path $env:LOCALAPPDATA 'AyiklaApp'
$dataDir = Join-Path $env:LOCALAPPDATA 'Ayikla'
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$backup = Join-Path $env:TEMP "ayikla-veri-yedek-$stamp"

if (-not (Test-Path $setup)) { throw "Kurulum paketi yok: $setup (önce tools/publish.ps1)" }
if (Test-Path $installDir) { throw "Kurulum klasörü zaten var: $installDir (önceki kurulum kaldırılmalı)" }

function Get-DataHashes {
    if (-not (Test-Path $dataDir)) { return @{} }
    $table = @{}
    Get-ChildItem -LiteralPath $dataDir -Recurse -File | ForEach-Object {
        try { $table[$_.FullName] = (Get-FileHash -Algorithm SHA256 -LiteralPath $_.FullName).Hash }
        catch { $table[$_.FullName] = 'KİLİTLİ' } # çalışan bir Ayıkla'nın açık tuttuğu dosya
    }
    return $table
}

# İki tablo arasındaki farklar: değişen, eksilen ve yeni dosyalar (kilitli dosya okunamazsa "aynı" sayılmaz).
function Compare-DataHashes($before, $after) {
    $diff = @()
    foreach ($key in $before.Keys) {
        if (-not $after.ContainsKey($key)) { $diff += "eksik: $key" }
        elseif ($after[$key] -ne $before[$key] -or $after[$key] -eq 'KİLİTLİ') { $diff += "değişti / okunamadı: $key" }
    }
    foreach ($key in $after.Keys) { if (-not $before.ContainsKey($key)) { $diff += "yeni: $key" } }
    return $diff
}

# 1. Yedek (yalnız kopya)
if (Test-Path $dataDir) {
    Copy-Item -Recurse -LiteralPath $dataDir -Destination $backup
    Write-Host "Veri yedeği: $backup"
}
$beforeInstall = Get-DataHashes

# 2. Kur. Kurulan uygulama (Velopack'in kurulumdan sonra başlattığı dahil) ortamı devralır ve geçici bir veri
# klasörü kullanır; kullanıcının ayarları, önbelleği ve geri alma günlüğü hiç açılmaz.
$env:AYIKLA_DATA_DIR = Join-Path $env:TEMP "ayikla-kurulum-veri-$stamp"
$p = Start-Process -FilePath $setup -ArgumentList '--silent' -PassThru -Wait
Write-Host "Kurulum çıkış kodu: $($p.ExitCode)"
$exe = Join-Path $installDir 'current/Ayikla.exe'
if (-not (Test-Path $exe)) { throw "Kurulumdan sonra $exe yok" }
$missing = $beforeInstall.Keys | Where-Object { -not (Test-Path -LiteralPath $_) }
if ($missing) { throw "Kurulum veri dosyalarını kaldırdı: $($missing -join ', ')" }

# 3. Kurulan uygulamayı çalıştır, ana pencereyi bekle, kapat (Velopack kurulumdan sonra kendisi de başlatmış olabilir)
Start-Sleep -Seconds 3
$running = @(Get-Process -Name 'Ayikla' -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$installDir*" })
if ($running.Count -eq 0) {
    $running = @(Start-Process -FilePath $exe -PassThru)
}
$window = $null
for ($i = 0; $i -lt 60 -and -not $window; $i++) {
    Start-Sleep -Milliseconds 500
    $window = $running | ForEach-Object { $_.Refresh(); $_ } | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
}
if (-not $window) { throw 'Kurulan uygulamanın ana penceresi 30 sn içinde açılmadı' }
Write-Host "Ana pencere açıldı: '$($window.MainWindowTitle)' (PID $($window.Id))"
$running | ForEach-Object { [void]$_.CloseMainWindow() }
$running | ForEach-Object { if (-not $_.WaitForExit(15000)) { throw "PID $($_.Id) kapanmadı" } }

# 4. Kaldır ve veri klasörünü karşılaştır
# Kaldırma komutu Velopack'in Windows'a kaydettiği UninstallString'dir ("Uygulamalar"daki Kaldır düğmesiyle aynı).
$entry = Get-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\AyiklaApp'
Write-Host "Kayıtlı kaldırma komutu: $($entry.UninstallString)"
if ($entry.UninstallString -notmatch '^"?(?<exe>[^"]+?\.exe)"?\s*(?<args>.*)$') { throw 'UninstallString çözülemedi' }
$uninstallArgs = @($Matches['args'] -split '\s+' | Where-Object { $_ })
if ($uninstallArgs -notcontains '--silent') { $uninstallArgs += '--silent' }
$u = Start-Process -FilePath $Matches['exe'] -ArgumentList $uninstallArgs -PassThru -Wait
Write-Host "Kaldırma çıkış kodu: $($u.ExitCode)"
for ($i = 0; $i -lt 30 -and (Test-Path (Join-Path $installDir 'current')); $i++) { Start-Sleep -Seconds 1 }
if (Test-Path (Join-Path $installDir 'current')) { throw "Kaldırmadan sonra $installDir\current duruyor" }

$afterUninstall = Get-DataHashes
# Kurulum, kurulan uygulamanın açılıp kapanması ve kaldırma birlikte: veri klasörü kurulum öncesiyle birebir aynı olmalı.
$changed = @(Compare-DataHashes $beforeInstall $afterUninstall)
if ($changed.Count -gt 0) { throw "Veri klasörü kurulum öncesinden farklı: $($changed -join '; ')" }
Write-Host "Kurulum, çalıştırma ve kaldırma veri klasörüne dokunmadı ($($afterUninstall.Count) dosya kurulum öncesiyle aynı). KURULUM DUMAN TESTİ GEÇTİ"
