using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Clicky.Services;

internal sealed class ElementLocationDetectorService : IDisposable
{
    private static readonly (int Width, int Height, double AspectRatio)[] SupportedResolutions =
    {
        (1024, 768,  1024.0 / 768.0),  // 4:3   = 1.333
        (1280, 800,  1280.0 / 800.0),  // 16:10  = 1.600
        (1366, 768,  1366.0 / 768.0),  // ~16:9  = 1.779
    };

    private readonly HttpClient _httpClient;
    private readonly SettingsService _settingsService;

    public ElementLocationDetectorService(SettingsService settingsService)
    {
        _settingsService = settingsService;
        _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
    }

    /// <summary>
    /// Detects the screen location of a UI element the user is asking about.
    /// Returns physical pixel coordinates (matching GetCursorPos scale) or null if
    /// no element was found or detection failed.
    /// </summary>
    public async Task<(double PhysicalX, double PhysicalY)?> DetectElementLocationAsync(
        string userQuestion,
        CancellationToken cancellationToken = default)
    {
        var settings = _settingsService.Current;
        if (string.IsNullOrWhiteSpace(settings.BedrockAbskKey))
            return null;

        var screenBounds = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
        int displayWidth = screenBounds.Width;
        int displayHeight = screenBounds.Height;

        var cuResolution = BestComputerUseResolution(displayWidth, displayHeight);
        DebugLog.Write("ElementDetector",
            $"Display {displayWidth}x{displayHeight} (ratio {(double)displayWidth / displayHeight:F3}), " +
            $"CU resolution {cuResolution.Width}x{cuResolution.Height}");

        byte[] screenshotJpeg;
        try
        {
            screenshotJpeg = CaptureAndResizeForComputerUse(screenBounds, cuResolution.Width, cuResolution.Height);
        }
        catch (Exception ex)
        {
            DebugLog.Write("ElementDetector", $"Screenshot failed: {ex.Message}");
            return null;
        }

        var coordinate = await CallComputerUseApi(
            screenshotJpeg, userQuestion,
            cuResolution.Width, cuResolution.Height,
            settings, cancellationToken);

        if (coordinate == null) return null;

        double clampedX = Math.Max(0, Math.Min(coordinate.Value.X, cuResolution.Width));
        double clampedY = Math.Max(0, Math.Min(coordinate.Value.Y, cuResolution.Height));

        double physicalX = (clampedX / cuResolution.Width) * displayWidth + screenBounds.X;
        double physicalY = (clampedY / cuResolution.Height) * displayHeight + screenBounds.Y;

        DebugLog.Write("ElementDetector",
            $"Mapped ({clampedX:F0},{clampedY:F0}) in {cuResolution.Width}x{cuResolution.Height} " +
            $"-> ({physicalX:F0},{physicalY:F0}) physical pixels");

        return (physicalX, physicalY);
    }

    private static (int Width, int Height) BestComputerUseResolution(int displayWidth, int displayHeight)
    {
        double displayRatio = (double)displayWidth / Math.Max(1, displayHeight);
        int bestW = 1280, bestH = 800;
        double bestDiff = double.MaxValue;

        foreach (var (w, h, ratio) in SupportedResolutions)
        {
            double diff = Math.Abs(displayRatio - ratio);
            if (diff < bestDiff)
            {
                bestDiff = diff;
                bestW = w;
                bestH = h;
            }
        }

        return (bestW, bestH);
    }

    private static byte[] CaptureAndResizeForComputerUse(Rectangle screenBounds, int targetWidth, int targetHeight)
    {
        using var fullScreenshot = new Bitmap(screenBounds.Width, screenBounds.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(fullScreenshot))
        {
            g.CopyFromScreen(screenBounds.Location, Point.Empty, screenBounds.Size, CopyPixelOperation.SourceCopy);
        }

        using var resized = new Bitmap(targetWidth, targetHeight, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(resized))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.DrawImage(fullScreenshot, 0, 0, targetWidth, targetHeight);
        }

        using var ms = new MemoryStream();
        var jpegEncoder = GetJpegEncoder();
        if (jpegEncoder != null)
        {
            var encoderParams = new EncoderParameters(1);
            encoderParams.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 85L);
            resized.Save(ms, jpegEncoder, encoderParams);
        }
        else
        {
            resized.Save(ms, ImageFormat.Jpeg);
        }

        var jpegBytes = ms.ToArray();
        DebugLog.Write("ElementDetector", $"Resized screenshot: {jpegBytes.Length / 1024}KB JPEG");
        return jpegBytes;
    }

    private async Task<(double X, double Y)?> CallComputerUseApi(
        byte[] screenshotJpeg,
        string userQuestion,
        int declaredWidth,
        int declaredHeight,
        ClickySettings settings,
        CancellationToken cancellationToken)
    {
        string base64Screenshot = Convert.ToBase64String(screenshotJpeg);

        string prompt =
            $"The user asked this question while looking at their screen: \"{userQuestion}\"\n\n" +
            "Look at the screenshot. If there is a specific UI element (button, link, menu item, " +
            "text field, icon, etc.) that the user should interact with or is asking about, click " +
            "on that element.\n\n" +
            "If the question is purely conceptual and there's no specific element to point to, " +
            "just respond with text saying \"no specific element\".";

        var requestBody = new JsonObject
        {
            ["max_tokens"] = 256,
            ["anthropic_version"] = "bedrock-2023-05-31",
            ["tools"] = new JsonArray
            {
                new JsonObject
                {
                    ["type"] = "computer_20251124",
                    ["name"] = "computer",
                    ["display_width_px"] = declaredWidth,
                    ["display_height_px"] = declaredHeight,
                }
            },
            ["messages"] = new JsonArray
            {
                new JsonObject
                {
                    ["role"] = "user",
                    ["content"] = new JsonArray
                    {
                        new JsonObject
                        {
                            ["type"] = "image",
                            ["source"] = new JsonObject
                            {
                                ["type"] = "base64",
                                ["media_type"] = "image/jpeg",
                                ["data"] = base64Screenshot,
                            }
                        },
                        new JsonObject
                        {
                            ["type"] = "text",
                            ["text"] = prompt,
                        }
                    }
                }
            }
        };

        string bedrockModelId = "anthropic.claude-3-sonnet-20240229-v1:0";
        string bedrockUrl =
            $"https://bedrock-runtime.{settings.BedrockRegion}.amazonaws.com/model/{bedrockModelId}/invoke";

        string jsonBody = requestBody.ToJsonString();

        DebugLog.Write("ElementDetector",
            $"Calling {bedrockUrl} (body: {jsonBody.Length / 1024}KB)");

        try
        {
            var request = new HttpRequestMessage(HttpMethod.Post, bedrockUrl)
            {
                Content = new StringContent(jsonBody, Encoding.UTF8)
            };
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {settings.BedrockAbskKey}");

            var response = await _httpClient.SendAsync(request, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                string errorBody = await response.Content.ReadAsStringAsync(cancellationToken);
                DebugLog.Write("ElementDetector",
                    $"HTTP {(int)response.StatusCode}: {errorBody}");

                if (errorBody.Contains("computer_20251124") || errorBody.Contains("tool"))
                {
                    DebugLog.Write("ElementDetector",
                        "Bedrock may not support Computer Use tool type. " +
                        "Element pointing requires direct Anthropic API access.");
                }

                return null;
            }

            string responseJson = await response.Content.ReadAsStringAsync(cancellationToken);
            return ParseCoordinateFromResponse(responseJson);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex)
        {
            DebugLog.Write("ElementDetector", $"Request failed: {ex.Message}");
            return null;
        }
    }

    /// Claude returns a tool_use content block with {"action": "left_click", "coordinate": [x, y]}.
    /// Returns null if Claude responded with text instead (no element found).
    private static (double X, double Y)? ParseCoordinateFromResponse(string responseJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(responseJson);
            var root = doc.RootElement;

            if (!root.TryGetProperty("content", out var contentArray))
            {
                DebugLog.Write("ElementDetector", "No 'content' in response");
                return null;
            }

            foreach (var block in contentArray.EnumerateArray())
            {
                if (!block.TryGetProperty("type", out var typeEl)
                    || typeEl.GetString() != "tool_use")
                    continue;

                if (!block.TryGetProperty("input", out var input))
                    continue;

                if (!input.TryGetProperty("coordinate", out var coordArray))
                    continue;

                int idx = 0;
                double x = 0, y = 0;
                foreach (var val in coordArray.EnumerateArray())
                {
                    if (idx == 0) x = val.GetDouble();
                    else if (idx == 1) y = val.GetDouble();
                    idx++;
                }

                if (idx >= 2)
                {
                    DebugLog.Write("ElementDetector", $"Raw coordinate: ({x:F0}, {y:F0})");
                    return (x, y);
                }
            }

            DebugLog.Write("ElementDetector", "No tool_use block — conceptual question");
            return null;
        }
        catch (JsonException ex)
        {
            DebugLog.Write("ElementDetector", $"JSON parse error: {ex.Message}");
            return null;
        }
    }

    private static ImageCodecInfo? GetJpegEncoder()
    {
        foreach (var codec in ImageCodecInfo.GetImageEncoders())
        {
            if (codec.FormatID == ImageFormat.Jpeg.Guid)
                return codec;
        }
        return null;
    }

    public void Dispose()
    {
        _httpClient.Dispose();
    }
}
