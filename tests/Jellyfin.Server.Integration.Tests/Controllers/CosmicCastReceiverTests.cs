using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using Jellyfin.Extensions.Json;
using MediaBrowser.Model.Configuration;
using Xunit;

namespace Jellyfin.Server.Integration.Tests.Controllers
{
    /// <summary>
    /// A new server casts to the Cosmic receiver (cast.dreamcloudmedia.com) and not to Jellyfin's: it is the first
    /// receiver and the one of the first user.
    /// </summary>
    public sealed class CosmicCastReceiverTests : IClassFixture<JellyfinApplicationFactory>
    {
        private const string CosmicReceiverId = "E0557E19";

        private readonly JellyfinApplicationFactory _factory;
        private readonly JsonSerializerOptions _jsonOptions = JsonDefaults.Options;

        public CosmicCastReceiverTests(JellyfinApplicationFactory factory)
        {
            _factory = factory;
        }

        [Fact]
        public async Task NewServer_CastsToCosmicReceiver()
        {
            var client = _factory.CreateClient();
            client.DefaultRequestHeaders.AddAuthHeader(await AuthHelper.CompleteStartupAsync(client));

            var configuration = await client.GetFromJsonAsync<ServerConfiguration>("System/Configuration", _jsonOptions, TestContext.Current.CancellationToken);
            Assert.NotNull(configuration);
            Assert.Equal(CosmicReceiverId, configuration.CastReceiverApplications[0].Id);
            Assert.Contains(configuration.CastReceiverApplications, c => c.Id == "F007D354");

            var user = await AuthHelper.GetUserDtoAsync(client);
            Assert.Equal(CosmicReceiverId, user.Configuration?.CastReceiverId);
        }
    }
}
