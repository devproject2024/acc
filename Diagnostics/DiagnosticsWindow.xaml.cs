using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Threading;
using Microsoft.AspNetCore.Builder;

namespace TradingWorkspace.Diagnostics;

public partial class DiagnosticsWindow : Window
{
    private readonly string key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private readonly DiagnosticEndpoint endpoint;
    private readonly DispatcherTimer refresh = new() { Interval = TimeSpan.FromSeconds(5) };
    private WebApplication? app;
    private string notesStatus = "checking";
    private bool checking;

    public DiagnosticsWindow()
    {
        InitializeComponent();
        endpoint = new DiagnosticEndpoint(key);
        endpoint.Updated += () => Dispatcher.InvokeAsync(UpdateReport);
        Loaded += Start;
        refresh.Tick += async (_, _) => await CheckNotes();
        Closed += async (_, _) =>
        {
            refresh.Stop();
            if (app is not null) await app.DisposeAsync();
        };
    }

    private async void Start(object sender, RoutedEventArgs args)
    {
        try
        {
            app = endpoint.Create();
            await app.StartAsync();
            ConnectionStatus.Text = "Local endpoint ready on 127.0.0.1:43872";
            PairingKey.IsEnabled = true;
        }
        catch (IOException)
        {
            ConnectionStatus.Text = "Could not start the local endpoint. Close any other Diagnostics window and retry.";
        }
        refresh.Start();
        await CheckNotes();
    }

    private async Task CheckNotes()
    {
        if (checking) return;
        checking = true;
        try
        {
            notesStatus = await endpoint.CheckNotes();
            NotesStatus.Text = notesStatus switch
            {
                "ready" => "Windows Notes is reachable and its saved key works.",
                "unreachable" => "Open Trading Workspace to test the Notes bridge.",
                "auth_failed" => "Windows Notes responded, but the saved key was rejected.",
                _ => "Windows Notes check returned " + notesStatus + "."
            };
            UpdateReport();
        }
        finally { checking = false; }
    }

    private void UpdateReport()
    {
        var report = endpoint.Report(notesStatus);
        if (Report.Text != report) Report.Text = report;
    }

    private void CopyKey(object sender, RoutedEventArgs args) => Copy(key, "Diagnostics key copied.");

    private void Copy(string value, string status)
    {
        try { Clipboard.SetText(value); ActionStatus.Text = status; }
        catch (System.Runtime.InteropServices.ExternalException) { ActionStatus.Text = "Clipboard is busy. Try again."; }
    }

}
