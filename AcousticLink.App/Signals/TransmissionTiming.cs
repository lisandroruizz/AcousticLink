namespace AcousticLink.App.Signals;

public enum TransmissionProfile { Standard, Robust }

public sealed class TransmissionTiming
{
    public const double StandardSymbolSeconds = 0.1;
    public const int StandardBufferSeconds = 30;
    public const int RobustBufferSeconds = 60;
    private static readonly TransmissionTiming Standard = new(TransmissionProfile.Standard, 1);
    private static readonly TransmissionTiming Robust = new(TransmissionProfile.Robust, 2);

    private TransmissionTiming(TransmissionProfile profile, int scale) => (Profile, Scale) = (profile, scale);

    public TransmissionProfile Profile { get; }
    public int Scale { get; }
    public double SymbolSeconds => StandardSymbolSeconds * Scale;
    public int BufferSeconds => StandardBufferSeconds * Scale;
    public int WindowMilliseconds(SymbolWindow window) => (int)window * Scale;
    public string Label => Profile == TransmissionProfile.Robust ? "Robusto · 200 ms" : "Estándar · 100 ms";

    public static TransmissionTiming For(TransmissionProfile profile) => profile switch
    {
        TransmissionProfile.Standard => Standard,
        TransmissionProfile.Robust => Robust,
        _ => throw new ArgumentOutOfRangeException(nameof(profile))
    };
}
