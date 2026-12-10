using AcousticLink.App.Signals;

namespace AcousticLink.App.Protocol;

public sealed record RecordedReceptionSettings(bool IsBfsk, FdmSynchronizationCriterion Criterion,
    DetectionSettings Detection, bool Hamming, bool RecoverErasures, bool WavUnconfirmed = false, string? RequestedPreset = null,
    Guid? UnconfirmedCalibrationId = null)
{
    internal FdmFrameSynchronizer CreateFdmSynchronizer() => new(Criterion, new FdmToneDetector(settings: Detection));

    internal BfskToneDetector CreateBfskDetector() => new(settings: Detection);

    public FdmTextReceiveResult Receive(ReadOnlySpan<float> samples, int rate, CancellationToken token = default)
    {
        if (IsBfsk)
            return BfskPresentation.AsSingleChannel(new BfskTextReceiver(CreateBfskDetector())
                .Receive(samples, rate, token, Hamming, RecoverErasures));
        return new FdmTextReceiver(CreateFdmSynchronizer()).Receive(samples, rate, token, Hamming, RecoverErasures);
    }
}
