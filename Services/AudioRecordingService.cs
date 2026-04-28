using System;
using System.Collections.Generic;
using System.IO;
using NAudio.Wave;

namespace Clicky.Services;

public sealed class AudioRecordingService : IDisposable
{
    private WaveInEvent? _waveIn;
    private readonly List<byte> _recordedPcmBytes = new();
    private bool _isRecording;

    private const int SampleRate = 16000;
    private const int BitsPerSample = 16;
    private const int Channels = 1;

    public bool IsRecording => _isRecording;
    public event Action<float>? AudioLevelChanged;

    public void StartRecording()
    {
        if (_isRecording) return;

        _recordedPcmBytes.Clear();

        _waveIn = new WaveInEvent
        {
            WaveFormat = new WaveFormat(SampleRate, BitsPerSample, Channels),
            BufferMilliseconds = 100
        };

        _waveIn.DataAvailable += OnDataAvailable;
        _waveIn.RecordingStopped += OnRecordingStopped;

        _waveIn.StartRecording();
        _isRecording = true;
        DebugLog.Write("Audio", "Recording started (PCM16 mono 16kHz)");
    }

    public byte[] StopRecordingAndGetWavBytes()
    {
        if (!_isRecording || _waveIn == null)
            return Array.Empty<byte>();

        _isRecording = false;
        _waveIn.StopRecording();

        var pcmBytes = _recordedPcmBytes.ToArray();
        if (pcmBytes.Length == 0)
        {
            DebugLog.Write("Audio", "No PCM bytes recorded — empty result");
            return Array.Empty<byte>();
        }

        double durationSeconds = pcmBytes.Length / (double)(SampleRate * Channels * (BitsPerSample / 8));
        DebugLog.Write("Audio", $"Recording stopped: {pcmBytes.Length} PCM bytes, {durationSeconds:F1}s duration");

        return BuildWav(pcmBytes);
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        var buffer = new byte[e.BytesRecorded];
        Array.Copy(e.Buffer, buffer, e.BytesRecorded);
        _recordedPcmBytes.AddRange(buffer);

        float maxSample = 0f;
        for (int i = 0; i < e.BytesRecorded - 1; i += 2)
        {
            short sample = (short)(e.Buffer[i] | (e.Buffer[i + 1] << 8));
            float normalized = Math.Abs(sample / 32768f);
            if (normalized > maxSample)
                maxSample = normalized;
        }

        AudioLevelChanged?.Invoke(maxSample);
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        _waveIn?.Dispose();
        _waveIn = null;
    }

    private static byte[] BuildWav(byte[] pcmData)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);

        int byteRate = SampleRate * Channels * (BitsPerSample / 8);
        short blockAlign = (short)(Channels * (BitsPerSample / 8));

        // RIFF header
        writer.Write("RIFF"u8);
        writer.Write(36 + pcmData.Length);    // ChunkSize
        writer.Write("WAVE"u8);

        // fmt sub-chunk
        writer.Write("fmt "u8);
        writer.Write(16);                      // Subchunk1Size (PCM)
        writer.Write((short)1);                // AudioFormat (PCM)
        writer.Write((short)Channels);
        writer.Write(SampleRate);
        writer.Write(byteRate);
        writer.Write(blockAlign);
        writer.Write((short)BitsPerSample);

        // data sub-chunk
        writer.Write("data"u8);
        writer.Write(pcmData.Length);
        writer.Write(pcmData);

        return stream.ToArray();
    }

    public void Dispose()
    {
        _isRecording = false;
        _waveIn?.StopRecording();
        _waveIn?.Dispose();
        _waveIn = null;
    }
}
