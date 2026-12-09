namespace AcousticLink.App.Signals;

public enum FdmAmplitudeProfile
{
    Original,
    PrioritizeChannelA,
    ReinforcedBalanced,
    Boosted,
    BoostedChannelA,
    BoostedChannelB
}

public sealed record FdmAmplitudeSetting(FdmAmplitudeProfile Profile, string Name, double ChannelA, double ChannelB)
{
    public string Label => $"{Name} · A={ChannelA:0.###} · B={ChannelB:0.###}";
    public override string ToString() => Label;
}

public static class FdmAmplitudeProfiles
{
    // Límite del control histórico. Su valor máximo usa el perfil a nivel nominal.
    public const double MaximumAmplitude = 0.15;
    public static IReadOnlyList<FdmAmplitudeSetting> All { get; } = Array.AsReadOnly(new[]
    {
        new FdmAmplitudeSetting(FdmAmplitudeProfile.Original, "Original", 0.075, 0.075),
        new FdmAmplitudeSetting(FdmAmplitudeProfile.PrioritizeChannelA, "Priorizar canal A", 0.10, 0.05),
        new FdmAmplitudeSetting(FdmAmplitudeProfile.ReinforcedBalanced, "Equilibrado reforzado", 0.15, 0.15),
        new FdmAmplitudeSetting(FdmAmplitudeProfile.Boosted, "Potenciado", 0.25, 0.25),
        new FdmAmplitudeSetting(FdmAmplitudeProfile.BoostedChannelA, "Potenciado A", 0.30, 0.15),
        new FdmAmplitudeSetting(FdmAmplitudeProfile.BoostedChannelB, "Potenciado B", 0.15, 0.30)
    });

    public static FdmAmplitudeSetting Get(FdmAmplitudeProfile profile) => profile switch
    {
        FdmAmplitudeProfile.Original => All[0],
        FdmAmplitudeProfile.PrioritizeChannelA => All[1],
        FdmAmplitudeProfile.ReinforcedBalanced => All[2],
        FdmAmplitudeProfile.Boosted => All[3],
        FdmAmplitudeProfile.BoostedChannelA => All[4],
        FdmAmplitudeProfile.BoostedChannelB => All[5],
        _ => throw new ArgumentOutOfRangeException(nameof(profile))
    };

    internal static (double A, double B) GetGains(FdmAmplitudeProfile profile, double amplitude)
    {
        if (!double.IsFinite(amplitude) || amplitude < 0 || amplitude > MaximumAmplitude)
            throw new ArgumentOutOfRangeException(nameof(amplitude), "El control de amplitud debe estar entre 0 y 0,15.");
        var setting = Get(profile);
        if (amplitude == MaximumAmplitude) return (setting.ChannelA, setting.ChannelB);
        // Atenuación del perfil antes de modular, conservando el reparto entre canales.
        return (amplitude * (setting.ChannelA / MaximumAmplitude), amplitude * (setting.ChannelB / MaximumAmplitude));
    }
}
