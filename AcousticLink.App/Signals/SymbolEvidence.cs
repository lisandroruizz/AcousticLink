namespace AcousticLink.App.Signals;

public readonly record struct ToneWindow(int SampleRate, int SampleCount, double Frequency0, double Frequency1);

public readonly record struct SymbolEvidence(double Energy0, double Energy1, bool? EnergyAccepted)
{
    public bool HasValidEnergies => double.IsFinite(Energy0) && double.IsFinite(Energy1) && Energy0 >= 0 && Energy1 >= 0;

    public double? TotalEnergy => HasValidEnergies && double.IsFinite(Energy0 + Energy1) ? Energy0 + Energy1 : null;

    public int? CandidateBit => !HasValidEnergies || Energy0 == Energy1 ? null : Energy0 > Energy1 ? 0 : 1;

    // Escalar antes de dividir conserva la simetría aun con energías subnormales.
    // La suma nula y las energías inválidas se tratan aparte, sin epsilon fijo.
    public double? Contrast
    {
        get
        {
            if (!HasValidEnergies) return null;
            double strongest = Math.Max(Energy0, Energy1);
            if (strongest == 0) return 0;
            double zero = Energy0 / strongest;
            double one = Energy1 / strongest;
            return (one - zero) / (one + zero);
        }
    }

    public double? Dominance
    {
        get
        {
            double weakest = Math.Min(Energy0, Energy1);
            if (!HasValidEnergies || weakest == 0) return null;
            double ratio = Math.Max(Energy0, Energy1) / weakest;
            return double.IsFinite(ratio) ? ratio : null;
        }
    }

    public double? SupportFor(int expectedBit)
    {
        if (expectedBit is not (0 or 1)) throw new ArgumentOutOfRangeException(nameof(expectedBit));
        return EnergyAccepted == true && TotalEnergy > 0 ? (expectedBit == 1 ? 1 : -1) * Contrast : null;
    }
}
