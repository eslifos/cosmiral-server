using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Emby.Server.Implementations.CosmiralDj;
using MediaBrowser.Model.CosmiralDj;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.CosmiralDj;

public class DjVoiceTests
{
    private static CosmiralDjOptions Options() => new() { VoiceUrl = "http://voz.test" };

    [Fact]
    public async Task Natural_AnAnswerLostOnTheWayIsAskedAgain()
    {
        var handler = new Voice(HttpStatusCode.BadGateway, HttpStatusCode.OK);
        using var voice = new DjVoice(new Factory(handler));

        var speech = await voice.SpeakAsync(Options(), "Hola", TestContext.Current.CancellationToken);

        Assert.Equal(DjVoice.Natural, speech.Voice);
        Assert.Equal(2, handler.Posts);
    }

    [Fact]
    public async Task Natural_ARefusedTalkIsNotAskedAgain()
    {
        var handler = new Voice(HttpStatusCode.BadRequest, HttpStatusCode.OK);
        using var voice = new DjVoice(new Factory(handler));

        await Assert.ThrowsAsync<HttpRequestException>(() => voice.NaturalAsync(Options(), "Hola", TestContext.Current.CancellationToken));
        Assert.Equal(1, handler.Posts);
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, true)]
    [InlineData(HttpStatusCode.NotFound, false)]
    public void Retry_OnlyFailuresOfTheServer(HttpStatusCode status, bool retry)
    {
        Assert.Equal(retry, DjVoice.Retry(new HttpRequestException("x", null, status)));
        Assert.True(DjVoice.Retry(new TaskCanceledException()));
        Assert.False(DjVoice.Retry(new InvalidOperationException()));
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, false);
    }

    private sealed class Voice(params HttpStatusCode[] answers) : HttpMessageHandler
    {
        private readonly Queue<HttpStatusCode> _answers = new(answers);

        public int Posts { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Get)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
            }

            Posts++;
            var answer = new HttpResponseMessage(_answers.Dequeue()) { Content = new ByteArrayContent([1, 2, 3]) };
            return Task.FromResult(answer);
        }
    }
}
