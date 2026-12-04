using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using GymProSystem.Components;
using GymProSystem.Services;
using Microsoft.AspNetCore.Components.WebView.WindowsForms;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Web.WebView2.WinForms;
using MudBlazor.Services;

namespace GymProSystem;

public partial class Form1 : Form
{
    public Form1()
    {
        InitializeComponent();

        // Latin digits + Gregorian dates everywhere, even on Arabic (ar-SA) Windows.
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        Text = "نظام إدارة نادي هندسة الأجسام";
        this.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        WindowState = FormWindowState.Maximized;
        MinimumSize = new Size(1100, 700);
        BackColor = Color.FromArgb(13, 15, 18);

        var services = new ServiceCollection();
        services.AddWindowsFormsBlazorWebView();
        services.AddMudServices();
        services.AddSingleton<GymService>();           // swap for an EF Core-backed service later
#if DEBUG
        services.AddBlazorWebViewDeveloperTools();     // F12 / right-click > Inspect while developing
#endif

        var blazorWebView = new BlazorWebView
        {
            Dock = DockStyle.Fill,
            HostPage = @"wwwroot\index.html",
            Services = services.BuildServiceProvider()
        };

        // Keep WebView2 cache in a writable folder (works even if installed under Program Files)
        blazorWebView.WebView.CreationProperties = new CoreWebView2CreationProperties
        {
            UserDataFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "GymProSystem", "WebView2")
        };

        blazorWebView.RootComponents.Add<Main>("#app");
        Controls.Add(blazorWebView);
    }
}