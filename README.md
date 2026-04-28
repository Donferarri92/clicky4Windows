# Clicky for Windows

A lightweight desktop AI companion that lives in your system tray. Hold **Ctrl+Alt** to talk, and Clicky captures your screen + voice, transcribes locally via Whisper, sends everything to Claude, then speaks the answer back while a blue cursor dot flies to the relevant UI element on screen.

Runs as a single `.exe` — no server, no cloud STT, no subscription. Just configure your AWS Bedrock key and go.

**Created by [DonFerarri](https://github.com/Donferarri92)**

![.NET 8](https://img.shields.io/badge/.NET-8.0-512BD4?logo=dotnet)
![WPF](https://img.shields.io/badge/WPF-Windows-0078D4?logo=windows)
![License](https://img.shields.io/badge/license-MIT-green)

## How It Works

1. **Hold Ctrl+Alt** — starts recording from your microphone
2. **Release** — audio is transcribed locally using [Whisper.net](https://github.com/sandrohanea/whisper.net) (no cloud STT)
3. **Screenshot** is captured automatically (multi-monitor support)
4. **Transcript + screenshot** are sent to Claude via AWS Bedrock
5. **Claude responds** — answer is spoken aloud via Windows TTS, and the blue cursor dot flies to the relevant UI element with a bezier arc animation

## Features

- **System tray app** — lives in the taskbar, never in your way
- **Push-to-talk** — Ctrl+Alt hotkey, works system-wide
- **Local speech-to-text** — Whisper.net (ggml-base model, ~141MB, downloaded on first run)
- **Screen-aware AI** — sends a screenshot with every question so Claude sees what you see
- **Element pointing** — blue cursor dot navigates to UI elements Claude references
- **Bezier arc animation** — smooth flight path with scale pulse when pointing at elements
- **DPI-aware** — works correctly at any display scaling (100%, 125%, 150%, etc.)
- **Multi-monitor** — captures and works across all connected displays
- **Settings UI** — configure your Bedrock key and region from the tray popup
- **Zero external dependencies at runtime** — no server proxy, no API subscriptions beyond Bedrock
- **Single .exe publish** — self-contained, no .NET runtime needed on target machine

## Prerequisites

- Windows 10/11 (x64)
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (for building)
- AWS Bedrock access with an [ABSK key](https://docs.aws.amazon.com/bedrock/latest/userguide/bedrock-api-keys.html)
  - Model access required: `anthropic.claude-3-sonnet-20240229-v1:0` (or newer Claude models)

## Quick Start

```bash
# Clone
git clone https://github.com/Donferarri92/clicky4Windows.git
cd clicky4Windows

# Build
dotnet build

# Run
dotnet run

# Or publish as single .exe
dotnet publish -c Release
# Output: bin/Release/net8.0-windows/win-x64/publish/Clicky.exe
```

On first launch, Clicky will prompt you to enter your **Bedrock ABSK key** and **region**. Settings are saved to `%AppData%/Clicky/settings.json`.

On first push-to-talk, the Whisper model (~141MB) will be downloaded to `%LocalAppData%/Clicky/models/`.

## Project Structure

```
├── Clicky.csproj                    # .NET 8 WPF project (single-file publish)
├── app.manifest                     # DPI awareness + UAC manifest
├── App.xaml / App.xaml.cs           # Entry point, system tray setup
├── Helpers/
│   └── Win32Interop.cs              # P/Invoke (keyboard hooks, window styles, DPI)
├── Services/
│   ├── AudioRecordingService.cs     # NAudio mic capture (PCM16 mono 16kHz)
│   ├── BedrockApiService.cs         # Direct ABSK → Bedrock InvokeModel
│   ├── DebugLog.cs                  # File logger → %AppData%/Clicky/debug.log
│   ├── ElementLocationDetectorService.cs  # Claude Computer Use for element pointing
│   ├── GlobalHotkeyService.cs       # System-wide Ctrl+Alt push-to-talk
│   ├── ScreenCaptureService.cs      # Multi-monitor JPEG screenshot
│   ├── SettingsService.cs           # Persisted settings (ABSK key + region)
│   ├── TextToSpeechService.cs       # Windows SAPI text-to-speech
│   └── WhisperTranscriptionService.cs  # Local Whisper.net STT
├── ViewModels/
│   └── CompanionViewModel.cs        # MVVM orchestrator (full pipeline)
├── Views/
│   ├── OverlayWindow.xaml/.cs       # Transparent click-through overlay
│   ├── SettingsWindow.xaml/.cs      # ABSK key + region config dialog
│   └── TrayPopupWindow.xaml/.cs     # Borderless dark tray popup
└── Resources/
```

## NuGet Dependencies

| Package | Version | Purpose |
|---------|---------|---------|
| [Whisper.net](https://github.com/sandrohanea/whisper.net) | 1.9.0 | Local speech-to-text |
| [Whisper.net.Runtime](https://github.com/sandrohanea/whisper.net) | 1.9.0 | Whisper native binaries |
| [NAudio](https://github.com/naudio/NAudio) | 2.2.1 | Microphone capture |
| [System.Speech](https://www.nuget.org/packages/System.Speech) | 8.0.0 | Windows TTS output |
| [System.Drawing.Common](https://www.nuget.org/packages/System.Drawing.Common) | 8.0.0 | Screen capture + image processing |
| [Hardcodet.NotifyIcon.Wpf](https://github.com/hardcodet/wpf-notifyicon) | 1.1.0 | System tray icon |

## Configuration

Settings are stored at `%AppData%/Clicky/settings.json`:

```json
{
  "BedrockAbskKey": "ABSK...",
  "BedrockRegion": "us-east-1"
}
```

Supported regions: `us-east-1`, `us-west-2`, `eu-west-1`, `eu-west-3`, `ap-south-1`, `ap-northeast-1`, `ap-southeast-2`

## Debug Logging

Logs are written to `%AppData%/Clicky/debug.log` with timestamps and tags for each service (Audio, Whisper, Bedrock, Pipeline, etc.).

## Architecture

```
Ctrl+Alt held ──→ NAudio mic capture ──→ Release ──→ Whisper.net STT
                                                          │
                  Screenshot (JPEG) ◄────────────────────┘
                        │
                        ▼
              Bedrock InvokeModelWithResponseStream
              (ABSK Bearer auth, binary event-stream)
                        │
                ┌───────┴───────┐
                ▼               ▼
         Windows TTS    Element Detection
         (speaks answer) (Computer Use API)
                               │
                               ▼
                    Overlay bezier arc animation
                    (blue dot flies to UI element)
```

## License

MIT — Copyright (c) 2026 [DonFerarri](https://github.com/Donferarri92)
