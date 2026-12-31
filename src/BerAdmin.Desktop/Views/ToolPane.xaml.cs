using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using BerAdmin.Core;

namespace BerAdmin.Desktop.Views;

/// <summary>Part of a tool that works through the connection.</summary>
internal interface IToolPanel
{
    /// <summary>Something is being changed or copied, which would be cut short.</summary>
    bool Busy { get; }
    event Action? BusyChanged;
    /// <summary>For good: the tool is closing.</summary>
    void Stop();
}

/// <summary>One tool. A tool of several parts lists them on the left, as Computer Management does.</summary>
public partial class ToolPane : Pane
{
    private readonly IConnectedComputer computer;
    private readonly TargetTool tool;
    private readonly Launch launch;
    private readonly Dictionary<ToolView, UserControl> panels = [];

    internal ToolPane(IConnectedComputer computer, TargetTool tool)
    {
        (this.computer, this.tool) = (computer, tool);
        InitializeComponent();
        Begin(Bar, computer, "Tool_" + tool.Id);
        launch = new(Bar.Note);
        if (computer.IsHere ? Toolbox.Tools.Any(t => t.Id == tool.Id) : tool.Console is not null)
            Native = Bar.Add("OpenNative", async () => await OpenNativeAsync());
        if (tool.Views.Length > 1)
        {
            Side.Visibility = Visibility.Visible;
            foreach (var view in tool.Views)
            {
                var choice = new RadioButton { GroupName = "Views", Tag = Sign(view) };
                choice.SetResourceReference(StyleProperty, "Nav");
                choice.SetResourceReference(ContentControl.ContentProperty, view.Name);
                AutomationProperties.SetAutomationId(choice, "View_" + (view.List ?? view.Panel.ToString()));
                choice.Checked += (_, _) => _ = ShowAsync(view);
                Choices.Children.Add(choice);
            }
        }
        Loaded += (_, _) => { if (Current is null) Ready = tool.Views.Length > 1 ? Choose(tool.Views[0]) : ShowAsync(tool.Views[0]); };
    }

    private protected override void Stop()
    {
        launch.Stop();
        foreach (var panel in panels.Values) ((IToolPanel)panel).Stop();
    }

    private protected override string Named => App.Text("Tool_" + tool.Id);
    public override bool IsLive => panels.Values.Any(p => ((IToolPanel)p).Busy);
    internal override bool AsksFirst => Current is ScriptPanel;
    // The place in the script and what it has printed are still there when the user comes back.
    internal override bool Keeps => IsLive || Current is ScriptPanel { IsUsed: true };
    internal override void Enter() { if (Where == PanePlace.Page) (Current as ScriptPanel)?.Enter(); }

    internal override void Stand(PanePlace where)
    {
        base.Stand(where);
        Head();
    }

    /// <summary>In the main window the bar already says what a tool of one part shows.</summary>
    private void Head()
    {
        var said = Where == PanePlace.Page && tool.Views.Length == 1;
        var heading = Current switch { ListPanel list => list.Heading, EventsPanel events => events.List.Heading, FilesPanel files => files.Heading, ResourcePanel usage => usage.Heading, ScriptPanel script => script.Heading, _ => null };
        if (heading is not null) heading.Visibility = said ? Visibility.Collapsed : Visibility.Visible;
        // The drives take the place of the name.
        if (Current is FilesPanel { Drives: var drives }) { DockPanel.SetDock(drives, said ? Dock.Left : Dock.Right); drives.Margin = new Thickness(said ? -8 : 0, 0, 0, 0); }
    }

    internal TargetTool Tool => tool;
    /// <summary>The part that is shown now.</summary>
    internal UserControl? Current { get; private set; }
    /// <summary>For checks: the first part has been read.</summary>
    internal Task Ready { get; private set; } = Task.CompletedTask;
    internal Button? Native { get; }

    private Task reading = Task.CompletedTask;

    /// <summary>Shows a part, as a click on its name does.</summary>
    internal Task Choose(ToolView view)
    {
        ((RadioButton)Choices.Children[Array.IndexOf(tool.Views, view)]).IsChecked = true;
        return reading;
    }

    private Task ShowAsync(ToolView view)
    {
        var fresh = !panels.TryGetValue(view, out var panel);
        if (fresh)
        {
            panel = panels[view] = view.Panel switch
            {
                ToolPanel.Files => new FilesPanel(), ToolPanel.Resources => new ResourcePanel(), ToolPanel.Events => new EventsPanel(),
                ToolPanel.Registry => new RegistryPanel(), ToolPanel.Script => new ScriptPanel(), _ => new ListPanel()
            };
            ((IToolPanel)panel).BusyChanged += Tell;
            Place.Children.Add(panel);
        }
        Current = panel;
        Head();
        foreach (UIElement one in Place.Children) one.Visibility = one == panel ? Visibility.Visible : Visibility.Collapsed;
        // What was read once stays until somebody asks for it again.
        return reading = !fresh ? Task.CompletedTask : panel switch
        {
            ListPanel list => list.OpenAsync(computer, view.Name, TargetLists.Get(view.List!)),
            FilesPanel files => files.OpenAsync(computer),
            ResourcePanel usage => usage.Open(computer),
            EventsPanel events => events.OpenAsync(computer),
            RegistryPanel registry => registry.OpenAsync(computer),
            ScriptPanel script => script.Open(computer),
            _ => Task.CompletedTask
        };
    }

    private static string Sign(ToolView view) => view.Panel switch
    {
        ToolPanel.Events => "\uE7BA", ToolPanel.Resources => "\uE9D9",
        _ => view.List switch
        {
            "Tasks" => "\uE823", "Shares" => "\uE8F0", "ShareSessions" => "\uE77B", "OpenFiles" => "\uE8E5", "Users" => "\uE77B", "Groups" => "\uE716", "Devices" => "\uE772",
            "Disks" => "\uEDA2", "Services" => "\uE713", "System" => "\uE946", "Memory" => "\uE950", "Displays" => "\uE7F4", "Adapters" => "\uE968", "Printers" => "\uE749",
            "Drivers" => "\uE964", "Processes" => "\uE9D9", "Startup" => "\uE768", "Variables" => "\uE943", "Updates" => "\uE895", "UserPolicies" => "\uE77B", "PolicyObjects" => "\uE8F1",
            _ => "\uE8A5"
        }
    };

    /// <summary>Windows' own window for the same work, for what this one does not do.</summary>
    internal async Task OpenNativeAsync()
    {
        var name = App.Text("Tool_" + tool.Id);
        if (computer.IsHere) await LaunchHereAsync(computer, Toolbox.Tools.First(t => t.Id == tool.Id), text => Bar.Say(text));
        else await launch.RunAsync(computer, tool.Console!.Value, name);
    }

    /// <param name="here">This computer, as somebody.</param>
    internal static async Task LaunchHereAsync(IConnectedComputer here, LocalTool own, Action<string> say)
    {
        var name = App.Text("Tool_" + own.Id);
        string outcome;
        try
        {
            await here.OpenAsync(own, CancellationToken.None);
            outcome = App.Text("ClientStarted");
        }
        catch (Win32Exception e)
        {
            // Some editions do not include every console (for example Group Policy on Home).
            outcome = e.NativeErrorCode == 1223 ? App.Text("OutcomeCanceled") : LocalPolicy.Refuses(e) ? LocalPolicy.Failure(e, own.Program).Text : App.Text("ClientFailed");
        }
        catch (Exception e) when (ConnectedComputerExtensions.IsExpected(e)) { outcome = ConnectedComputerExtensions.Explain(e); }
        say(name + ": " + outcome);
        App.Log.Add(new(DateTimeOffset.Now, Titles.On(name, here is LocalComputer ? null : here), own.Argument ?? own.Program, outcome, ""));
    }
}
