namespace AcousticLink.App.Signals;

// SplitMix64. Conserva los 32 bits de semilla, incluido el signo.
internal sealed class AcousticRandom(int seed, ulong stream = 0)
{
    private ulong state = ((ulong)(uint)seed << 32) | stream;

    public double NextDouble()
    {
        ulong value = unchecked(state += 0x9E3779B97F4A7C15UL);
        value = unchecked((value ^ (value >> 30)) * 0xBF58476D1CE4E5B9UL);
        value = unchecked((value ^ (value >> 27)) * 0x94D049BB133111EBUL);
        value ^= value >> 31;
        return (value >> 11) * (1.0 / 9007199254740992.0);
    }

    public int Next(int first, int end) => first + (int)(NextDouble() * (end - first));
}
