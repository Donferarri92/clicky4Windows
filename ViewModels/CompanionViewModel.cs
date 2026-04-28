using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;
using Clicky.Services;
using Clicky.Views;

namespace Clicky.ViewModels;

public sealed class CompanionViewModel : INotifyPropertyChanged, IDisposable
{
    public event PropertyChangedEventHandler? PropertyChanged;

    private readonly SettingsService _settingsService;
    private readonly GlobalHotkeyService _hotkeyService;
    private readonly AudioRecordingService _audioRecordingService;
    private readonly WhisperTranscriptionService _whisperService;
    private readonly BedrockApiService _bedrockApiService;
    private readonly TextToSpeechService _ttsService;
    private readonly ElementLocationDetectorService _elementDetectorService;

    private OverlayWindow? _overlayWindow;
    private CompanionState _state = CompanionState.Idle;
    private string _lastTranscript = "";
    private string _lastResponse = "";
    private string _statusText = "Loading speech model...";
    private string _pendingTranscriptForElementDetection = "";

    public CompanionState State
    {
        get => _state;
        private set
        {
            _state = value;
            DebugLog.Write("VM", $"State → {value}");
            OnPropertyChanged();
        }
    }

    public string StatusText
    {
        get => _statusText;
        private set { _statusText = value; OnPropertyChanged(); }
    }

    public string LastTranscript
    {
        get => _lastTranscript;
        private set { _lastTranscript = value; OnPropertyChanged(); }
    }

    public CompanionViewModel(SettingsService settingsService)
    {
        _settingsService = settingsService;
        _hotkeyService = new GlobalHotkeyService();
        _audioRecordingService = new AudioRecordingService();
        _whisperService = new WhisperTranscriptionService();
        _bedrockApiService = new BedrockApiService(settingsService);
        _ttsService = new TextToSpeechService();
        _elementDetectorService = new ElementLocationDetectorService(settingsService);

        WireUpEvents();
    }

    public async void Initialize(OverlayWindow overlayWindow)
    {
        _overlayWindow = overlayWindow;

        _whisperService.StatusChanged += status =>
        {
            Application.Current.Dispatcher.Invoke(() => StatusText = status);
        };

        try
        {
            await _whisperService.InitializeAsync();
            StatusText = "Ready \u2014 Hold Ctrl+Alt to talk";
        }
        catch (Exception ex)
        {
            StatusText = $"Model load failed: {ex.Message}";
            System.Diagnostics.Debug.WriteLine($"[Whisper Init Error] {ex}");
        }

        _hotkeyService.Install();
    }

    public void ShowSettings()
    {
        var settingsWindow = new SettingsWindow(_settingsService, isCancellable: true);
        settingsWindow.ShowDialog();
    }

    private void WireUpEvents()
    {
        _hotkeyService.PushToTalkStarted += OnPushToTalkStarted;
        _hotkeyService.PushToTalkStopped += OnPushToTalkStopped;

        _bedrockApiService.TextDeltaReceived += delta =>
        {
            Application.Current.Dispatcher.Invoke(() =>
            {
                _lastResponse += delta;
                _overlayWindow?.AppendResponseText(delta);
            });
        };

        _bedrockApiService.FullResponseReceived += fullText =>
        {
            Application.Current.Dispatcher.Invoke(() =>
            {
                State = CompanionState.Speaking;
                StatusText = "Speaking...";
                _ttsService.Speak(fullText);
                StartTtsCompletionWatcher();
            });

            if (!string.IsNullOrWhiteSpace(_pendingTranscriptForElementDetection))
            {
                _ = DetectAndNavigateToElementAsync(_pendingTranscriptForElementDetection);
            }
        };

        _bedrockApiService.ErrorOccurred += error =>
        {
            Application.Current.Dispatcher.Invoke(() =>
            {
                State = CompanionState.Idle;
                StatusText = $"Error: {error}";
                _overlayWindow?.ShowResponse($"Error: {error}");
                _overlayWindow?.FadeOutAfterDelay(TimeSpan.FromSeconds(5));
            });
        };
    }

    private async void OnPushToTalkStarted()
    {
        if (State != CompanionState.Idle) return;

        try
        {
            if (!_settingsService.HasValidConfiguration)
            {
                Application.Current.Dispatcher.Invoke(() =>
                {
                    StatusText = "No Bedrock key configured \u2014 open Settings";
                    _overlayWindow?.ShowResponse("Open Settings to configure your Bedrock key.");
                    _overlayWindow?.FadeOutAfterDelay(TimeSpan.FromSeconds(5));
                });
                return;
            }

            if (!_whisperService.IsInitialized)
            {
                Application.Current.Dispatcher.Invoke(() =>
                {
                    StatusText = "Speech model still loading...";
                });
                return;
            }

            State = CompanionState.Listening;
            StatusText = "Listening...";
            LastTranscript = "";
            _lastResponse = "";

            Application.Current.Dispatcher.Invoke(() => _overlayWindow?.ShowListening());

            _audioRecordingService.StartRecording();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[PushToTalk Start Error] {ex.Message}");
            State = CompanionState.Idle;
            StatusText = "Error starting \u2014 try again";
        }
    }

    private async void OnPushToTalkStopped()
    {
        if (State != CompanionState.Listening) return;

        try
        {
            State = CompanionState.Processing;
            StatusText = "Transcribing...";
            Application.Current.Dispatcher.Invoke(() => _overlayWindow?.ShowProcessing());

            var wavBytes = _audioRecordingService.StopRecordingAndGetWavBytes();
            DebugLog.Write("VM", $"WAV bytes: {wavBytes.Length}");
            if (wavBytes.Length == 0)
            {
                State = CompanionState.Idle;
                StatusText = "Ready \u2014 Hold Ctrl+Alt to talk";
                Application.Current.Dispatcher.Invoke(() => _overlayWindow?.HideAll());
                return;
            }

            var transcript = await _whisperService.TranscribeAsync(wavBytes);
            DebugLog.Write("VM", $"Transcript: \"{transcript}\"");
            LastTranscript = transcript;

            if (string.IsNullOrWhiteSpace(transcript))
            {
                State = CompanionState.Idle;
                StatusText = "Ready \u2014 Hold Ctrl+Alt to talk";
                Application.Current.Dispatcher.Invoke(() => _overlayWindow?.HideAll());
                return;
            }

            StatusText = "Thinking...";
            Application.Current.Dispatcher.Invoke(() => _overlayWindow?.ShowResponse(transcript));

            _pendingTranscriptForElementDetection = transcript;

            var screenshot = ScreenCaptureService.CapturePrimaryScreen();
            await _bedrockApiService.SendMessageAsync(transcript, screenshot.Base64);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[PushToTalk Stop Error] {ex.Message}");
            State = CompanionState.Idle;
            StatusText = "Error processing \u2014 try again";
            Application.Current.Dispatcher.Invoke(() => _overlayWindow?.HideAll());
        }
    }

    private async Task DetectAndNavigateToElementAsync(string userQuestion)
    {
        try
        {
            var location = await _elementDetectorService.DetectElementLocationAsync(userQuestion);
            if (location == null) return;

            Application.Current.Dispatcher.Invoke(() =>
            {
                _overlayWindow?.NavigateToScreenPointInPhysicalPixels(
                    location.Value.PhysicalX, location.Value.PhysicalY);
            });
        }
        catch (Exception ex)
        {
            DebugLog.Write("VM", $"Element detection failed: {ex.Message}");
        }
    }

    private void StartTtsCompletionWatcher()
    {
        var timer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(500)
        };
        timer.Tick += (_, _) =>
        {
            if (!_ttsService.IsSpeaking)
            {
                timer.Stop();
                State = CompanionState.Idle;
                StatusText = "Ready \u2014 Hold Ctrl+Alt to talk";
                _overlayWindow?.FadeOutAfterDelay(TimeSpan.FromSeconds(2));
            }
        };
        timer.Start();
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public void Dispose()
    {
        _hotkeyService.Dispose();
        _audioRecordingService.Dispose();
        _whisperService.Dispose();
        _bedrockApiService.Dispose();
        _elementDetectorService.Dispose();
    }
}

public enum CompanionState
{
    Idle,
    Listening,
    Processing,
    Speaking
}
