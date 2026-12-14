using MediaBrowser.Controller.CosmiralAssistant;
using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Common.Net;

namespace Emby.Server.Implementations.CosmiralAssistant;

/// <summary>
/// Gemini, through the Google AI Studio REST API (generateContent with function calling).
/// </summary>
internal sealed class GeminiAssistantProvider : IAssistantProvider
{
    private readonly IHttpClientFactory _httpClientFactory;

    /// <summary>
    /// Initializes a new instance of the <see cref="GeminiAssistantProvider"/> class.
    /// </summary>
    /// <param name="httpClientFactory">The HTTP client factory.</param>
    public GeminiAssistantProvider(IHttpClientFactory httpClientFactory)
    {
        _httpClientFactory = httpClientFactory;
    }

    /// <inheritdoc />
    public async Task<string> RunAsync(AssistantRequest request, CancellationToken cancellationToken)
    {
        var contents = new JsonArray();
        foreach (var turn in request.Turns)
        {
            contents.Add(new JsonObject
            {
                ["role"] = turn.FromUser ? "user" : "model",
                ["parts"] = new JsonArray(new JsonObject { ["text"] = turn.Text })
            });
        }

        var declarations = new JsonArray(request.Tools.Select(t => (JsonNode)new JsonObject
        {
            ["name"] = t.Name,
            ["description"] = t.Description,
            ["parametersJsonSchema"] = JsonNode.Parse(t.Schema.GetRawText())
        }).ToArray());

        var url = $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(request.Model)}:generateContent";
        for (var step = 0; ; step++)
        {
            var last = step >= AssistantRequest.MaxSteps;
            var body = new JsonObject
            {
                ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = request.System }) },
                ["contents"] = contents.DeepClone(),
            };
            if (declarations.Count > 0)
            {
                body["tools"] = new JsonArray(new JsonObject { ["functionDeclarations"] = declarations.DeepClone() });
                body["toolConfig"] = new JsonObject { ["functionCallingConfig"] = new JsonObject { ["mode"] = last ? "NONE" : "AUTO" } };
            }

            using var message = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
            message.Headers.Add("x-goog-api-key", request.ApiKey);
            using var response = await _httpClientFactory.CreateClient(NamedClient.Default).SendAsync(message, cancellationToken).ConfigureAwait(false);
            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new CosmiralAssistantException(ErrorCode(response.StatusCode), $"Gemini {(int)response.StatusCode}: {json}");
            }

            var content = JsonNode.Parse(json)?["candidates"]?[0]?["content"];
            var parts = content?["parts"]?.AsArray();
            if (content is null || parts is null)
            {
                throw new CosmiralAssistantException("Refused", "Gemini gave no answer.");
            }

            var calls = parts.Where(p => p?["functionCall"] is not null).Select(p => p!["functionCall"]!).ToList();
            if (calls.Count == 0 || last)
            {
                var text = new StringBuilder();
                foreach (var part in parts)
                {
                    if (part?["text"] is { } t && part["thought"]?.GetValue<bool>() != true)
                    {
                        text.Append(t.GetValue<string>());
                    }
                }

                return text.ToString().Trim();
            }

            // The model turn goes back as it came (it may carry thought signatures)
            contents.Add(content.DeepClone());
            var results = new JsonArray();
            foreach (var call in calls)
            {
                var name = call["name"]?.GetValue<string>() ?? string.Empty;
                var args = JsonSerializer.SerializeToElement(call["args"] ?? new JsonObject());
                var result = await request.RunTool(name, args, cancellationToken).ConfigureAwait(false);
                results.Add(new JsonObject
                {
                    ["functionResponse"] = new JsonObject
                    {
                        ["name"] = name,
                        ["response"] = new JsonObject { ["result"] = result }
                    }
                });
            }

            contents.Add(new JsonObject { ["role"] = "user", ["parts"] = results });
        }
    }

    private static string ErrorCode(HttpStatusCode status) => status switch
    {
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.BadRequest => "Key",
        HttpStatusCode.NotFound => "Model",
        HttpStatusCode.TooManyRequests => "Limit",
        _ => "Provider"
    };
}
