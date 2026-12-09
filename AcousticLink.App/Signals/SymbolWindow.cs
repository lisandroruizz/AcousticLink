namespace AcousticLink.App.Signals;

public enum SymbolWindow { Central60 = 60, Central40 = 40, Central80 = 80 }

internal static class SymbolWindows
{
    public static int CalibrationSampleCount(SymbolWindow window, int sampleRate, TransmissionTiming timing) =>
        window == SymbolWindow.Central40 && timing.Profile == TransmissionProfile.Standard
            ? (int)Math.Ceiling(sampleRate / 25d)
            : (int)Math.Round(sampleRate * timing.SymbolSeconds * ((int)window / 100d));

    public static int SelectionIndex(SymbolWindow window) => window switch
    {
        SymbolWindow.Central40 => 1,
        SymbolWindow.Central80 => 2,
        _ => 0
    };

    public static SymbolWindow FromSelection(int index) => index switch
    {
        1 => SymbolWindow.Central40,
        2 => SymbolWindow.Central80,
        _ => SymbolWindow.Central60
    };

    public static (int Start, int Length) Bounds(SymbolWindow window, int sampleRate, double origin, double step, int index)
    {
        var (left, right) = window switch
        {
            SymbolWindow.Central40 => (0.3, 0.7),
            SymbolWindow.Central80 => (0.1, 0.9),
            _ => (0.2, 0.8)
        };
        int start = (int)Math.Round(origin + (index + left) * step);
        int end = (int)Math.Round(origin + (index + right) * step);
        int length = end - start;
        // Conserva el mínimo de 40 ms incluso cuando los extremos redondean hacia dentro.
        if (window == SymbolWindow.Central40)
            length = Math.Max(length, (int)Math.Ceiling(sampleRate / 25d));
        return (start, length);
    }
}
