using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Ayikla.Core.Analysis;
using OpenCvSharp;
using OpenCvSharp.Dnn;

namespace Ayikla.Imaging.Analysis;

/// <summary>
/// Yerel yüz / göz modelleri (Aşama 26, CLAUDE.md Kural 1 istisnası, kullanıcı onayı 2026-11-27): YuNet yüz bulucu ve
/// MediaPipe Face Mesh V2. Yalnız <c>models/</c> altındaki iki dosya, OpenCV DNN ile, çevrimdışı çalışır; fotoğraflar
/// bilgisayardan çıkmaz. Kural tabanlı bulucu bu ışıklarda (sıcak, ten rengi fon) düğün setindeki 29 işaretli yüzden 9'unu
/// buluyordu; YuNet 24'ünü. Göz açıklığı göz kapağı noktalarından ölçülür (göz açıklık oranı, EAR); sonuç yine "olası"dır.
/// OpenCV DNN nesneleri iş parçacığı güvenli olmadığından kopyalar sınırlı bir havuzdan kiralanır (en çok analiz işçisi
/// sayısı kadar; her kopya ~37 MB). Uygulama kapanırken bırakılır. Modeller dosya yolundan
/// değil baytlarından yüklenir: OpenCV'nin YuNet yükleyicisi yolu ANSI açıyor, Türkçe karakterli klasörde ("ayıkla",
/// "Gökhan") yüklenemiyordu; YuNet çıktısı OpenCV'nin face_detect.cpp çözümlemesiyle birebir çözülür.
/// </summary>
public sealed class LocalFaceModels : IDisposable
{
    public const string DetectorFile = "face_detection_yunet_2023mar.onnx";
    public const string MeshFile = "face_landmarks_v2.onnx";

    /// <summary>
    /// İzin verilen model dosyalarının SHA-256'sı (Kural 1 istisnası; kaynak ve lisans: models/README.md). Yüklerken
    /// denetlenir: aynı adla başka bir model konursa yüklenmez, kural tabanlı analiz kullanılır (Aşama 27).
    /// </summary>
    public const string DetectorSha256 = "8f2383e4dd3cfbb4553ea8718107fc0423210dc964f9f4280604804ed2552fa4";

    public const string MeshSha256 = "d16e5a55e6a480284d468ee32469692464049518c311662ab3956681de31e3e9";

    /// <summary>YuNet güven eşiği: düğün setinde gerçek yüzler 0,92–0,95.</summary>
    public const float MinScore = 0.7f;

    /// <summary>YuNet'in en büyük girdi kenarı (analiz karesi 1024); daha büyük kare küçültülür.</summary>
    public const int DetectorSize = 768;

    /// <summary>YuNet örnekleme adımları ve girdi kenarının bölünmesi gereken değer (face_detect.cpp).</summary>
    private static readonly int[] Strides = [8, 16, 32];

    private const int Divisor = 32;

    private const float NmsThreshold = 0.3f;

    private static readonly string[] DetectorOutputs =
        ["cls_8", "cls_16", "cls_32", "obj_8", "obj_16", "obj_32", "bbox_8", "bbox_16", "bbox_32", "kps_8", "kps_16", "kps_32"];

    /// <summary>Face Mesh girdi boyu (256×256 RGB, 0–1, NHWC).</summary>
    public const int MeshSize = 256;

    /// <summary>Mesh kırpıntısı yüz kutusunun bu katı (MediaPipe yüzün çevresinde pay ister).</summary>
    public const double MeshMargin = 1.5;

    /// <summary>
    /// Ölçülen karede bundan dar yüzde göz kapağı noktaları güvenilmez: göz ölçülmez. Analiz karesinde (1024) 32 px: düğün
    /// setinde 48 px iki küçük açık göz yüzünü dışarıda bırakıyordu, ayrım bozulmadı.
    /// </summary>
    public const int MinMeshFaceWidth = 32;

    /// <summary>
    /// Göz açıklık oranı → açıklık (0–1): (EAR − 0,15) / 0,20. Düğün setinde kapalı / kısık göz EAR 0,15–0,21, açık 0,24–0,34;
    /// Orta'nın tekil eşiği (açıklık 0,20) EAR 0,19'a, Yüksek'inki (0,25) 0,20'ye düşer.
    /// </summary>
    public static double Openness(double eyeAspectRatio) => Math.Clamp((eyeAspectRatio - 0.15) / 0.20, 0, 1);

    public static string DefaultDirectory => Path.Combine(AppContext.BaseDirectory, "models");

    private readonly byte[] _detectorModel;
    private readonly byte[] _meshModel;
    private readonly ConcurrentBag<Workers> _idle = [];
    private readonly ConcurrentQueue<Workers> _all = new();
    private readonly SemaphoreSlim _slots;
    private int _created;

    /// <summary>Oluşturulmuş model kopyası sayısı (her biri ~37 MB; testler için).</summary>
    internal int CreatedWorkers => Volatile.Read(ref _created);

    /// <summary>Aynı anda en çok bu kadar model kopyası.</summary>
    public int MaxWorkers { get; }

    private LocalFaceModels(byte[] detector, byte[] mesh, int maxWorkers)
    {
        _detectorModel = detector;
        _meshModel = mesh;
        MaxWorkers = maxWorkers;
        _slots = new SemaphoreSlim(maxWorkers, maxWorkers);
    }

    /// <summary>Boştaki kopyayı kiralar (yoksa ve sınır izin veriyorsa oluşturur), işi yapar, geri koyar.</summary>
    private T Use<T>(Func<Workers, T> work)
    {
        _slots.Wait();
        try
        {
            if (!_idle.TryTake(out var workers))
            {
                workers = new Workers(_detectorModel, _meshModel);
                Interlocked.Increment(ref _created);
                _all.Enqueue(workers);
            }

            try
            {
                return work(workers);
            }
            finally
            {
                _idle.Add(workers);
            }
        }
        finally
        {
            _slots.Release();
        }
    }

    /// <summary>İki model dosyası da varsa ve OpenCV yükleyebiliyorsa modeller; yoksa null (kural tabanlı çalışılır).</summary>
    /// <param name="maxWorkers">Aynı anda en çok model kopyası; varsayılan analiz işçisi sayısı (çekirdek − 1).</param>
    public static LocalFaceModels? TryLoad(string directory, int? maxWorkers = null) => Load(directory, maxWorkers).Models;

    /// <summary>
    /// Modeller ya da neden yüklenemedikleri (günlük için, Aşama 27): dosya yok, SHA-256 uyuşmuyor, okunamadı ya da OpenCV
    /// yükleyemedi. Hiçbirinde uygulama kural tabanlı analizle sürer.
    /// </summary>
    public static (LocalFaceModels? Models, string? Problem) Load(string directory, int? maxWorkers = null)
    {
        if (!File.Exists(Path.Combine(directory, DetectorFile)) || !File.Exists(Path.Combine(directory, MeshFile)))
        {
            return (null, $"Yerel yüz / göz modelleri bulunamadı ({directory}).");
        }

        LocalFaceModels models;
        try
        {
            var detector = File.ReadAllBytes(Path.Combine(directory, DetectorFile));
            var mesh = File.ReadAllBytes(Path.Combine(directory, MeshFile));
            if (Sha256(detector) != DetectorSha256 || Sha256(mesh) != MeshSha256)
            {
                return (null, $"Yerel yüz / göz model dosyaları listelenenlerle aynı değil (SHA-256 uyuşmuyor, {directory}); kullanılmıyor.");
            }

            models = new LocalFaceModels(detector, mesh, Math.Max(1, maxWorkers ?? (Environment.ProcessorCount - 1)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (null, $"Yerel yüz / göz modelleri okunamadı: {ex.Message}");
        }

        try
        {
            _ = models.Use(_ => 0); // bozuk dosya şimdi anlaşılsın, analiz sırasında değil
            return (models, null);
        }
        catch (Exception ex) when (ex is OpenCVException or OpenCvSharpException or InvalidOperationException)
        {
            models.Dispose();
            return (null, $"Yerel yüz / göz modelleri yüklenemedi: {ex.Message}");
        }
    }

    private static string Sha256(byte[] bytes) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();

    /// <summary>
    /// Karedeki yüzler (koordinatlar <paramref name="bgr"/> pikselinde). Göz kutuları YuNet'in göz noktalarında ortalıdır;
    /// <see cref="FaceCandidate.ByModel"/> işaretlidir.
    /// </summary>
    public IReadOnlyList<FaceCandidate> Detect(Mat bgr)
    {
        ArgumentNullException.ThrowIfNull(bgr);
        var scale = Math.Min(1.0, DetectorSize / (double)Math.Max(bgr.Width, bgr.Height));
        using var resized = scale < 1 ? bgr.Resize(new Size(), scale, scale, InterpolationFlags.Area) : bgr.Clone();
        var padW = (((resized.Width - 1) / Divisor) + 1) * Divisor;
        var padH = (((resized.Height - 1) / Divisor) + 1) * Divisor;
        using var padded = new Mat();
        Cv2.CopyMakeBorder(resized, padded, 0, padH - resized.Height, 0, padW - resized.Width, BorderTypes.Constant, Scalar.All(0));

        var raw = Use(w => w.DetectRaw(padded, padW, padH));
        var frame = new Rect(0, 0, bgr.Width, bgr.Height);
        var result = new List<FaceCandidate>(raw.Count);
        foreach (var f in raw)
        {
            float F(int column) => (float)(f[column] / scale); // küçültülmüş kareden asıl kareye
            var bounds = new Rect((int)Math.Round(F(0)), (int)Math.Round(F(1)), (int)Math.Round(F(2)), (int)Math.Round(F(3))) & frame;
            if (bounds.Width < 4 || bounds.Height < 4)
            {
                continue;
            }

            // YuNet: 4–5 kişinin sağ gözü (görüntüde çoğunlukla solda), 6–7 sol gözü. Görüntüdeki sıraya göre ayrılır.
            var (a, b) = (new Point2d(F(4), F(5)), new Point2d(F(6), F(7)));
            var (left, right) = a.X <= b.X ? (a, b) : (b, a);
            var side = Math.Max(2, (int)Math.Round(0.4 * left.DistanceTo(right)));
            Rect Eye(Point2d p) => new((int)Math.Round(p.X - (side / 2.0)), (int)Math.Round(p.Y - (side / 2.0)), side, side);
            result.Add(new FaceCandidate(bounds, Eye(left), Eye(right), f[14], ByModel: true));
        }

        return result;
    }

    /// <summary>
    /// Model yüzünün göz açıklığı: göz çizgisine hizalı 256×256 kırpıntıda Face Mesh V2 göz kapağı noktalarından EAR (her göz
    /// için (|p2−p6| + |p3−p5|) / 2|p1−p4|). <paramref name="face"/> <paramref name="bgr"/> pikselindedir (analiz karesi).
    /// Yüz çok küçükse ya da mesh yüz görmüyorsa null.
    /// </summary>
    public EyeResult? Eyes(Mat bgr, FaceCandidate face)
    {
        ArgumentNullException.ThrowIfNull(bgr);
        ArgumentNullException.ThrowIfNull(face);
        if (face.Bounds.Width < MinMeshFaceWidth)
        {
            return null;
        }

        Point2d Center(Rect r) => new(r.X + (r.Width / 2.0), r.Y + (r.Height / 2.0));
        var (left, right) = (Center(face.LeftEye), Center(face.RightEye));
        var angle = Math.Atan2(right.Y - left.Y, right.X - left.X) * 180 / Math.PI;
        var center = Center(face.Bounds);
        var size = Math.Max(face.Bounds.Width, face.Bounds.Height) * MeshMargin;

        using var rotation = Cv2.GetRotationMatrix2D(new Point2f((float)center.X, (float)center.Y), angle, MeshSize / size);
        rotation.Set(0, 2, rotation.At<double>(0, 2) - center.X + (MeshSize / 2.0));
        rotation.Set(1, 2, rotation.At<double>(1, 2) - center.Y + (MeshSize / 2.0));
        using var crop = new Mat();
        Cv2.WarpAffine(bgr, crop, rotation, new Size(MeshSize, MeshSize), InterpolationFlags.Linear, BorderTypes.Constant);

        var points = Use(w => w.Landmarks(crop));
        if (points is null)
        {
            return null;
        }

        double Distance(int i, int j) => Math.Sqrt(Math.Pow(points[i].X - points[j].X, 2) + Math.Pow(points[i].Y - points[j].Y, 2));
        double Ratio(int p1, int p2, int p3, int p4, int p5, int p6) =>
            (Distance(p2, p6) + Distance(p3, p5)) / Math.Max(1e-6, 2 * Distance(p1, p4));

        // Görüntüde soldaki göz: kişinin sağ gözü (33–133), sağdaki: sol gözü (362–263).
        double[] ratios = [Ratio(33, 160, 158, 133, 153, 144), Ratio(362, 385, 387, 263, 373, 380)];
        var measures = ratios.Select(r => new EyeMeasure(0, r, false, 0, Openness(r))).ToList();
        return new EyeResult(Openness(ratios.Average()), measures);
    }

    public void Dispose()
    {
        while (_all.TryDequeue(out var workers))
        {
            workers.Dispose();
        }

        _slots.Dispose();
    }

    private sealed class Workers : IDisposable
    {
        private const int Landmarks478 = 478;

        private readonly Net _detector;
        private readonly Net _mesh;

        public Workers(byte[] detector, byte[] mesh)
        {
            _detector = CvDnn.ReadNetFromOnnx(detector) ?? throw new InvalidOperationException("YuNet yüklenemedi.");
            _mesh = CvDnn.ReadNetFromOnnx(mesh) ?? throw new InvalidOperationException("Face Mesh yüklenemedi.");
        }

        /// <summary>
        /// YuNet ham sonuçları (face_detect.cpp postProcess): her satır x, y, w, h, 5 nokta (x, y), skor; NMS sonrası.
        /// <paramref name="padded"/> kenarları 32'nin katı.
        /// </summary>
        public List<float[]> DetectRaw(Mat padded, int padW, int padH)
        {
            using var blob = CvDnn.BlobFromImage(padded); // ölçek 1, ortalama yok, BGR (OpenCV ile aynı)
            _detector.SetInput(blob);
            var outputs = DetectorOutputs.Select(_ => new Mat()).ToArray();
            try
            {
                _detector.Forward(outputs, DetectorOutputs);
                var faces = new List<float[]>();
                for (var i = 0; i < Strides.Length; i++)
                {
                    var stride = Strides[i];
                    var (cols, rows) = (padW / stride, padH / stride);
                    var cls = Values(outputs[i]);
                    var obj = Values(outputs[i + 3]);
                    var bbox = Values(outputs[i + 6]);
                    var kps = Values(outputs[i + 9]);
                    for (var r = 0; r < rows; r++)
                    {
                        for (var c = 0; c < cols; c++)
                        {
                            var idx = (r * cols) + c;
                            var score = MathF.Sqrt(Math.Clamp(cls[idx], 0f, 1f) * Math.Clamp(obj[idx], 0f, 1f));
                            if (score < MinScore)
                            {
                                continue;
                            }

                            var cx = (c + bbox[(idx * 4) + 0]) * stride;
                            var cy = (r + bbox[(idx * 4) + 1]) * stride;
                            var w = MathF.Exp(bbox[(idx * 4) + 2]) * stride;
                            var h = MathF.Exp(bbox[(idx * 4) + 3]) * stride;
                            var face = new float[15];
                            (face[0], face[1], face[2], face[3]) = (cx - (w / 2), cy - (h / 2), w, h);
                            for (var n = 0; n < 5; n++)
                            {
                                face[4 + (2 * n)] = (kps[(idx * 10) + (2 * n)] + c) * stride;
                                face[4 + (2 * n) + 1] = (kps[(idx * 10) + (2 * n) + 1] + r) * stride;
                            }

                            face[14] = score;
                            faces.Add(face);
                        }
                    }
                }

                if (faces.Count <= 1)
                {
                    return faces;
                }

                var boxes = faces.Select(f => new Rect((int)f[0], (int)f[1], (int)f[2], (int)f[3])).ToArray();
                CvDnn.NMSBoxes(boxes, faces.Select(f => f[14]).ToArray(), MinScore, NmsThreshold, out var keep);
                return keep.Select(k => faces[k]).ToList();
            }
            finally
            {
                foreach (var output in outputs)
                {
                    output.Dispose();
                }
            }
        }

        private static float[] Values(Mat mat)
        {
            var values = new float[mat.Total()];
            Marshal.Copy(mat.Data, values, 0, values.Length);
            return values;
        }

        /// <summary>478 nokta (kırpıntı pikselinde); mesh yüz görmüyorsa (varlık logiti ≤ 0) null.</summary>
        public Point2d[]? Landmarks(Mat crop)
        {
            using var rgb = new Mat();
            Cv2.CvtColor(crop, rgb, ColorConversionCodes.BGR2RGB);
            using var scaled = new Mat();
            rgb.ConvertTo(scaled, MatType.CV_32FC3, 1 / 255.0);
            using var input = new Mat([1, MeshSize, MeshSize, 3], MatType.CV_32F);
            var pixels = new float[MeshSize * MeshSize * 3];
            Marshal.Copy(scaled.Data, pixels, 0, pixels.Length); // sürekli bellek: Cv2 çıktıları sıkışık
            Marshal.Copy(pixels, 0, input.Data, pixels.Length);

            _mesh.SetInput(input);
            var names = (_mesh.GetUnconnectedOutLayersNames() ?? []).OfType<string>().ToArray();
            var outputs = names.Select(_ => new Mat()).ToArray();
            try
            {
                _mesh.Forward(outputs, names);
                var landmarks = outputs.FirstOrDefault(o => o.Total() == Landmarks478 * 3);
                // Varlık logiti adıyla (Identity_1); öbür tek değerli çıktı (Identity_2) başka bir skor (Aşama 26 incelemesi).
                var presenceIndex = Array.IndexOf(names, "Identity_1");
                var presence = presenceIndex >= 0 ? outputs[presenceIndex] : outputs.FirstOrDefault(o => o.Total() == 1);
                if (landmarks is null || (presence is not null && presence.At<float>(0) <= 0))
                {
                    return null;
                }

                var values = new float[Landmarks478 * 3];
                Marshal.Copy(landmarks.Data, values, 0, values.Length);
                return Enumerable.Range(0, Landmarks478).Select(i => new Point2d(values[3 * i], values[(3 * i) + 1])).ToArray();
            }
            finally
            {
                foreach (var output in outputs)
                {
                    output.Dispose();
                }
            }
        }

        public void Dispose()
        {
            _detector.Dispose();
            _mesh.Dispose();
        }
    }
}
