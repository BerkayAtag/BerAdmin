using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using BerAdmin.Core;

namespace BerAdmin.Desktop.Views;

/// <summary>The tools, each of which opens in a window of its own.</summary>
public partial class ToolsView : UserControl
{
    private readonly Launch launch;
    private Desk? desk;

    public ToolsView()
    {
        InitializeComponent();
        launch = new(Note);
    }

    /// <summary>What is offered: everything for a target, and for this computer what Windows itself has a tool for.</summary>
    internal static TargetTool[] Offered(bool here) => Toolbox.TargetTools.Where(t => !here || Toolbox.Tools.Any(own => own.Id == t.Id)).ToArray();

    internal void Attach(Desk next)
    {
        desk = next;
        Note.Visibility = Visibility.Collapsed;
        Help.SetResourceReference(TextBlock.TextProperty, next.Target is null ? "ToolsHelp" : "ToolsHelpRemote");
        Tiles.Children.Clear();
        foreach (var tool in Offered(next.Target is null)) Tiles.Children.Add(Tile(tool.Id, () => Open(tool)));
    }

    public void Stop() => launch.Stop();

    private static Button Tile(string id, Action open)
    {
        var panel = new StackPanel();
        panel.Children.Add(Ui.Text("Tool_" + id, "CardTitle", new Thickness(0, 0, 0, 2)));
        panel.Children.Add(Ui.Text("Tool_" + id + "_Desc", "Caption"));
        var button = new Button
        {
            Content = panel, HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(14, 12, 14, 12), Margin = new Thickness(0, 0, 10, 10)
        };
        button.SetResourceReference(BackgroundProperty, "Surface");
        button.SetResourceReference(AutomationProperties.NameProperty, "Tool_" + id);
        AutomationProperties.SetAutomationId(button, "Open_" + id);
        button.Click += (_, _) => open();
        return button;
    }

    private async void Open(TargetTool tool)
    {
        if (desk is null) return;
        if (tool.Command is { } command) desk.Run(Toolbox.Command(command), desk.Target is null ? Toolbox.Tools.FirstOrDefault(t => t.Id == tool.Id) : null);
        else if (tool.Views.Length > 0) desk.Open(tool);
        // Windows does not let this one into another program's window.
        else if (desk.Target is { } target) await launch.RunAsync(target, tool.Console!.Value, App.Text("Tool_" + tool.Id));
    }
}
