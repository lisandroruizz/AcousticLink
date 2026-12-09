using AcousticLink.App.Signals;

namespace AcousticLink.App.Experiments;

public sealed record AcousticScenario(string Name, AcousticChannelConfiguration Channel)
{
    public override string ToString() => Name;
}

public static class AcousticScenarioPresets
{
    private static readonly IReadOnlyList<AcousticReflection> Reflections =
        Array.AsReadOnly<AcousticReflection>([new(35, 0.45), new(80, 0.26), new(140, 0.14)]);

    public static IReadOnlyList<AcousticScenario> All { get; } = Array.AsReadOnly<AcousticScenario>([
        new("Canal ideal", new()),
        new("Ruido leve", new() { NoiseKind = AcousticNoiseKind.White, TargetSnrDb = 20 }),
        new("Ruido moderado", new() { NoiseKind = AcousticNoiseKind.White, TargetSnrDb = 10 }),
        new("Ruido intenso", new() { NoiseKind = AcousticNoiseKind.White, TargetSnrDb = 0 }),
        new("Atenuación importante", new() { AttenuationDb = 20, NoiseKind = AcousticNoiseKind.White,
            NoiseLevel = AcousticNoiseLevel.FixedRms, FixedNoiseRms = 0.035, OffsetMs = 37, TrailingMs = 160 }),
        new("Reverberación", new() { Reflections = Reflections, OffsetMs = 37 }),
        new("Murmullo sintético", new() { NoiseKind = AcousticNoiseKind.Murmur, TargetSnrDb = 0, OffsetMs = 37 }),
        new("Aula simulada", new() { AttenuationDb = 12, NoiseKind = AcousticNoiseKind.Murmur,
            NoiseLevel = AcousticNoiseLevel.FixedRms, FixedNoiseRms = 0.05, Reflections = Reflections,
            BandBAttenuationDb = 12, LeadingMs = 100, OffsetMs = 37, TrailingMs = 260 }),
        new("Interferencia sobre portadora", new() { Tones = Array.AsReadOnly<AcousticTone>([new(FdmToneMixer.ChannelABit0Frequency, 0.11, 0, 0, 30000)]) }),
        new("Personalizado", new())
    ]);
}
