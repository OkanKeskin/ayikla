# Yerel yüz / göz modelleri (Aşama 26)

CLAUDE.md Kural 1 istisnası (kullanıcı onayı 2026-11-27): yalnız bu iki dosya, yerel ve çevrimdışı, OpenCV DNN ile
çalışır. Fotoğraflar bilgisayardan çıkmaz. Dosyalar yoksa uygulama kural tabanlı yüz / göz bulmayla çalışır.
`NoTrainedModelsTests` başka model dosyasına izin vermez ve SHA-256'yı denetler.

| Dosya | Ne yapar | Kaynak | Lisans | SHA-256 |
|---|---|---|---|---|
| `face_detection_yunet_2023mar.onnx` (227 KB) | Yüz kutusu + 5 nokta (gözler, burun, ağız köşeleri) | https://github.com/opencv/opencv_zoo/tree/main/models/face_detection_yunet | MIT (`LICENSE-YuNet.txt`, telif Shiqi Yu) | `8f2383e4dd3cfbb4553ea8718107fc0423210dc964f9f4280604804ed2552fa4` |
| `face_landmarks_v2.onnx` (4,7 MB) | Google MediaPipe Face Mesh V2: 478 yüz noktası (göz kapakları dahil) | https://huggingface.co/fernandotonon/QtMeshEditor-facemesh-onnx (MediaPipe Face Landmarker'ın ONNX dönüşümü; dosya adı `face_landmarks.onnx`) | Apache-2.0 (`LICENSE-Apache-2.0.txt`, `NOTICE-MediaPipe.txt`) | `d16e5a55e6a480284d468ee32469692464049518c311662ab3956681de31e3e9` |

Denenip elenenler (düğün setinde, elle işaretli 29 yüz):
- OpenVINO `open-closed-eye-0001` (göz açık / kapalı sınıflandırıcı): kızılötesi sürücü görüntüleriyle eğitilmiş; renkli
  fotoğrafta açık gözlerin hepsine "kapalı" dedi.
- MediaPipe Face Mesh v1 (Qualcomm dönüşümü): göz kapağı noktaları kapalı gözde de açık göz şeklinde kaldı.
- MediaPipe blendshape `eyeBlink`: göz açıklık oranından (EAR) daha az ayırt edici.
