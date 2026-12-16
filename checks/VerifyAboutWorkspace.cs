#:property TargetFramework=net10.0-windows
#:property UseWPF=true
#:property PublishAot=false
#:project ../AcousticLink.App/AcousticLink.App.csproj

using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AcousticLink.App;
using Application = System.Windows.Application;
using NavigationView = Wpf.Ui.Controls.NavigationView;
using NavigationViewItem = Wpf.Ui.Controls.NavigationViewItem;

Exception? failure = null;
var thread = new Thread(() =>
{
    try
    {
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.InitializeComponent();
        var window = new MainWindow { Width = 1366, Height = 768, ShowInTaskbar = false, Left = -10000, Top = -10000 };
        ((CheckBox)window.FindName("AutoListenCheckBox")).IsChecked = false;
        window.Show();
        Settle(window);

        var tabs = (TabControl)window.FindName("MainSectionsTabs");
        var navigation = (NavigationView)window.FindName("WorkspaceNavigation");
        var aboutItem = (NavigationViewItem)navigation.FooterMenuItems[0]!;
        var about = (AboutView)window.FindName("AboutWorkspace");
        var footer = (Border)window.FindName("InstitutionalFooter");
        var manual = (Button)about.FindName("ManualButton");
        var github = (Button)about.FindName("RepositoryButton");
        var availability = (TextBlock)about.FindName("ManualAvailabilityText");
        var scroll = (ScrollViewer)about.FindName("AboutScroll");
        var operationalItems = navigation.MenuItems.OfType<NavigationViewItem>().ToArray();
        var editorA = (TextBox)window.FindName("FdmTextATextBox");
        var editorB = (TextBox)window.FindName("FdmTextBTextBox");
        var receiverPreset = (ComboBox)window.FindName("ReceivePresetCombo");
        editorA.Text = "Texto";
        editorB.Text = "Prueba";
        receiverPreset.SelectedIndex = 1;
        var receiverDetector = (ComboBox)window.FindName("ReceiverDetectionMode");
        var receiverWindow = (ComboBox)window.FindName("ReceiverCentralWindow");
        int detector = receiverDetector.SelectedIndex, centralWindow = receiverWindow.SelectedIndex;

        foreach (var item in operationalItems)
        {
            Open(item);
            var previous = tabs.SelectedItem;
            Open(aboutItem);
            Require(ReferenceEquals(tabs.SelectedContent, about) && aboutItem.IsActive &&
                operationalItems.All(entry => !entry.IsActive), "El pie abre el contenido de Acerca de");
            Open(item);
            Require(ReferenceEquals(tabs.SelectedItem, previous) && item.IsActive && !aboutItem.IsActive &&
                tabs.SelectedIndex.ToString() == item.Tag?.ToString(),
                $"Regreso a {item.Content}: pestaña {((TabItem)tabs.SelectedItem).Header}, selección operativa {item.IsActive}, Acerca de {aboutItem.IsActive}");
        }
        Require(editorA.Text == "Texto" && editorB.Text == "Prueba" && receiverPreset.SelectedIndex == 1 &&
            receiverDetector.SelectedIndex == detector && receiverWindow.SelectedIndex == centralWindow, "Mensajes y ajustes retenidos");

        Open(aboutItem);
        const BindingFlags privateStatic = BindingFlags.NonPublic | BindingFlags.Static;
        string path = Path.Combine(AppContext.BaseDirectory, "Documentation", "Manual_de_usuario_AcousticLink.pdf");
        Require(Equals(typeof(AboutView).GetProperty("ManualPath", privateStatic)!.GetValue(null), path), "Ruta de instalación exacta");
        if (!File.Exists(path))
        {
            Require(!manual.IsEnabled && availability.IsVisible, "Manual ausente");
            string documentation = Path.GetDirectoryName(path)!;
            bool existingDirectory = Directory.Exists(documentation);
            Directory.CreateDirectory(documentation);
            using (File.Open(path, FileMode.CreateNew)) { }
            try
            {
                Open(operationalItems[0]);
                Open(aboutItem);
                Require(manual.IsEnabled && !availability.IsVisible, "Manual local encontrado al volver a Acerca de");
            }
            finally
            {
                File.Delete(path);
                if (!existingDirectory) Directory.Delete(documentation);
            }
            Open(operationalItems[0]);
            Open(aboutItem);
            Require(!manual.IsEnabled && availability.IsVisible, "Se actualiza si se quita el manual");
        }
        else
            Require(manual.IsEnabled && !availability.IsVisible, "Instalación con manual");

        var error = (TextBlock)about.FindName("ExternalOpenError");
        typeof(AboutView).GetMethod("OpenWithShell", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(about,
            [Path.Combine(AppContext.BaseDirectory, Guid.NewGuid() + ".exe"), "Windows no pudo abrir el recurso."]);
        Require(error.IsVisible && error.Text == "Windows no pudo abrir el recurso.", "Error del shell gestionado en la vista");
        error.Visibility = Visibility.Collapsed;

        foreach (var (width, height, paneOpen) in new[] { (1366, 768, true), (820, 600, true), (820, 600, false), (1093, 614, true) })
        {
            window.Width = width;
            window.Height = height;
            navigation.IsPaneOpen = paneOpen;
            Settle(window);
            foreach (var item in operationalItems.Append(aboutItem))
            {
                var icon = item.Icon ?? throw new InvalidOperationException($"Falta el ícono de {item.Content}");
                Point iconOffset = icon.TranslatePoint(new Point(), item);
                Require(icon.IsVisible && iconOffset.X >= 0 && iconOffset.Y >= 0 &&
                    iconOffset.X + icon.ActualWidth <= item.ActualWidth && iconOffset.Y + icon.ActualHeight <= item.ActualHeight,
                    $"Ícono de {item.Content} dentro del área de navegación");
            }
            if (args.Length > 0)
                Snapshot(window, Path.Combine(args[0], $"acerca-de-{width}x{height}-{(paneOpen ? "expandida" : "contraida")}.png"), width, height);
            Require(footer.IsVisible == paneOpen && aboutItem.IsVisible && aboutItem.ActualWidth > 32,
                "Identificación visible solo con panel expandido y acceso inferior disponible");
            double aboutTop = aboutItem.TranslatePoint(new Point(0, 0), window).Y;
            double operationalBottom = operationalItems[^1].TranslatePoint(new Point(0, operationalItems[^1].ActualHeight), window).Y;
            Require(aboutTop > operationalBottom,
                $"Acerca de está separado de la navegación operativa ({width} x {height}, {paneOpen}: {aboutTop} > {operationalBottom})");
            Require(scroll.ExtentWidth <= scroll.ViewportWidth + 1, "Contenido sin desborde horizontal");
            scroll.ScrollToEnd();
            Settle(window);
            foreach (var button in new[] { manual, github })
            {
                Point start = button.TranslatePoint(new Point(0, 0), scroll);
                Require(button.IsVisible && start.X >= -1 && start.Y >= -1 &&
                    start.X + button.ActualWidth <= scroll.ViewportWidth + 1 &&
                    start.Y + button.ActualHeight <= scroll.ViewportHeight + 1, "Botones completos y accesibles");
            }
            scroll.ScrollToTop();
            Settle(window);
        }

        void Open(NavigationViewItem item)
        {
            item.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            window.UpdateLayout();
        }

        window.Close();
        Application.Current.Shutdown();
    }
    catch (Exception ex) { failure = ex; }
});
thread.SetApartmentState(ApartmentState.STA);
thread.Start();
thread.Join();
if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
Console.WriteLine("Acerca de: navegación y estado conservado, panel inferior, ruta del manual, error del shell y disposición WPF: OK");

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static void Settle(Window window)
{
    var frame = new DispatcherFrame();
    var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
    timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
    timer.Start();
    Dispatcher.PushFrame(frame);
    window.UpdateLayout();
}

static void Snapshot(Window window, string path, int width, int height)
{
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
    bitmap.Render(window);
    var encoder = new PngBitmapEncoder();
    encoder.Frames.Add(BitmapFrame.Create(bitmap));
    using var output = File.Create(path);
    encoder.Save(output);
}
