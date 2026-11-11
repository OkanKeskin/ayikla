namespace Ayikla.Imaging.Tests.Samples;

public class SampleFilesTests
{
    [SampleFact]
    public void All_samples_present()
    {
        Assert.All(SampleFiles.RawFileNames, name => Assert.True(File.Exists(SampleFiles.Path(name)), name));
    }
}
