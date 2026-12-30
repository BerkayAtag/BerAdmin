using System;
using System.Windows;
using System.Windows.Automation;

namespace BerAdmin.Desktop.Views;

/// <summary>The window of a pane that was taken out of the main window. Closing it closes the pane.</summary>
public partial class PaneWindow : Window
{
    private Pane? pane;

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
