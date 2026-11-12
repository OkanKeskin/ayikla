# Örnek RAW dosyalarını raw.pixls.us'tan (CC0) indirir ve SHA-256 ile doğrular.
# Dosyalar tests/samples altına konur; bu klasör git'e eklenmez (.gitignore).
# Örnek dosyalı testler ([SampleFact] / [SampleTheory]) bu klasör yoksa atlanır.
# Kullanım:  powershell -ExecutionPolicy Bypass -File tests/get-samples.ps1
$ErrorActionPreference = 'Stop'

$samples = @(
    @{ Name = 'canon_5d4.CR2';     Source = 'Canon/EOS 5D Mark IV/B13A0729.CR2';                              Sha = '85bfec149261ffbae90797e45caae5e204e1e61ac62b92783925b5ee0f267d76' }
    @{ Name = 'canon_r6.CR3';      Source = 'Canon/EOS R6/Canon_EOS_R6_CRAW_ISO_100_nocrop_nodual.CR3';     Sha = '4775df76433b1e5844bc7a42b95d93efc8438c0a4cd9681e120e23fe3e3007e8' }
    @{ Name = 'nikon_z6.NEF';      Source = 'Nikon/Z 6/DSC_0750.NEF';                                         Sha = 'b4cdb8ecf8a971ec023dd242251c6cbfb19966914e37c2311dc9813a7ab5e15f' }
    @{ Name = 'sony_a7m3.ARW';     Source = 'Sony/ILCE-7M3/_DSC0009.ARW';                                     Sha = '250784580ea527442c09004417bb0eead484f2bf3ee8f9121a776ac65bb50d0f' }
    @{ Name = 'fuji_xt3.RAF';      Source = 'Fujifilm/X-T3/AFXT2720.RAF';                                     Sha = '24abd27b4a200f3170ea1579672944b807d0eb35bf21422a3937bb644f27f2eb' }
    @{ Name = 'olympus_em1m2.ORF'; Source = 'Olympus/E-M1MarkII/Olympus_EM1mk2_Standard_20MP.ORF';            Sha = '4bc52d99e4fbf2f09335a3301a4634bc261a98441edb824434ec069f7026cd71' }
    @{ Name = 'panasonic_g9.RW2';  Source = 'Panasonic/DC-G9/P1000475.RW2';                                   Sha = '7c24fefb1f73ad45c42a0be0078e15b7e91deab1d623efceebfc3c4d0d06135c' }
    @{ Name = 'pentax_k1.PEF';     Source = 'Pentax/K-1/IMGP8550.PEF';                                        Sha = '068c902e7b38ac31c7c6eca5c55f69ca395ec6aa7170489281b692a893d0fee9' }
    @{ Name = 'pentax_k1.DNG';     Source = 'Pentax/K-1/IMGP8551.DNG';                                        Sha = '350ad3378e5ed048292640cc3bc3893d5bf4be3d186042161b4384fb1f1aa577' }
    # HEIF örneği: libheif deposunun örnek görüntüsü (yalnız yerel test; dağıtılmaz).
    @{ Name = 'libheif_example.heic'; Url = 'https://raw.githubusercontent.com/strukturag/libheif/master/examples/example.heic'; Sha = '7f8b363e4936c0666a25f64f3a92fda10bd8e5453be4592530b65a55dd98f3f2' }
)

$target = Join-Path $PSScriptRoot 'samples'
New-Item -ItemType Directory -Force $target | Out-Null

foreach ($s in $samples) {
    $file = Join-Path $target $s.Name
    if ((Test-Path $file) -and (Get-FileHash $file -Algorithm SHA256).Hash.ToLowerInvariant() -eq $s.Sha) {
        Write-Host "Var: $($s.Name)"
        continue
    }

    $url = if ($s.Url) { $s.Url } else { 'https://raw.pixls.us/data/' + ((($s.Source -split '/') | ForEach-Object { [Uri]::EscapeDataString($_) }) -join '/') }
    Write-Host "İndiriliyor: $($s.Name)"
    Invoke-WebRequest -Uri $url -OutFile $file -UseBasicParsing

    $actual = (Get-FileHash $file -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($actual -ne $s.Sha) { throw "$($s.Name): SHA-256 uyuşmuyor. Beklenen $($s.Sha), gelen $actual" }
}

Write-Host "Tüm örnekler hazır: $target"
