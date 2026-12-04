using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using Jellyfin.Api.Models.StartupDtos;
using Jellyfin.Extensions.Json;
using Xunit;

namespace Jellyfin.Server.Integration.Tests.Controllers
{
    /// <summary>
    /// A new server whose startup wizard saves the administrator straight away, without asking for the first user
    /// before (the Cosmic wizard does so). It used to answer 404 and the wizard could not go on.
    /// </summary>
    public sealed class StartupUserFirstSaveTests : IClassFixture<JellyfinApplicationFactory>
    {
        private readonly JellyfinApplicationFactory _factory;
        private readonly JsonSerializerOptions _jsonOptions = JsonDefaults.Options;

        public StartupUserFirstSaveTests(JellyfinApplicationFactory factory)
        {
            _factory = factory;
        }

        [Fact]
        public async Task User_SaveWithoutAskingFirst_Success()
        {
            var client = _factory.CreateClient();

            var user = new StartupUserDto()
            {
                Name = "Admin",
                Password = "NewPassword"
            };

            using var postResponse = await client.PostAsJsonAsync("/Startup/User", user, _jsonOptions, TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.NoContent, postResponse.StatusCode);

            using var getResponse = await client.GetAsync("/Startup/User", TestContext.Current.CancellationToken);
            var saved = await getResponse.Content.ReadFromJsonAsync<StartupUserDto>(_jsonOptions, TestContext.Current.CancellationToken);
            Assert.NotNull(saved);
            Assert.Equal("Admin", saved.Name);
        }
    }
}
