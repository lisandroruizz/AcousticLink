using System.Windows;
using AcousticLink.App.Audio;
using AcousticLink.App.Experiments;
using Microsoft.Win32;

namespace AcousticLink.App;

public partial class MainWindow
{
    private CapturedAudio? calibrationNoiseAudio, calibrationToneAudio;
    private const string CalibrationProfileFilter = "Perfil de calibración (*.json)|*.json";

    private bool CalibrationFileActionsAvailable => !closing && !calibrationBusy && !calibrationEmitting;

    private void RefreshCalibrationFileButtons()
    {
        if (CalibrationSaveNoiseWav is null || CalibrationFileStatus is null) return;
        bool enabled = CalibrationFileActionsAvailable;
        CalibrationSaveNoiseWav.IsEnabled = enabled && calibrationNoiseAudio is not null;
        CalibrationSaveToneWav.IsEnabled = enabled && calibrationToneAudio is not null;
        CalibrationSaveProfile.IsEnabled = enabled && calibrationCandidate is not null;
        CalibrationLoadProfile.IsEnabled = enabled;
        CalibrationSaveNoiseWav.ToolTip = calibrationNoiseAudio is null ? "No hay muestras originales de ruido disponibles." : null;
        CalibrationSaveToneWav.ToolTip = calibrationToneAudio is null ? "No hay muestras originales de tonos disponibles." : null;
    }

    private async void CalibrationSaveNoiseWav_Click(object sender, RoutedEventArgs e) =>
        await SaveCalibrationWavAsync(calibrationNoiseAudio, "ruido-calibracion.wav");

    private async void CalibrationSaveToneWav_Click(object sender, RoutedEventArgs e) =>
        await SaveCalibrationWavAsync(calibrationToneAudio, "tonos-calibracion.wav");

    private async Task SaveCalibrationWavAsync(CapturedAudio? audio, string name)
    {
        if (!CalibrationFileActionsAvailable || audio is null) return;
        var dialog = new SaveFileDialog
        {
            Filter = audio.HasSeparateInputFormat
                ? "WAV de entrada original (*.wav)|*.wav|WAV mono float32 para reanálisis (*.wav)|*.wav"
                : "WAV de calibración (*.wav)|*.wav",
            FileName = name
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            bool original = dialog.FilterIndex == 1;
            await Task.Run(() =>
            {
                if (original) audio.SaveOriginalWav(dialog.FileName);
                else audio.SaveWav(dialog.FileName);
            });
            if (!closing) CalibrationFileStatus.Text = $"WAV guardado: {dialog.FileName}";
        }
        catch (Exception ex) { if (!closing) CalibrationFileStatus.Text = "No se pudo guardar el WAV: " + ex.Message; }
    }

    private async void CalibrationSaveProfile_Click(object sender, RoutedEventArgs e)
    {
        if (!CalibrationFileActionsAvailable || calibrationCandidate is not { } profile) return;
        var dialog = new SaveFileDialog { Filter = CalibrationProfileFilter, FileName = "perfil-calibracion.json" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            await Task.Run(() => CalibrationProfileFile.Save(dialog.FileName, profile));
            if (!closing) CalibrationFileStatus.Text = $"Perfil {profile.Id} guardado. Los WAV se guardan por separado.";
        }
        catch (Exception ex) { if (!closing) CalibrationFileStatus.Text = "No se pudo guardar el perfil: " + ex.Message; }
    }

    private async void CalibrationLoadProfile_Click(object sender, RoutedEventArgs e)
    {
        if (!CalibrationFileActionsAvailable) return;
        var dialog = new OpenFileDialog { Filter = CalibrationProfileFilter };
        if (dialog.ShowDialog(this) != true) return;
        int revision = calibrationRevision;
        try
        {
            var profile = await Task.Run(() => CalibrationProfileFile.Load(dialog.FileName));
            if (CalibrationFileActionsAvailable && revision == calibrationRevision) RestoreCalibrationProfile(profile);
        }
        catch (Exception ex) { if (!closing) CalibrationFileStatus.Text = "No se pudo restaurar el perfil: " + ex.Message; }
    }

    private void RestoreCalibrationProfile(AcousticCalibrationProfile profile)
    {
        InvalidateCalibration("Perfil restaurado. Revisá los datos y elegí cómo aplicarlo.", clearApplied: false);
        ShowCalibrationCandidate(profile);
        CalibrationFileStatus.Text = $"Perfil {profile.Id} restaurado · {profile.Mode}. El archivo contiene estadísticas; los WAV originales se conservan por separado.";
        CalibrationNoiseStepText.Text = "Para medir tonos nuevos, capturá o importá una referencia de ruido.";
        CalibrationToneEmptyText.Text = "Consultá las estadísticas restauradas en el perfil.";
    }
}
