# Aşama 24: Seri karşılaştırma ölçümü ve odak noktasında ayrıntı oranı

**Kullanıcı onayı (2026-11-25):** "kuralları bozmadan yapılabilecekleri en etkili sıra ile ilerlet. Önerdiğin sıraya uy."
Sıradaki madde 3 (seri hizalama ve göz farkı) ve madde 4'ün ikinci yarısı (bilinçli kapalı göz). Önce kullanıcının
verisinde ölçüldü; uygulanan, ölçümün gösterdiği iştir.

## Ölçümler (düğün seti, 52 kare; elle işaretli 29 yüz, 5 bulanık / 27 net etiket)

1. **Seri hizalama → göz karşılaştırması:** işaretli 29 yüzden yalnız 9'u bulunuyor; serilerdeki yüzlerin çoğu (03268/69,
   08962/63, 08710) hiçbir karede bulunmadığı için hizalayıp yüzü öteki karelere taşıyacak tohum yok. Darboğaz hizalama
   değil, bu ışıkta (sıcak, ten rengi duvar / gelinlik) gözün yerini bulmak.
2. **Kameranın odak noktası göz tohumu olarak:** Sony yüz / göz izlemeli AF'de nokta 22 karenin 17'sinde işaretli yüzün
   üstünde (≤ 1 göz arası). Ama noktanın çevresinde 6 farklı yüz boyutuyla göz bulucu 22 karenin yalnız 6'sında göz çifti
   buldu (ten parlaklığına dayalı göz malzemesi bu ışıkta çalışmıyor). Uygulanmadı.
3. **Seri içinde odak skoru karşılaştırması:** setteki 4 seride bulanık etiketli kare yok; varyans / parlaklık² skoru aynı
   seride özne hareketiyle 3 kat oynuyor (08962 81 → 08963 22, ikisi de net): seri kuralı yanlış "bulanık" verirdi. Uygulanmadı.
4. **Bilinçli kapalı göz etiketi:** "Tut" (P) kareyi zaten korur; ayrı etiket yeni bilgi vermiyor. Uygulanmadı.
5. **Odak noktasında ayrıntı oranı** (madde 5'in odak noktası kısmı): ince / kaba ölçek Laplacian enerjisi kontrasttan ve
   parlaklıktan bağımsız. Bulanık / net çiftlerin doğru sıralanma oranı %75 → %78 (son incelemenin kayan nokta, ön
   yumuşatma ve gürültü telafisi düzeltmeleriyle; ilk ölçülen %87 8 bit yuvarlamanın tesadüfüydü). **Uygulandı.**
   Kare içi "odak noktası en net bölgeden bulanık mı" denemesi DSC00191'i (gelin yumuşak, damat net) en alta koydu ama net
   DSC01509'u da (pullu gelinlik çok ince ayrıntı) yanlış işaretledi: uygulanmadı.

## Görev

`ISharpnessAnalyzer.FocusDetail(bgr, window)`: kayan noktada gri pencere; std(Laplacian(3×3 Gauss)) / std(Laplacian(Gauss σ 2)),
iki ölçekten de Immerkær gürültü tahmininin payı karesel çıkarılır; pencere < 32 px ya da gri std < 1,5 ise null.
`FrameAnalyzer` odak skorunu bununla ölçer (analiz karesi, 1024). Eleme kuralında log(oran), taban 0,3
(`FocusDetailLogFloor`). `AnalysisVersion` 12.
Testler: bulanıklıkla monoton düşüş (gürültüsüz ve σ 3 gürültülü), %50 / %25 / %10 kontrastta ±%10, düz pencere null, çok
bulanık ince doku null değil düşük, kural sınırları (Düşük / Orta / Yüksek), düğün setinde sıralama eski ölçünün gerisinde değil.
