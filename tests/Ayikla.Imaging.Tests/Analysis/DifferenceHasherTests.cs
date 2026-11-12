using Ayikla.Core;
using Ayikla.Core.Analysis;
using Ayikla.Core.Imaging;
using Ayikla.Imaging.Analysis;
using Ayikla.Imaging.Preview;
using Ayikla.Imaging.Tests.Samples;
using OpenCvSharp;
using static Ayikla.Imaging.Tests.TestImages;

namespace Ayikla.Imaging.Tests.Analysis;

public class DifferenceHasherTests
{
    private readonly DifferenceHasher _hasher = new();

    private ulong Hash(Mat bgr)
    {
        using var gray = ToGray(bgr);
        return _hasher.ComputeDHash(gray);
    }

    private static async Task<Mat> RealFrame(string file)
    {
        var preview = await new LibRawPreviewExtractor(NullAppLog.Instance).ExtractAsync(SampleFiles.Path(file), CancellationToken.None);
        return FrameDecoder.Decode(preview, ExifOrientation.Normal, 1024);
    }

    [Fact]
    public void Identical_images_have_distance_zero_and_hash_is_deterministic()
    {
        using var texture = Texture(1024, 768);
        using var copy = texture.Clone();

        Assert.Equal(Hash(texture), Hash(copy));
    }

    [Fact]
    public void Uniform_image_hashes_to_zero()
    {
        using var flat = new Mat(100, 100, MatType.CV_8UC3, Scalar.All(90));

        Assert.Equal(0UL, Hash(flat));
    }

    [SampleFact]
    public async Task Slightly_cropped_or_scaled_copy_is_within_10()
    {
        foreach (var file in SampleFiles.RawFileNames)
        {
            using var frame = await RealFrame(file);
            var original = Hash(frame);

            var dx = frame.Width * 5 / 100 / 2;
            var dy = frame.Height * 5 / 100 / 2;
            using var cropped = new Mat(frame, new Rect(dx, dy, frame.Width - (2 * dx), frame.Height - (2 * dy))).Clone();
            using var scaled = new Mat();
            Cv2.Resize(frame, scaled, new Size(0, 0), 0.6, 0.6, InterpolationFlags.Area);

            Assert.True(DHash.Distance(original, Hash(cropped)) <= 10, $"{file}: kırpılmış {DHash.Distance(original, Hash(cropped))}");
            Assert.True(DHash.Distance(original, Hash(scaled)) <= 10, $"{file}: ölçeklenmiş {DHash.Distance(original, Hash(scaled))}");
        }
    }

    [SampleFact]
    public async Task Different_scenes_are_more_than_20_apart()
    {
        // pentax_k1.PEF ile .DNG aynı sahne: biri dışarıda bırakılır.
        var files = SampleFiles.RawFileNames.Where(f => f != "pentax_k1.DNG").ToList();
        var hashes = new Dictionary<string, ulong>();
        foreach (var file in files)
        {
            using var frame = await RealFrame(file);
            hashes[file] = Hash(frame);
        }

        for (var i = 0; i < files.Count; i++)
        {
            for (var j = i + 1; j < files.Count; j++)
            {
                var distance = DHash.Distance(hashes[files[i]], hashes[files[j]]);
                Assert.True(distance > 20, $"{files[i]} ↔ {files[j]}: {distance}");
            }
        }
    }
}
