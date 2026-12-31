using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms.Integration;
using System.Windows.Media;
using System.Windows.Threading;
using BerAdmin.Core;
using Microsoft.CSharp.RuntimeBinder;

namespace BerAdmin.Desktop.Views;

/// <summary>The desktop of the connected computer, signed in with the chosen account.</summary>
public partial class RemoteDesktopPane : Pane, IRemoteDesktopEvents
{
    private readonly IConnectedComputer computer;
    private readonly Launch launch;
    private readonly Button again, full;
    private readonly DispatcherTimer resized, watch;
    private RemoteDesktopControl? control;
    private bool started, live;

    internal RemoteDesktopPane(IConnectedComputer computer)
    {
        this.computer = computer;
        InitializeComponent();
        Begin(Bar, computer, "RemoteDesktop");
        launch = new(Bar.Note);
        again = Bar.Add("TerminalAgain", Start);
        full = Bar.Add("RdpFullScreen", () => Try(client => client.FullScreen = true));
        Bar.Add("OpenNative", async () => await launch.RunAsync(computer, HandoffKind.Rdp, Kind));
        // The other computer's screen changes its size once this one has stopped changing.
        resized = new DispatcherTimer(TimeSpan.FromMilliseconds(400), DispatcherPriority.Background, (_, _) => Fit(), Dispatcher) { IsEnabled = false };
        watch = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => Watch(), Dispatcher) { IsEnabled = false };
        Place.SizeChanged += (_, _) => { if (IsLive) { resized.Stop(); resized.Start(); } };
        // Also when it moves to another window, where the connection goes on.
        Loaded += (_, _) =>
        {
            if (started) return;
            started = true;
            Dispatcher.BeginInvoke(() => { if (!IsClosed) Start(); }, DispatcherPriority.Input);
        };
    }

    private protected override void Stop()
    {
        launch.Stop();
        End();
    }

    private static string Kind => App.Text("RdpClient");
    private protected override string Named => Kind;
    internal override (Size Usual, Size Least) Room => (new(1320, 860), new(560, 400));
    internal override bool IsSession => true;
    /// <summary>A connection is open or being opened.</summary>
    public override bool IsLive => live;
    private bool Live { set { live = value; Tell(); } }
    internal RemoteDesktopControl? Control => control;
    /// <summary>For checks: what it said last.</summary>
    internal string Said { get; private set; } = "";

    private void Start()
    {
        End();
        again.Visibility = Visibility.Collapsed;
        full.Visibility = Visibility.Visible;
        Say(App.Text("RdpOpening"), "Warn");
        try
        {
            control = RemoteDesktopControl.Create();
            control.Listener = this;
            // It gets its window, and with it its interface, as part of this one.
            Place.Child = new WindowsFormsHost { Child = control };
            Place.UpdateLayout();
            control.CreateControl();
            var client = control.Client;
            var (width, height) = Pixels();
            client.Server = computer.Endpoint.Fqdn;
            client.DesktopWidth = width;
            client.DesktopHeight = height;
            client.ColorDepth = 32;
            var settings = client.AdvancedSettings9;
            settings.EnableCredSspSupport = true;
            // Asks before going on when the other computer cannot prove who it is.
            settings.AuthenticationLevel = 2;
            settings.SmartSizing = true;
            settings.EnableAutoReconnect = true;
            settings.RedirectClipboard = true;
            computer.HandSignIn((domain, user, secret) =>
            {
                // An account written as user@domain carries its domain itself.
                client.Domain = domain;
                client.UserName = user;
                settings.ClearTextPassword = secret;
            });
            client.Connect();
            Live = true;
            if (!control.Listens) watch.Start();
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or RuntimeBinderException or RemoteFailure or ArgumentException or TypeLoadException)
        {
            Ended(e is RemoteFailure failure ? failure.Text : string.Format(App.Text("RdpNoControl"), e.HResult & 0xffff, e.Message));
        }
    }

    private void End()
    {
        resized.Stop();
        watch.Stop();
        Live = false;
        if (control is null) return;
        var old = control;
        control = null;
        old.Listener = null;
        try { if ((int)old.Client.Connected != 0) old.Client.Disconnect(); }
        catch (Exception e) when (e is COMException or RuntimeBinderException or InvalidOperationException or NullReferenceException) { /* It never got that far. */ }
        if (Place.Child is WindowsFormsHost host)
        {
            Place.Child = null;
            host.Dispose();
        }
        old.Dispose();
    }

    private void Try(Action<dynamic> what)
    {
        try { if (control is { } on) what(on.Client); }
        // Older versions of the control lack some of it.
        catch (Exception e) when (e is COMException or RuntimeBinderException or InvalidOperationException) { }
    }

    /// <summary>What there is room for, in pixels and as Remote Desktop takes it: an even width, within its limits.</summary>
    private (int Width, int Height) Pixels()
    {
        var scale = VisualTreeHelper.GetDpi(this);
        int Side(double length, double factor) => Math.Clamp((int)Math.Round(length * factor), 200, 8192);
        return (Side(Place.ActualWidth - 2, scale.DpiScaleX) & ~1, Side(Place.ActualHeight - 2, scale.DpiScaleY));
    }

    private void Fit()
    {
        resized.Stop();
        var (width, height) = Pixels();
        var scale = (uint)Math.Clamp(Math.Round(VisualTreeHelper.GetDpi(this).DpiScaleX * 100), 100, 500);
        // Where the target cannot do that, the picture is scaled instead.
        Try(client => client.UpdateSessionDisplaySettings((uint)width, (uint)height, (uint)width, (uint)height, 0u, scale, 100u));
    }

    private void Watch() => Try(client => { if (IsLive && (int)client.Connected == 0) OnDisconnected(0); });

    private void Say(string text, string light)
    {
        Said = text;
        Bar.Say(text, light);
    }

    private void Ended(string why)
    {
        Record(why);
        Live = false;
        watch.Stop();
        Place.Child = new TextBlock { Text = why, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(30), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("ConsoleText") };
        Said = why;
        Bar.Say("", "Bad");
        full.Visibility = Visibility.Collapsed;
        again.Visibility = Visibility.Visible;
    }

    private void Record(string text) => App.Log.Add(new(DateTimeOffset.Now, Titles.On(Kind, computer), "", text, ""));

    // ----- What the control reports. It must not be taken apart while it is still speaking.

    public void OnConnected() => Dispatcher.BeginInvoke(() => { if (IsLive) Say(App.Text("RdpSigningIn"), "Warn"); });
    public void OnLoginComplete() => Dispatcher.BeginInvoke(() =>
    {
        if (!IsLive) return;
        Say("", "Good");
        Record(App.Text("RdpOpen"));
        control?.Focus();
    });

    public void OnDisconnected(int reason)
    {
        var why = "";
        Try(client => why = ((string)client.GetErrorDescription((uint)reason, (uint)(int)client.ExtendedDisconnectReason)).Trim());
        Dispatcher.BeginInvoke(() =>
        {
            if (IsClosed || !IsLive) return;
            // 1 and 2: somebody signed out or closed the session on purpose.
            if (reason is 1 or 2) { Record(App.Text("RdpEnded")); Close(); return; }
            End();
            Ended(string.Format(App.Text("RdpClosed"), reason, why));
        });
    }

    public void OnFatalError(int code) => Dispatcher.BeginInvoke(() =>
    {
        if (IsClosed || !IsLive) return;
        End();
        Ended(string.Format(App.Text("RdpClosed"), code, ""));
    });
}
