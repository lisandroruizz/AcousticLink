using System.Text.Json.Serialization;

namespace AcousticLink.App.Signals;

public enum AcousticNoiseKind { None, White, Murmur, Wav }
public enum AcousticNoiseLevel { TargetSnr, FixedRms }
public enum AcousticImpulsePlacement { Random, Header, Data }

public sealed record AcousticReflection(double DelayMs, double Gain);
public sealed record AcousticTone(double Hertz, double Amplitude, double PhaseDegrees, double StartMs, double DurationMs);
public sealed record AcousticImpulses(int Count, double Amplitude, double DurationMs, AcousticImpulsePlacement Placement);
public sealed record AcousticCarrierAttenuation(double Hertz, double Db);

public sealed record AcousticChannelConfiguration
{
    public double AttenuationDb { get; init; }
    public AcousticNoiseKind NoiseKind { get; init; }
    public AcousticNoiseLevel NoiseLevel { get; init; }
    public double TargetSnrDb { get; init; } = 20;
    public double FixedNoiseRms { get; init; } = 0.02;
    public IReadOnlyList<AcousticReflection> Reflections { get; init; } = [];
    public double BandAAttenuationDb { get; init; }
    public double BandBAttenuationDb { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AcousticCarrierAttenuation? CarrierAttenuation { get; init; }
    public double LeadingMs { get; init; }
    public double OffsetMs { get; init; }
    public double TrailingMs { get; init; }
    public IReadOnlyList<AcousticTone> Tones { get; init; } = [];
    public AcousticImpulses? Impulses { get; init; }
    public double? ClipLimit { get; init; }

    internal void Validate(int rate)
    {
        Range(AttenuationDb, 0, 40, "Atenuación (dB)");
        Range(BandAAttenuationDb, 0, 40, "Atenuación de banda A (dB)");
        Range(BandBAttenuationDb, 0, 40, "Atenuación de banda B (dB)");
        if ((BandAAttenuationDb > 0 && rate <= 2 * FdmToneMixer.ChannelABit1Frequency) ||
            (BandBAttenuationDb > 0 && rate <= 2 * FdmToneMixer.ChannelBBit1Frequency))
            throw new ArgumentException("La banda seleccionada requiere una frecuencia de muestreo mayor.");
        if (CarrierAttenuation is { } carrier)
        {
            Range(carrier.Hertz, 1, rate / 2.0 - 1, "Frecuencia de atenuación selectiva (Hz)");
            Range(carrier.Db, 0, 40, "Atenuación selectiva (dB)");
        }
        if (!Enum.IsDefined(NoiseKind) || !Enum.IsDefined(NoiseLevel))
            throw new ArgumentException("Tipo o estrategia de ruido inválidos.");
        Range(TargetSnrDb, -10, 30, "SNR objetivo (dB)");
        Range(FixedNoiseRms, 0, 1, "RMS del ruido fijo");
        Range(LeadingMs, 0, 4000, "Silencio inicial (ms)");
        Range(OffsetMs, 0, 100, "Desplazamiento adicional (ms)");
        Range(TrailingMs, 0, 4000, "Silencio final (ms)");
        if (Reflections is null || Reflections.Count > 6)
            throw new ArgumentException("Se admiten hasta seis reflexiones.");
        foreach (var reflection in Reflections)
        {
            if (reflection is null) throw new ArgumentException("Reflexión inválida.");
            Range(reflection.DelayMs, 1, 500, "Retardo de reflexión (ms)");
            Range(reflection.Gain, -0.95, 0.95, "Ganancia de reflexión");
        }
        if (Tones is null || Tones.Count > 6)
            throw new ArgumentException("Se admiten hasta seis interferencias tonales.");
        foreach (var tone in Tones)
        {
            if (tone is null) throw new ArgumentException("Interferencia tonal inválida.");
            Range(tone.Hertz, 1, rate / 2.0 - 1, "Frecuencia de interferencia (Hz)");
            Range(tone.Amplitude, 0, 1, "Amplitud tonal");
            Range(tone.PhaseDegrees, -360, 360, "Fase inicial (grados)");
            Range(tone.StartMs, 0, 30000, "Inicio de interferencia (ms)");
            Range(tone.DurationMs, 1, 30000, "Duración de interferencia (ms)");
        }
        if (Impulses is { } impulse)
        {
            Range(impulse.Count, 0, 50, "Cantidad de impulsos");
            Range(impulse.Amplitude, 0, 2, "Amplitud de impulso");
            Range(impulse.DurationMs, 1, 200, "Duración de impulso (ms)");
            if (!Enum.IsDefined(impulse.Placement))
                throw new ArgumentException("Distribución de impulsos inválida.");
        }
        if (ClipLimit is double limit) Range(limit, 0.0001, 1, "Límite de saturación");
    }

    private static void Range(double value, double min, double max, string label)
    {
        if (!double.IsFinite(value) || value < min || value > max)
            throw new ArgumentOutOfRangeException(label, value, $"Rango permitido: {min}–{max}.");
    }
}
