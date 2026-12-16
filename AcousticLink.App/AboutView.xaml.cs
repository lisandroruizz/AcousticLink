using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace AcousticLink.App;

public partial class AboutView : UserControl
{
    private const string RepositoryUrl = "https://github.com/lisandroruizz/AcousticLink";
    private static string ManualPath =>
        Path.Combine(AppContext.BaseDirectory, "Documentation", "Manual_de_usuario_AcousticLink.pdf");

    public AboutView()
    {
        InitializeComponent();
        var assembly = typeof(AboutView).Assembly;
        string? version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        VersionText.Text = $"Versión {version?.Split('+', 2)[0] ?? assembly.GetName().Version?.ToString()}";
        RefreshManualAvailability();
    }

    private void AboutView_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible) RefreshManualAvailability();
    }

    private void RefreshManualAvailability()
    {
        ManualButton.IsEnabled = File.Exists(ManualPath);
        ManualAvailabilityText.Visibility = ManualButton.IsEnabled ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OpenManual_Click(object sender, RoutedEventArgs e)
    {
        RefreshManualAvailability();
        if (ManualButton.IsEnabled)
            OpenWithShell(ManualPath, "Windows no pudo abrir el manual. Compruebe que haya un lector de PDF instalado.");
    }

    private void OpenRepository_Click(object sender, RoutedEventArgs e) =>
        OpenWithShell(RepositoryUrl, "Windows no pudo abrir GitHub. Compruebe el navegador predeterminado.");

    private void OpenWithShell(string target, string errorMessage)
    {
        ExternalOpenError.Visibility = Visibility.Collapsed;
        try
        {
            using var process = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            ExternalOpenError.Text = errorMessage;
            ExternalOpenError.Visibility = Visibility.Visible;
            UIElementAutomationPeer.FromElement(ExternalOpenError)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }
}
