using System;
using System.Windows;
using System.Windows.Automation;

namespace BerAdmin.Desktop.Views;

/// <summary>The window of a pane that was taken out of the main window. Closing it closes the pane.</summary>
public partial class PaneWindow : Window
{
    private Pane? pane;

    /// <summary>Replaced in checks, where nobody answers a question.</summary>
    internal static Func<Window, string, bool> Confirm { get; set; } = (owner, message) => Ui.Confirm(owner, "BerAdmin", message);

    internal PaneWindow(Pane content)
    {
        InitializeComponent();
        pane = content;
        var (usual, least) = content.Room;
        (Width, Height, MinWidth, MinHeight) = (usual.Width, usual.Height, least.Width, least.Height);
        AutomationProperties.SetAutomationId(this, "Window_" + AutomationProperties.GetAutomationId(content));
        content.Own = this;
        content.Changed += Render;
        content.Closed += Close;
        content.Stand(PanePlace.Window);
        Place.Child = content;
        Render();
        SourceInitialized += (_, _) => Ui.TitleBar(this);
        Activated += (_, _) => pane?.Enter();
        // A command line shows by itself what it is at. A script that runs looks like one that has ended.
        Closing += (_, e) => e.Cancel = pane is { IsClosed: false, IsLive: true, AsksFirst: true, IsSession: false } && !Confirm(this, string.Format(App.Text("CloseWithRunning"), pane.Caption));
        Closed += (_, _) => Empty()?.Close();
    }

    private void Render() => Title = pane?.Title ?? "";

    /// <summary>Gives the pane away, which goes on elsewhere.</summary>
    internal Pane? Empty()
    {
        if (pane is not { } content) return null;
        pane = null;
        content.Changed -= Render;
        content.Closed -= Close;
        content.Own = null;
        Place.Child = null;
        return content;
    }
}
