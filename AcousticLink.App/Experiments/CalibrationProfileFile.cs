using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using AcousticLink.App.Signals;

namespace AcousticLink.App.Experiments;

public static class CalibrationProfileFile
{
    private const int Version = 1;
    private const int MaxFileBytes = 256 * 1024;
    private static readonly JsonSerializerOptions Json = new()
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
        WriteIndented = true,
        IgnoreReadOnlyProperties = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    public static void Save(string path, AcousticCalibrationProfile profile)
    {
        var document = new ProfileDocument(Version, profile.Id, profile.CreatedAtUtc, profile.Mode, profile.Origin,
            profile.DeviceId, profile.DeclaredConditions, profile.Timing.Profile, profile.CentralWindow, profile.NoiseLevel,
            profile.ToneLevel, profile.ToneStartSeconds, profile.FullSamples, profile.CentralSamples,
            profile.Carriers.Select(c => new StoredCarrier(c, c.FullThreshold, c.CentralThreshold, c.FullBlocked, c.CentralBlocked)).ToArray());
        Validate(document);
        string file = Path.GetFullPath(path);
        string temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            byte[] data = JsonSerializer.SerializeToUtf8Bytes(document, Json);
            if (data.Length > MaxFileBytes) throw new InvalidDataException("El perfil excede el tamaño admitido.");
            using (var stream = new FileStream(temporary, FileMode.CreateNew)) stream.Write(data);
            File.Move(temporary, file, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    public static AcousticCalibrationProfile Load(string path)
    {
        using var file = File.OpenRead(path);
        if (file.Length is <= 0 or > MaxFileBytes) throw new InvalidDataException("Tamaño de perfil inválido.");
        ProfileDocument document;
        try { document = JsonSerializer.Deserialize<ProfileDocument>(file, Json) ?? throw InvalidProfile(); }
        catch (JsonException ex) { throw new InvalidDataException("El archivo de calibración no contiene un perfil válido.", ex); }
        Validate(document);
        return new(document.Mode, document.Origin, document.DeviceId, document.Noise, document.Carriers.Select(c => c.Calibration).ToArray(),
            document.Tones, document.ToneStartSeconds, document.Window, document.Timing, document.Id, document.CreatedAtUtc,
            document.DeclaredConditions);
    }

    private static void Validate(ProfileDocument document)
    {
        if (document.Version != Version) throw new InvalidDataException("Versión de perfil de calibración no admitida.");
        if (document.Id == Guid.Empty || document.CreatedAtUtc == default || document.CreatedAtUtc.Offset != TimeSpan.Zero ||
            !Enum.IsDefined(document.Mode) || !Enum.IsDefined(document.Origin) || !Enum.IsDefined(document.Timing) ||
            !Enum.IsDefined(document.Window) || document.Mode == CalibrationMode.Bfsk && document.Timing != TransmissionProfile.Standard ||
            document.DeviceId?.Length > 4096 || document.DeclaredConditions?.Length > 4096 ||
            !ValidLevel(document.Noise, 1) || document.Tones is { } tones &&
            (!ValidLevel(tones, double.Epsilon) || tones.SampleRate != document.Noise.SampleRate) ||
            document.ToneStartSeconds is double start && (document.Tones is null || !Nonnegative(start) || start >= document.Tones.DurationSeconds))
            throw InvalidProfile();
        var timing = TransmissionTiming.For(document.Timing);
        int rate = document.Noise.SampleRate;
        int full = (int)Math.Round(rate * timing.SymbolSeconds);
        int central = SymbolWindows.CalibrationSampleCount(document.Window, rate, timing);
        var frequencies = AcousticCalibration.Frequencies(document.Mode);
        if (document.FullSamples != full || document.CentralSamples != central || document.Carriers?.Length != frequencies.Length)
            throw InvalidProfile();
        int noiseSamples = (int)Math.Round(document.Noise.DurationSeconds * rate);
        for (int index = 0; index < frequencies.Length; index++)
        {
            var carrier = document.Carriers[index];
            if (carrier?.Calibration is not { } value || value.Frequency != frequencies[index] ||
                !ValidNoise(value.Full, noiseSamples / full) || !ValidNoise(value.Central, noiseSamples / central) ||
                !ValidResponse(value.Tone, document.ToneStartSeconds.HasValue) ||
                carrier.FullThreshold != value.FullThreshold || carrier.CentralThreshold != value.CentralThreshold ||
                carrier.FullBlocked != value.FullBlocked || carrier.CentralBlocked != value.CentralBlocked)
                throw InvalidProfile();
            var partner = document.Carriers[index ^ 1]?.Calibration?.Tone;
            double? expectedGain = value.Tone is { IsUsable: true } own && partner is { IsUsable: true }
                ? Math.Clamp(Math.Sqrt(own.RelativeResponse / partner.RelativeResponse),
                    AdaptiveCalibration.MinimumPowerGain, AdaptiveCalibration.MaximumPowerGain) : null;
            if (value.PowerGain != expectedGain) throw InvalidProfile();
        }
    }

    private static bool Nonnegative(double value) => double.IsFinite(value) && value >= 0;

    private static bool ValidLevel(CalibrationLevel? level, double minimum) => level is not null &&
        level.SampleRate is > 7400 and <= 768000 && level.DurationSeconds >= minimum && level.DurationSeconds <= 30 &&
        Nonnegative(level.Rms) && Nonnegative(level.Peak) && level.Rms <= level.Peak * (1 + 1e-9) &&
        (level.Rms == 0 ? double.IsNegativeInfinity(level.Dbfs) : double.IsFinite(level.Dbfs));

    private static bool ValidNoise(CarrierNoise? noise, int windows) => noise is not null && noise.WindowCount == windows &&
        noise.ValidWindows >= 0 && noise.ValidWindows <= windows && (!noise.IsUsable || noise.ValidWindows >= .9 * windows) &&
        Nonnegative(noise.Median) && Nonnegative(noise.Mean) && Nonnegative(noise.UpperPercentile) &&
        Nonnegative(noise.MedianAbsoluteDeviation) && noise.PersistentFraction is >= 0 and <= 1 && !string.IsNullOrWhiteSpace(noise.Status);

    private static bool ValidResponse(CarrierResponse? tone, bool located) => tone is null || located &&
        Nonnegative(tone.ObservedEnergy) && Nonnegative(tone.UsefulEnergy) && tone.UsefulEnergy <= tone.ObservedEnergy &&
        Nonnegative(tone.RelativeResponse) && Nonnegative(tone.MedianAbsoluteDeviation) &&
        (!tone.IsUsable || tone.UsefulEnergy >= AdaptiveCalibration.MinimumThreshold && tone.RelativeResponse > 0) &&
        (tone.ObservedToNoise is null || Nonnegative(tone.ObservedToNoise.Value)) && !string.IsNullOrWhiteSpace(tone.Status);

    private static InvalidDataException InvalidProfile() => new("El perfil de calibración contiene metadatos o estadísticas incompatibles.");

    private sealed record StoredCarrier(CarrierCalibration Calibration, double? FullThreshold, double? CentralThreshold,
        bool FullBlocked, bool CentralBlocked);

    private sealed record ProfileDocument(int Version, Guid Id, DateTimeOffset CreatedAtUtc, CalibrationMode Mode,
        CalibrationOrigin Origin, string? DeviceId, string? DeclaredConditions, TransmissionProfile Timing, SymbolWindow Window,
        CalibrationLevel Noise, CalibrationLevel? Tones, double? ToneStartSeconds, int FullSamples, int CentralSamples, StoredCarrier[] Carriers);
}
