using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using BerAdmin.Core;

namespace BerAdmin.Desktop.Views;

public partial class ToolsView : UserControl
{
    private readonly Launch launch;
    private IConnectedComputer? computer;
    /// <summary>A tool whose work a ready command does.</summary>
    public event Action<string>? CommandRequested;

    public ToolsView()
    {
        InitializeComponent();
        launch = new(Note);
        List.Closed += () => Show(Overview);
        Files.Closed += () => Show(Overview);
        Usage.Closed += () => Show(Overview);
    }

    internal void Attach(IConnectedComputer? next)
    {
        computer = next;
        Show(Overview);
        Note.Visibility = Visibility.Collapsed;
        Help.SetResourceReference(TextBlock.TextProperty, next is null ? "ToolsHelp" : "ToolsHelpRemote");
        Groups.Children.Clear();
        if (next is null) { Group(null, Toolbox.Tools.Select(t => Tile(t.Id, t.Argument ?? t.Program, () => Open(t)))); return; }
        Group("ToolsLists", Toolbox.TargetTools.Where(t => t.Console is null).Select(t => Tile(t.Id, null, () => Open(next, t))));
        Group("ToolsConsoles", Toolbox.TargetTools.Where(t => t.Console is not null).Select(t => Tile(t.Id, null, () => Open(next, t))));
    }

    public void Stop()
    {
        launch.Stop();
        List.Stop();
        Files.Stop();
        Usage.Stop();
    }

    private void Show(FrameworkElement page)
    {
        foreach (var one in new FrameworkElement[] { Overview, List, Files, Usage }) one.Visibility = one == page ? Visibility.Visible : Visibility.Collapsed;
        if (page != List) List.Stop();
    }

    /// <summary>The drives of the connected computer, from the bar above the pages.</summary>
    internal async void OpenFiles()
    {
        if (computer is null) return;
        Show(Files);
        await Files.OpenAsync(computer);
    }

    private void Group(string? key, IEnumerable<Button> tiles)
    {
        if (key is not null)
        {
            Groups.Children.Add(Ui.Text(key, "CardTitle", new Thickness(0, 4, 0, 2)));
            Groups.Children.Add(Ui.Text(key + "Help", "Caption", new Thickness(0, 0, 0, 10)));
        }
        var grid = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, -10, 12) };
        foreach (var tile in tiles) grid.Children.Add(tile);
        Groups.Children.Add(grid);
    }

    /// <param name="program">Names the program for this computer; a target's tools say what they do there instead.</param>
    private static Button Tile(string id, string? program, Action open)
    {
        var panel = new StackPanel();
        panel.Children.Add(Ui.Text("Tool_" + id, "CardTitle", new Thickness(0, 0, 0, 2)));
        panel.Children.Add(program is null ? Ui.Text("Tool_" + id + "_Desc", "Caption")
            : new TextBlock { Text = program, FontSize = 11, Opacity = 0.65 });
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

    private async void Open(IConnectedComputer target, TargetTool tool)
    {
        if (target != computer) return;
        if (tool.Console is { } console) await launch.RunAsync(target, console, App.Text("Tool_" + tool.Id));
        else if (tool.List is { } list)
        {
            Show(List);
            await List.OpenAsync(target, tool.Id, TargetLists.Get(list));
        }
        else if (tool.Page == TargetPage.Files) OpenFiles();
        else if (tool.Page == TargetPage.Resources)
        {
            Show(Usage);
            Usage.Open(target);
        }
        else CommandRequested?.Invoke(tool.Command!);
    }

    private void Open(LocalTool tool)
    {
        var name = App.Text("Tool_" + tool.Id);
        string outcome;
        try
        {
            CommandRunner.Open(tool);
            outcome = App.Text("ToolStarted");
            Note.Visibility = Visibility.Collapsed;
        }
        catch (Win32Exception e)
        {
            // Some editions do not include every console (for example Group Policy on Home).
            outcome = e.NativeErrorCode == 1223 ? App.Text("OutcomeCanceled") : LocalPolicy.Refuses(e) ? LocalPolicy.Failure(e, tool.Program).Text : App.Text("ClientFailed");
            Note.Text = name + ": " + outcome;
            Note.Visibility = Visibility.Visible;
        }
        App.Log.Add(new(DateTimeOffset.Now, name, tool.Argument ?? tool.Program, outcome, ""));
    }
}
