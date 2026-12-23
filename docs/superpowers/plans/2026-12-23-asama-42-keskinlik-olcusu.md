# Aşama 42: Logaritmik tonda keskinlik ölçüsü (denendi, uygulanmadı)

**Kullanıcı isteği (2026-12-23):** "Sıra mantıklı, dediklerinden devam et." Seride "önce göz, sonra keskinlik" sırası (Bölüm 5.6)
kalıyor; Aşama 41'in "sonraki aday"ı olan ölçü denendi.

**Karar: ürün kodu değişmedi.** Aşama 41'deki öneri iki sete dayanıyordu; bağımsız setlerde ölçü daha kötü çıktı.

## Yöntem

Her kare ürünün analizörüyle bir kez ölçüldü, yanına log tonlu hücreler yazıldı (`log(1 + Y/k)`, k = 4, 16, 64). İki ölçü de
gerçek eşik motorundan geçirildi; karanlık telafisinin kuvveti 0–1,5 arasında denendi. Yeni setler (git'e eklenmez):

| Set | Lisans | Kullanımı |
|---|---|---|
| `snah/GOPRO_Large` (test, 124 çift) | CC BY 4.0 | gündüz hareket bulanıklığı |
| `JacobLinCool/DPDD` (test + val, 150 çift) | MIT | "bulanık" kareler geniş diyafram, ön plan çoğunlukla net: **yanlış alarm** ölçümü |

## Sonuç (Orta hassasiyet, k = 16, telafi 0,5)

| Ölçüm | Şimdiki | Log ton |
|---|---|---|
| Düğün seti, gerçek bulanık (5) | **5** | 0 |
| GoPro, bulanık yakalanan (124) | **83** | 67 |
| GoPro, net kare yanlış (124) | **8** | 18 |
| Açık set, bulanık yakalanan (22) | 10 | 10 |
| Açık set, iyi karelerde yanlış | **5** | 8 |
| DPDD, geniş diyafram yanlış (150) | 13 | 11 |
| RealBlur gece, sarsıntılı yakalanan (980) | 210 | **377** |
| RealBlur gece, net kare yanlış (980) | 3 | **0** |

Etiketli çekimde fark yok. k = 4 ve k = 64 ile de düğün setinde en çok 1 / 5 yakalandı.

**Neden:** logaritma gölgeleri açar. Aydınlık ve loş kareleri karışık çekimde net karelerin skorları birbirinden uzaklaşır (düğün
setinde robust ölçek 0,44 → 0,92), bulanık kareler bu yayılımın içinde kalır.

**Yalnız karanlık bölümde kullanmak:** parlaklığı 64'ün altındaki 23 sahnede yakalama %28 → %33; rastgele sahne seçimleriyle
oynama %3–30 ve %20–59. Fark güvenilir değil, bedeli ise her çekimin yeniden analizi. Yapılmadı.

## Ders

AUC ölçüsü tek başına yetmez: göreceli eşik motorunda net karelerin yayılımı belirleyicidir. Yeni bir ölçü önce düğün seti ve GoPro
ile denenmeli. Düğün setinin bulanık kareleri `WeddingShootTests` ile korunur.
