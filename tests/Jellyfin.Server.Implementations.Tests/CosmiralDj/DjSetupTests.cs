using System;
using System.IO;
using Emby.Server.Implementations.CosmiralDj;
using MediaBrowser.Model.CosmiralAssistant;
using MediaBrowser.Model.CosmiralDj;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.CosmiralDj;

public class DjSetupTests
{
    private static readonly Guid _user = Guid.NewGuid();

    private static CosmiralDjOptions Saved() => new() { EnabledUserIds = [_user], SongsPerTalk = 4 };

    [Fact]
    public void Suggest_OllamaWithAGoodModelWrites()
    {
        var found = new CosmiralDjSetup { OllamaUrl = "http://172.17.0.1:11434", OllamaModels = ["llama3.1:8b", "qwen3:4b"], GeminiReady = true };
        var suggested = DjSetup.Suggest(Saved(), found, false);

        Assert.Equal("http://172.17.0.1:11434", suggested.LlmUrl);
        Assert.Equal("qwen3:4b", suggested.LlmModel);
        Assert.Equal([_user], suggested.EnabledUserIds);
        Assert.Equal(4, suggested.SongsPerTalk);
    }

    [Fact]
    public void Suggest_TheSavedModelStays()
    {
        var saved = Saved();
        saved.LlmModel = "llama3.1:8b";
        var found = new CosmiralDjSetup { OllamaUrl = "http://127.0.0.1:11434", OllamaModels = ["llama3.1:8b", "qwen3:1.7b"] };

        Assert.Equal("llama3.1:8b", DjSetup.Suggest(saved, found, false).LlmModel);
    }

    [Fact]
    public void Suggest_GeminiWhenOllamaHasNoModel()
    {
        var found = new CosmiralDjSetup { OllamaUrl = "http://127.0.0.1:11434", ModelToDownload = "qwen3:1.7b", GeminiReady = true };
        var suggested = DjSetup.Suggest(Saved(), found, false);

        Assert.Equal("gemini", suggested.LlmUrl);
        Assert.Equal(CosmiralAssistantOptions.DefaultGeminiModel, suggested.LlmModel);
    }

    [Fact]
    public void Suggest_OllamaToDownloadWithoutGemini()
    {
        var found = new CosmiralDjSetup { OllamaUrl = "http://127.0.0.1:11434", ModelToDownload = "qwen3:1.7b" };
        var suggested = DjSetup.Suggest(Saved(), found, false);

        Assert.Equal("http://127.0.0.1:11434", suggested.LlmUrl);
        Assert.Equal("qwen3:1.7b", suggested.LlmModel);
    }

    [Fact]
    public void Suggest_NothingWritesThenFixedSentences()
    {
        Assert.Equal(string.Empty, DjSetup.Suggest(Saved(), new CosmiralDjSetup(), false).LlmUrl);
    }

    [Fact]
    public void Suggest_ANaturalVoiceThatAnswersStays()
    {
        var saved = Saved();
        saved.VoiceUrl = "https://voz.example/secreta";
        saved.VoiceName = "mx_mujer";
        var found = new CosmiralDjSetup { VoiceUrl = "http://127.0.0.1:8880", Voices = ["ef_dora"] };

        var kept = DjSetup.Suggest(saved, found, true);
        Assert.Equal("https://voz.example/secreta", kept.VoiceUrl);
        Assert.Equal("mx_mujer", kept.VoiceName);

        // When it does not answer, the one found takes its place, with a Spanish speaker
        var replaced = DjSetup.Suggest(saved, found, false);
        Assert.Equal("http://127.0.0.1:8880", replaced.VoiceUrl);
        Assert.Equal("ef_dora", replaced.VoiceName);

        // And when there is none, it is taken out (each talk would wait for it)
        Assert.Equal(string.Empty, DjSetup.Suggest(saved, new CosmiralDjSetup(), false).VoiceUrl);
    }

    [Fact]
    public void Suggest_TheBundledPiperWhenThereIsNoOther()
    {
        var saved = Saved();
        saved.FallbackUrl = "http://127.0.0.1:5051";

        Assert.Equal(string.Empty, DjSetup.Suggest(saved, new CosmiralDjSetup { PiperBundled = true }, false).FallbackUrl);
        Assert.Equal("http://piper:5051", DjSetup.Suggest(saved, new CosmiralDjSetup { PiperBundled = true, PiperUrl = "http://piper:5051" }, false).FallbackUrl);
    }

    [Fact]
    public void BestModel_GoodOnesFirst()
    {
        Assert.Equal("qwen3:1.7b", DjSetup.BestModel(["gemma3:4b", "qwen3:1.7b"]));
        Assert.Equal("qwen3:14b", DjSetup.BestModel(["nomic-embed-text", "qwen3:14b"]));
        Assert.Null(DjSetup.BestModel(["nomic-embed-text"]));
    }

    [Fact]
    public void BundledVoice_TheOneAskedForElseTheOneThatComes()
    {
        var dir = Path.Combine(Path.GetTempPath(), "cosmiral-voces-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            Assert.Null(DjVoice.BundledVoice(dir, "es_MX-claude-high"));
            File.WriteAllText(Path.Combine(dir, "es_MX-claude-high.onnx"), string.Empty);
            File.WriteAllText(Path.Combine(dir, "es_ES-davefx-medium.onnx"), string.Empty);

            Assert.EndsWith("es_ES-davefx-medium.onnx", DjVoice.BundledVoice(dir, "es_ES-davefx-medium"), StringComparison.Ordinal);
            Assert.EndsWith("es_MX-claude-high.onnx", DjVoice.BundledVoice(dir, "no-existe"), StringComparison.Ordinal);
            Assert.EndsWith("es_MX-claude-high.onnx", DjVoice.BundledVoice(dir, "../../etc/passwd"), StringComparison.Ordinal);
            Assert.Null(DjVoice.BundledVoice(Path.Combine(dir, "nada"), "es_MX-claude-high"));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async System.Threading.Tasks.Task BundledPiper_ReadsAWav()
    {
        // Only where Piper is (COSMIRAL_PIPER_DIR, or a package): it reads a talk into a WAV file and deletes it
        if (DjVoice.BundledPiper() is not { } piper)
        {
            return;
        }

        var speech = await DjVoice.BundledAsync(piper, new CosmiralDjOptions(), "Hola, soy tu DJ.\nAhora suena algo que te va a gustar.", TestContext.Current.CancellationToken);
        Assert.Equal(DjVoice.Fallback, speech.Voice);
        Assert.True(speech.Audio.Length > 10_000);
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(speech.Audio, 0, 4));
    }
}
