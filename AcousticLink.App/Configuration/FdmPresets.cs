using AcousticLink.App.Signals;

namespace AcousticLink.App.Configuration;

public sealed record FdmPreset(string Name, TransmissionProfile Timing, FdmAmplitudeProfile Amplitude,
    FdmSynchronizationCriterion Criterion, DetectionMode Detection, SymbolWindow Window, bool Hamming, bool RecoverErasures);

public static class FdmPresets
{
    public static IReadOnlyList<FdmPreset> All { get; } = Array.AsReadOnly(new FdmPreset[]
    {
        new("Estándar", TransmissionProfile.Standard, FdmAmplitudeProfile.Original,
            FdmSynchronizationCriterion.Reference, DetectionMode.Fixed, SymbolWindow.Central60, false, false),
        new("Equilibrado", TransmissionProfile.Standard, FdmAmplitudeProfile.ReinforcedBalanced,
            FdmSynchronizationCriterion.Advanced, DetectionMode.AdaptiveFull, SymbolWindow.Central60, true, true),
        new("Máxima robustez", TransmissionProfile.Robust, FdmAmplitudeProfile.Boosted,
            FdmSynchronizationCriterion.Advanced, DetectionMode.AdaptiveFull, SymbolWindow.Central60, true, true)
    });

    public const string Custom = "Personalizado";
    public static IReadOnlyList<string> Choices { get; } = Array.AsReadOnly(All.Select(p => p.Name).Append(Custom).ToArray());
    public static int CustomIndex => All.Count;

    public static FdmPreset? At(int index) => index >= 0 && index < All.Count ? All[index] : null;

    public static int IndexOf(TransmissionProfile timing, FdmAmplitudeProfile amplitude,
        FdmSynchronizationCriterion criterion, DetectionMode detection, SymbolWindow window, bool hamming, bool recoverErasures)
    {
        for (int i = 0; i < All.Count; i++)
        {
            var preset = All[i];
            if (preset.Timing == timing && preset.Amplitude == amplitude && preset.Criterion == criterion &&
                preset.Detection == detection && preset.Window == window && preset.Hamming == hamming &&
                preset.RecoverErasures == recoverErasures)
                return i;
        }
        return CustomIndex;
    }
}
