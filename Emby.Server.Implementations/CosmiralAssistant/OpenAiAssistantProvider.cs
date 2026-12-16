using MediaBrowser.Controller.CosmiralAssistant;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Common.Net;

namespace Emby.Server.Implementations.CosmiralAssistant;

/// <summary>
/// ChatGPT, through the OpenAI Chat Completions REST API with function calling.
/// </summary>
internal sealed class OpenAiAssistantProvider : IAssistantProvider
{
    private const string Url = "https://api.openai.com/v1/chat/completions";

    private readonly IHttpClientFactory _httpClientFactory;

    /// <summary>
    /// Initializes a new instance of the <see cref="OpenAiAssistantProvider"/> class.
    /// </summary>
    /// <param name="httpClientFactory">The HTTP client factory.</param>
    public OpenAiAssistantProvider(IHttpClientFactory httpClientFactory)
    {
        _httpClientFactory = httpClientFactory;
    }

    /// <inheritdoc />
    public async Task<string> RunAsync(AssistantRequest request, CancellationToken cancellationToken)
    {
        var messages = new JsonArray(new JsonObject { ["role"] = "system", ["content"] = request.System });
        foreach (var turn in request.Turns)
        {
            messages.Add(new JsonObject { ["role"] = turn.FromUser ? "user" : "assistant", ["content"] = turn.Text });
        }

        var tools = new JsonArray(request.Tools.Select(t => (JsonNode)new JsonObject
        {
            ["type"] = "function",
            ["function"] = new JsonObject
            {
                ["name"] = t.Name,
                ["description"] = t.Description,
                ["parameters"] = JsonNode.Parse(t.Schema.GetRawText())
            }
        }).ToArray());

        for (var step = 0; ; step++)
        {
            var last = step >= AssistantRequest.MaxSteps;
            var body = new JsonObject
            {
                ["model"] = request.Model,
                ["messages"] = messages.DeepClone()
            };
            if (tools.Count > 0)
            {
                body["tools"] = tools.DeepClone();
                body["tool_choice"] = last ? "none" : "auto";
            }

            using var message = new HttpRequestMessage(HttpMethod.Post, Url) { Content = JsonContent.Create(body) };
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", request.ApiKey);
            using var response = await _httpClientFactory.CreateClient(NamedClient.Default).SendAsync(message, cancellationToken).ConfigureAwait(false);
            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new CosmiralAssistantException(ErrorCode(response.StatusCode), $"OpenAI {(int)response.StatusCode}: {json}");
            }

            var answer = JsonNode.Parse(json)?["choices"]?[0]?["message"];
            if (answer is null)
            {
                throw new CosmiralAssistantException("Refused", "ChatGPT gave no answer.");
            }

            var calls = answer["tool_calls"]?.AsArray();
            if (calls is null || calls.Count == 0 || last)
            {
                return answer["content"]?.GetValue<string>()?.Trim() ?? string.Empty;
            }

            messages.Add(answer.DeepClone());
            foreach (var call in calls)
            {
                var name = call?["function"]?["name"]?.GetValue<string>() ?? string.Empty;
                var rawArgs = call?["function"]?["arguments"]?.GetValue<string>();
                string result;
                try
                {
                    var args = JsonSerializer.Deserialize<JsonElement>(string.IsNullOrEmpty(rawArgs) ? "{}" : rawArgs);
                    result = await request.RunTool(name, args, cancellationToken).ConfigureAwait(false);
                }
                catch (JsonException)
                {
                    result = "{\"error\":\"The arguments were not valid JSON.\"}";
                }

                messages.Add(new JsonObject
                {
                    ["role"] = "tool",
                    ["tool_call_id"] = call?["id"]?.GetValue<string>(),
                    ["content"] = result
                });
            }
        }
    }

    private static string ErrorCode(HttpStatusCode status) => status switch
    {
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "Key",
        HttpStatusCode.NotFound => "Model",
        HttpStatusCode.TooManyRequests => "Limit",
        HttpStatusCode.ServiceUnavailable => "Busy",
        _ => "Provider"
    };
}
