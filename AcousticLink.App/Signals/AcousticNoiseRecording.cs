using System.IO;
using System.Security.Cryptography;
using AcousticLink.App.Audio;
using NAudio.Wave;

namespace AcousticLink.App.Signals;

public sealed class AcousticNoiseRecording
{
    private readonly float[] samples;

    private AcousticNoiseRecording(float[] samples, int sampleRate, string digest, int channels)
    {
        this.samples = samples;
        SampleRate = sampleRate;
        Sha256 = digest;
        InputChannels = channels;
    }

    public int SampleRate { get; }
    public int InputChannels { get; }
    public int SampleCount => samples.Length;
    public string Sha256 { get; }

    public static AcousticNoiseRecording LoadWav(string path, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        const long maximumFileBytes = 30L * 192000 * 8 * 4 + 1024 * 1024;
        if (file.Length > maximumFileBytes) throw new InvalidDataException("El archivo WAV supera el tamaño admitido.");
        long dataBytes = AudioRecordingSelection.ValidateRiff(file, token);
        file.Position = 0;
        using var reader = new WaveFileReader(file);
        var format = reader.WaveFormat;
        bool supported = format.Encoding switch
        {
            WaveFormatEncoding.Pcm => format.BitsPerSample is 8 or 16 or 24 or 32,
            WaveFormatEncoding.IeeeFloat => format.BitsPerSample == 32,
            _ => false
        };
        if (!supported || format.Channels is < 1 or > 8 || format.SampleRate is < 8000 or > 192000 ||
            format.BlockAlign != format.Channels * (format.BitsPerSample / 8) ||
            format.AverageBytesPerSecond != format.SampleRate * format.BlockAlign ||
            dataBytes <= 0 || dataBytes != reader.Length || dataBytes % format.BlockAlign != 0 ||
            dataBytes / format.BlockAlign > format.SampleRate * 30L)
            throw new InvalidDataException("Usá WAV PCM o float32, 1–8 canales, 8–192 kHz y hasta 30 segundos.");

        var source = reader.ToSampleProvider();
        var buffer = new float[2048 * format.Channels];
        var mono = new float[dataBytes / format.BlockAlign];
        int written = 0;
        while (written < mono.Length)
        {
            token.ThrowIfCancellationRequested();
            int count = source.Read(buffer.AsSpan(0, Math.Min(2048, mono.Length - written) * format.Channels));
            if (count <= 0 || count % format.Channels != 0)
                throw new InvalidDataException("El WAV de ruido contiene cuadros incompletos.");
            for (int i = 0; i < count; i += format.Channels)
            {
                double sum = 0;
                for (int channel = 0; channel < format.Channels; channel++)
                {
                    float value = buffer[i + channel];
                    if (!float.IsFinite(value)) throw new InvalidDataException("El WAV contiene muestras no finitas.");
                    sum += value;
                }
                mono[written++] = (float)(sum / format.Channels);
            }
        }

        file.Position = 0;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var bytes = new byte[65536];
        int read;
        while ((read = file.Read(bytes)) > 0)
        {
            token.ThrowIfCancellationRequested();
            hash.AppendData(bytes, 0, read);
        }
        string digest = Convert.ToHexString(hash.GetHashAndReset());
        token.ThrowIfCancellationRequested();
        return new(mono, format.SampleRate, digest, format.Channels);
    }

    // Interpolación periódica con promedio de submuestras al reducir la tasa.
    internal double Sample(int outputIndex, int outputRate, int start)
    {
        double ratio = SampleRate / (double)outputRate;
        int steps = Math.Max(1, (int)Math.Ceiling(ratio));
        double position = start + outputIndex * ratio;
        double sum = 0;
        for (int i = 0; i < steps; i++)
        {
            double offset = (position + i * ratio / steps) % samples.Length;
            int index = (int)offset;
            double next = samples[(index + 1) % samples.Length];
            sum += samples[index] + (next - samples[index]) * (offset - index);
        }
        return sum / steps;
    }
}
