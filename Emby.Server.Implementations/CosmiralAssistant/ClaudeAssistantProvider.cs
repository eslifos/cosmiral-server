using MediaBrowser.Controller.CosmiralAssistant;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Beta.Messages;

namespace Emby.Server.Implementations.CosmiralAssistant;

/// <summary>
/// Claude, through the official Anthropic SDK.
/// </summary>
internal sealed class ClaudeAssistantProvider : IAssistantProvider, IDisposable
{
    // Re-serves a refused answer with the recommended model inside the same call
    private const string FallbackBeta = "server-side-fallback-2026-07-01";

    private readonly object _lock = new();
    private AnthropicClient? _client;
    private string? _clientKey;

    /// <inheritdoc />
    public async Task<string> RunAsync(AssistantRequest request, CancellationToken cancellationToken)
    {
        var client = Client(request.ApiKey);
        var tools = request.Tools.Select(t => (BetaToolUnion)new BetaTool
        {
            Name = t.Name,
            Description = t.Description,
            InputSchema = new() { Properties = t.Properties.ToDictionary(), Required = [.. t.Required] }
        }).ToList();
        var messages = request.Turns
            .Select(t => t.FromUser
                ? (BetaMessageParam)new BetaUserMessageParam { Content = t.Text }
                : new BetaAssistantMessageParam { Content = t.Text })
            .ToList();
        var fallbacks = SupportsFallbacks(request.Model);

        for (var step = 0; ; step++)
        {
            var last = step >= AssistantRequest.MaxSteps;
            var parameters = new MessageCreateParams
            {
                Model = request.Model,
                MaxTokens = 16000,
                System = request.System,
                Messages = messages,
                Tools = tools.Count > 0 ? tools : null,
                // On the last step the model has to answer with what it already found
                ToolChoice = last && tools.Count > 0 ? (BetaToolChoice)new BetaToolChoiceNone() : null,
                // A recommendation chat does not need deep thinking: faster and cheaper
                OutputConfig = new BetaOutputConfig { Effort = Effort.Low },
                // Every step sends the whole conversation again: cache it
                CacheControl = new BetaCacheControlEphemeral(),
                Betas = fallbacks ? [FallbackBeta] : null,
                Fallbacks = fallbacks ? (BetaFallbacksParam)new Default() : null
            };

            BetaMessage response;
            try
            {
                response = await client.Beta.Messages.Create(parameters, cancellationToken).ConfigureAwait(false);
            }
            catch (AnthropicApiException ex)
            {
                throw Translate(ex);
            }

            var stop = response.StopReason?.Raw();
            if (stop == "refusal")
            {
                throw new CosmiralAssistantException("Refused", "Claude declined to answer.");
            }

            var uses = new List<BetaToolUseBlock>();
            var text = new StringBuilder();
            foreach (var block in response.Content)
            {
                if (block.TryPickToolUse(out var use))
                {
                    uses.Add(use);
                }
                else if (block.TryPickText(out var part))
                {
                    text.Append(part.Text);
                }
            }

            // A tool call cut off by max_tokens can still parse: never run it
            if (stop != "tool_use" || uses.Count == 0 || last)
            {
                return text.ToString().Trim();
            }

            messages.Add(new BetaAssistantMessageParam { Content = response.Content.Select(b => new BetaContentBlockParam(b.Json)).ToList() });
            var results = new List<BetaContentBlockParam>();
            foreach (var use in uses)
            {
                var input = JsonSerializer.SerializeToElement(use.Input);
                var result = await request.RunTool(use.Name, input, cancellationToken).ConfigureAwait(false);
                results.Add(new BetaToolResultBlockParam { ToolUseID = use.ID, Content = result });
            }

            messages.Add(new BetaUserMessageParam { Content = results });
        }
    }

    private static bool SupportsFallbacks(string model)
        => model.StartsWith("claude-opus-5", StringComparison.Ordinal)
            || model.StartsWith("claude-fable-5", StringComparison.Ordinal)
            || model.StartsWith("claude-sonnet-5-5", StringComparison.Ordinal);

    private static CosmiralAssistantException Translate(AnthropicApiException ex)
    {
        var code = ex switch
        {
            AnthropicUnauthorizedException or AnthropicForbiddenException => "Key",
            AnthropicNotFoundException => "Model",
            AnthropicRateLimitException => "Limit",
            // Overloaded (529) and other errors of Anthropic's side: not the settings
            Anthropic5xxException => "Busy",
            _ => "Provider"
        };
        return new CosmiralAssistantException(code, ex.Message, ex);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_lock)
        {
            _client?.Dispose();
            _client = null;
        }
    }

    private AnthropicClient Client(string key)
    {
        lock (_lock)
        {
            if (_client is null || _clientKey != key)
            {
                // The old client is not disposed: a question may still be using it
                _client = new AnthropicClient { ApiKey = key };
                _clientKey = key;
            }

            return _client;
        }
    }
}
