using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace Clicky.Services;

internal sealed class BedrockApiService : IDisposable
{
    private static readonly Dictionary<string, string> ModelMap = new()
    {
        ["claude-sonnet-4-6"] = "anthropic.claude-3-sonnet-20240229-v1:0",
        ["claude-opus-4-6"] = "anthropic.claude-3-sonnet-20240229-v1:0",
        ["claude-3-5-sonnet-20241022"] = "apac.anthropic.claude-3-5-sonnet-20241022-v2:0",
        ["claude-3-7-sonnet-20250219"] = "apac.anthropic.claude-3-7-sonnet-20250219-v1:0",
        ["claude-sonnet-4-20250514"] = "apac.anthropic.claude-sonnet-4-20250514-v1:0",
        ["claude-3-sonnet-20240229"] = "anthropic.claude-3-sonnet-20240229-v1:0",
        ["claude-3-haiku-20240307"] = "anthropic.claude-3-haiku-20240307-v1:0",
    };

    private const string DefaultModel = "claude-sonnet-4-6";

    public event Action<string>? TextDeltaReceived;
    public event Action<string>? FullResponseReceived;
    public event Action<string>? ErrorOccurred;

    private readonly HttpClient _httpClient;
    private readonly SettingsService _settingsService;
    private CancellationTokenSource? _currentRequestCancellation;

    public BedrockApiService(SettingsService settingsService)
    {
        _settingsService = settingsService;
        _httpClient = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
    }

    public async Task SendMessageAsync(
        string userText,
        string? screenshotBase64 = null,
        string model = DefaultModel)
    {
        _currentRequestCancellation?.Cancel();
        _currentRequestCancellation = new CancellationTokenSource();
        var cancellationToken = _currentRequestCancellation.Token;

        var settings = _settingsService.Current;
        if (string.IsNullOrWhiteSpace(settings.BedrockAbskKey))
        {
            ErrorOccurred?.Invoke("Bedrock ABSK key not configured. Open Settings.");
            return;
        }

        var contentParts = new JsonArray();

        if (!string.IsNullOrEmpty(screenshotBase64))
        {
            contentParts.Add(new JsonObject
            {
                ["type"] = "image",
                ["source"] = new JsonObject
                {
                    ["type"] = "base64",
                    ["media_type"] = "image/jpeg",
                    ["data"] = screenshotBase64
                }
            });
        }

        contentParts.Add(new JsonObject
        {
            ["type"] = "text",
            ["text"] = userText
        });

        var requestBody = new JsonObject
        {
            ["max_tokens"] = 4096,
            ["anthropic_version"] = "bedrock-2023-05-31",
            ["messages"] = new JsonArray
            {
                new JsonObject
                {
                    ["role"] = "user",
                    ["content"] = contentParts
                }
            }
        };

        var bedrockModelId = ModelMap.GetValueOrDefault(model) ?? $"anthropic.{model}";
        var bedrockUrl =
            $"https://bedrock-runtime.{settings.BedrockRegion}.amazonaws.com/model/{bedrockModelId}/invoke-with-response-stream";

        var jsonContent = requestBody.ToJsonString();

        var logBody = jsonContent.Length > 500 ? jsonContent[..500] + "...[truncated]" : jsonContent;
        DebugLog.Write("Bedrock", $"URL: {bedrockUrl}");
        DebugLog.Write("Bedrock", $"Model: {model} → {bedrockModelId}");
        DebugLog.Write("Bedrock", $"Body preview: {logBody}");

        try
        {
            var request = new HttpRequestMessage(HttpMethod.Post, bedrockUrl)
            {
                Content = new StringContent(jsonContent, Encoding.UTF8)
            };
            request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
            request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {settings.BedrockAbskKey}");

            var response = await _httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var errorBody = await response.Content.ReadAsStringAsync(cancellationToken);
                DebugLog.Write("Bedrock", $"HTTP {(int)response.StatusCode} error. Full body:\n{errorBody}");
                ErrorOccurred?.Invoke($"Bedrock error {(int)response.StatusCode}: {errorBody}");
                return;
            }

            var fullResponse = new StringBuilder();
            using var responseStream = await response.Content.ReadAsStreamAsync(cancellationToken);

            await foreach (var sseEvent in ParseBedrockEventStream(responseStream, cancellationToken))
            {
                try
                {
                    using var doc = JsonDocument.Parse(sseEvent);
                    var root = doc.RootElement;

                    if (!root.TryGetProperty("type", out var typeElement)) continue;
                    var eventType = typeElement.GetString();

                    if (eventType == "content_block_delta")
                    {
                        if (root.TryGetProperty("delta", out var delta)
                            && delta.TryGetProperty("text", out var textElement))
                        {
                            var text = textElement.GetString() ?? "";
                            fullResponse.Append(text);
                            TextDeltaReceived?.Invoke(text);
                        }
                    }
                    else if (eventType == "message_stop")
                    {
                        FullResponseReceived?.Invoke(fullResponse.ToString());
                    }
                    else if (eventType == "error")
                    {
                        if (root.TryGetProperty("error", out var errorObj)
                            && errorObj.TryGetProperty("message", out var errorMsg))
                        {
                            ErrorOccurred?.Invoke($"Claude error: {errorMsg.GetString()}");
                        }
                    }
                }
                catch (JsonException)
                {
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            ErrorOccurred?.Invoke($"Request failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Parse AWS binary event-stream frames from the Bedrock response.
    ///
    /// Frame layout (big-endian):
    ///   [4] total_length  [4] headers_length  [4] prelude_crc
    ///   [headers_length] headers
    ///   [payload_length] payload
    ///   [4] message_crc
    ///
    /// Each payload contains JSON like {"bytes": "base64-encoded-anthropic-event"}.
    /// We decode the base64 → get the Anthropic JSON event → yield it.
    /// </summary>
    private static async IAsyncEnumerable<string> ParseBedrockEventStream(
        Stream stream,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var buffer = new byte[65536];
        int buffered = 0;

        while (!cancellationToken.IsCancellationRequested)
        {
            int bytesRead = await stream.ReadAsync(
                buffer.AsMemory(buffered, buffer.Length - buffered),
                cancellationToken);

            if (bytesRead == 0) break;
            buffered += bytesRead;

            int offset = 0;
            while (offset + 12 <= buffered)
            {
                int totalLength = BinaryPrimitives.ReadInt32BigEndian(
                    buffer.AsSpan(offset, 4));
                int headersLength = BinaryPrimitives.ReadInt32BigEndian(
                    buffer.AsSpan(offset + 4, 4));

                if (totalLength < 16 || totalLength > buffer.Length)
                {
                    // Corrupt frame — skip everything
                    offset = buffered;
                    break;
                }

                if (offset + totalLength > buffered) break; // Need more data

                int payloadStart = offset + 12 + headersLength;
                int payloadEnd = offset + totalLength - 4; // Exclude trailing CRC
                int payloadLength = payloadEnd - payloadStart;

                if (payloadLength > 0)
                {
                    var payloadJson = Encoding.UTF8.GetString(buffer, payloadStart, payloadLength);

                    string? decodedEvent = ExtractBase64Event(payloadJson);
                    if (decodedEvent != null)
                    {
                        yield return decodedEvent;
                    }
                }

                offset += totalLength;
            }

            // Compact buffer: move unconsumed bytes to front
            if (offset > 0)
            {
                int remaining = buffered - offset;
                if (remaining > 0)
                {
                    Buffer.BlockCopy(buffer, offset, buffer, 0, remaining);
                }
                buffered = remaining;
            }

            // Grow buffer if a single frame exceeds current capacity
            if (buffered == buffer.Length)
            {
                var newBuffer = new byte[buffer.Length * 2];
                Buffer.BlockCopy(buffer, 0, newBuffer, 0, buffered);
                buffer = newBuffer;
            }
        }
    }

    /// <summary>
    /// Extract the Anthropic event from a Bedrock frame payload.
    /// Payload JSON: {"bytes": "base64-encoded-string"}
    /// We decode the base64 → get the Anthropic SSE JSON.
    /// </summary>
    private static string? ExtractBase64Event(string payloadJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(payloadJson);
            if (doc.RootElement.TryGetProperty("bytes", out var bytesElement))
            {
                var base64 = bytesElement.GetString();
                if (base64 != null)
                {
                    var decoded = Convert.FromBase64String(base64);
                    return Encoding.UTF8.GetString(decoded);
                }
            }
        }
        catch
        {
        }

        return null;
    }

    public void CancelCurrentRequest()
    {
        _currentRequestCancellation?.Cancel();
    }

    public void Dispose()
    {
        _currentRequestCancellation?.Cancel();
        _httpClient.Dispose();
    }
}
