using System;
using System.Speech.Synthesis;

namespace Clicky.Services;

internal sealed class TextToSpeechService
{
    private SpeechSynthesizer? _synthesizer;

    public bool IsSpeaking => _synthesizer?.State == SynthesizerState.Speaking;

    public void Speak(string text)
    {
        Stop();

        _synthesizer = new SpeechSynthesizer();
        _synthesizer.Rate = 2;

        try
        {
            _synthesizer.SelectVoiceByHints(VoiceGender.Female, VoiceAge.Adult);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[TTS] No female voice available, using default: {ex.Message}");
        }

        _synthesizer.SpeakAsync(text);
    }

    public void Stop()
    {
        if (_synthesizer?.State == SynthesizerState.Speaking)
        {
            _synthesizer.SpeakAsyncCancelAll();
        }

        _synthesizer?.Dispose();
        _synthesizer = null;
    }
}
