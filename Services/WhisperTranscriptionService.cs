using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Whisper.net;
using Whisper.net.Ggml;

namespace Clicky.Services;

public sealed class WhisperTranscriptionService : IDisposable
{
    private const string ModelFileName = "ggml-base.bin";
    private static readonly GgmlType ModelType = GgmlType.Base;

    private WhisperFactory? _factory;
    private WhisperProcessor? _processor;
    private bool _isInitialized;
    private readonly SemaphoreSlim _initLock = new(1, 1);

    public bool IsInitialized => _isInitialized;
    public event Action<string>? StatusChanged;

    public async Task InitializeAsync()
    {
        if (_isInitialized) return;

        await _initLock.WaitAsync();
        try
        {
            if (_isInitialized) return;

            var modelDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Clicky", "models");

            Directory.CreateDirectory(modelDirectory);
            var modelPath = Path.Combine(modelDirectory, ModelFileName);

            if (!File.Exists(modelPath))
            {
                StatusChanged?.Invoke("Downloading speech model (141 MB)...");
                using var modelStream = await WhisperGgmlDownloader.Default.GetGgmlModelAsync(ModelType);
                using var fileWriter = File.OpenWrite(modelPath);
                await modelStream.CopyToAsync(fileWriter);
                StatusChanged?.Invoke("Model downloaded.");
            }

            StatusChanged?.Invoke("Loading speech model...");
            _factory = WhisperFactory.FromPath(modelPath);
            _processor = _factory.CreateBuilder()
                .WithLanguage("en")
                .WithNoContext()
                .WithSingleSegment()
                .Build();

            _isInitialized = true;
            StatusChanged?.Invoke("Speech model ready.");
        }
        finally
        {
            _initLock.Release();
        }
    }

    public async Task<string> TranscribeAsync(byte[] wavBytes)
    {
        if (!_isInitialized || _processor == null)
            throw new InvalidOperationException("WhisperTranscriptionService not initialized. Call InitializeAsync first.");

        DebugLog.Write("Whisper", $"Transcribing {wavBytes.Length} WAV bytes");

        using var wavStream = new MemoryStream(wavBytes);

        var segments = new List<string>();
        await foreach (var segment in _processor.ProcessAsync(wavStream))
        {
            var text = segment.Text.Trim();
            DebugLog.Write("Whisper", $"Segment [{segment.Start} → {segment.End}]: \"{text}\"");
            if (!string.IsNullOrEmpty(text))
            {
                segments.Add(text);
            }
        }

        var result = string.Join(" ", segments).Trim();
        DebugLog.Write("Whisper", $"Final transcript: \"{result}\"");
        return result;
    }

    public void Dispose()
    {
        _processor?.Dispose();
        _factory?.Dispose();
        _initLock.Dispose();
    }
}
