using System.Net;
using System.Text;
using RbiDictate.Core.Cleanup;
using RbiDictate.Core.Settings;
using RbiDictate.Core.Setup;

namespace RbiDictate.Core.Tests;

public class SetupTests
{
    [Fact]
    public void ParsesNvidiaSmiAndPicksBiggestGpu()
    {
        var gpu = ModelProfile.ParseNvidiaSmi("NVIDIA GeForce RTX 3050 Laptop GPU, 4096\r\nNVIDIA GeForce RTX 5080 Laptop GPU, 16303\r\n");
        Assert.Equal(new GpuInfo("NVIDIA GeForce RTX 5080 Laptop GPU", 16303), gpu);
        Assert.Null(ModelProfile.ParseNvidiaSmi(""));
        Assert.Null(ModelProfile.ParseNvidiaSmi("NVIDIA-SMI has failed because it couldn't communicate with the NVIDIA driver."));
    }

    [Theory]
    [InlineData(16303, "Large")]
    [InlineData(12288, "Large")]
    [InlineData(8192, "Medium")]
    [InlineData(4096, "Light")]
    public void ProfileByVideoMemory(int vram, string expected) =>
        Assert.Equal(expected, ModelProfile.For(new GpuInfo("gpu", vram)).Name);

    [Fact]
    public void NoGpuGetsLightCpuProfile()
    {
        var profile = ModelProfile.For(null);
        Assert.Equal("Light", profile.Name);
        Assert.False(profile.UseGpu);
        Assert.Equal("ggml-small.en.bin", profile.WhisperModel);
    }

    private sealed class StreamHandler(string body) : HttpMessageHandler
    {
        public string? RequestBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            RequestBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/x-ndjson") };
        }
    }

    private sealed class ListProgress : IProgress<double>
    {
        public List<double> Values { get; } = [];
        public void Report(double value) => Values.Add(value);
    }

    [Fact]
    public async Task PullReportsCombinedLayerProgress()
    {
        var handler = new StreamHandler("""
            {"status":"pulling manifest"}
            {"status":"pulling a","digest":"sha256:a","total":300,"completed":0}
            {"status":"pulling a","digest":"sha256:a","total":300,"completed":300}
            {"status":"pulling b","digest":"sha256:b","total":100,"completed":50}
            {"status":"pulling b","digest":"sha256:b","total":100,"completed":100}
            {"status":"verifying sha256 digest"}
            {"status":"success"}
            """);
        using var ollama = new OllamaCleaner(handler);
        var progress = new ListProgress();

        await ollama.PullAsync(new CleanupSettings(), "qwen3:8b", progress);

        Assert.Contains("\"model\":\"qwen3:8b\"", handler.RequestBody);
        Assert.Equal([0, 1, 350 / 400.0, 1, 1], progress.Values);
    }

    [Fact]
    public async Task PullSurfacesErrors()
    {
        using var ollama = new OllamaCleaner(new StreamHandler("""{"error":"pull model manifest: file does not exist"}"""));
        var ex = await Assert.ThrowsAsync<OllamaException>(() => ollama.PullAsync(new CleanupSettings(), "nope:1b", null));
        Assert.Contains("file does not exist", ex.Message);

        using var cut = new OllamaCleaner(new StreamHandler("""{"status":"pulling a","digest":"a","total":10,"completed":5}"""));
        await Assert.ThrowsAsync<OllamaException>(() => cut.PullAsync(new CleanupSettings(), "x", null));
    }

    [Fact]
    public void NewUserStartsFromCompanyDefaults()
    {
        var dir = Path.Combine(Path.GetTempPath(), "rbi-dictate-tests-" + Guid.NewGuid());
        Directory.CreateDirectory(dir);
        try
        {
            var company = Path.Combine(dir, "company-defaults.json");
            File.WriteAllText(company, """
                {
                  "dictionary": ["Reality Bytes", "AtlasPSA", "Warp RMM"],
                  "snippets": { "support line": "Call us at 555-0100" },
                  "appStyles": { "Outlook.exe": "Formal" }
                }
                """);
            var settings = new SettingsStore(Path.Combine(dir, "user", "settings.json"), company).Load();

            Assert.Contains("Warp RMM", settings.Dictionary);
            Assert.Equal("Call us at 555-0100", settings.Snippets["support line"]);
            Assert.Equal(DictationStyle.Formal, settings.StyleFor("OUTLOOK"));
            Assert.False(settings.AutoSetupDone);           // models still picked for this PC's hardware
            Assert.Equal(AppSettings.CurrentVersion, settings.SettingsVersion);

            // Without a company file, built-in defaults are used.
            var plain = new SettingsStore(Path.Combine(dir, "other", "settings.json"), Path.Combine(dir, "missing.json")).Load();
            Assert.Equal(["Reality Bytes"], plain.Dictionary);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void ExistingInstallsKeepTheirModels()
    {
        var dir = Path.Combine(Path.GetTempPath(), "rbi-dictate-tests-" + Guid.NewGuid());
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "settings.json");
            File.WriteAllText(path, """{ "settingsVersion": 2, "cleanup": { "model": "qwen3:14b" } }""");
            var settings = new SettingsStore(path).Load();
            Assert.True(settings.AutoSetupDone);
            Assert.Equal("qwen3:14b", settings.Cleanup.Model);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void ShippedCompanyDefaultsFileIsValid()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "installer", "company-defaults.json")))
        {
            dir = dir.Parent;
        }
        Assert.NotNull(dir);

        var temp = Path.Combine(Path.GetTempPath(), "rbi-dictate-tests-" + Guid.NewGuid(), "settings.json");
        try
        {
            var settings = new SettingsStore(temp, Path.Combine(dir!.FullName, "installer", "company-defaults.json")).Load();
            Assert.Contains("Reality Bytes", settings.Dictionary);
            Assert.Equal(DictationStyle.Formal, settings.StyleFor("outlook"));
            Assert.False(settings.AutoSetupDone);
            Assert.True(settings.Cleanup.Enabled);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(temp)!, recursive: true);
        }
    }
}
