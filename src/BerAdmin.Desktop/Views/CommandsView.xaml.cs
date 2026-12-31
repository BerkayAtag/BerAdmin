using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using BerAdmin.Core;

namespace BerAdmin.Desktop.Views;

/// <summary>The ready commands, and beside them what the last ones printed.</summary>
public partial class CommandsView : UserControl
{
    private sealed record Choice(string Text, CommandPane Pane);

    private CommandPane? front;
    private bool listing;
    private CommandCategory? category;
    private Scenario? scenario;
    private Desk? desk;
    private IConnectedComputer? computer;

    public CommandsView()
    {
        InitializeComponent();
        Chip("AllCategories", null).IsChecked = true;
        foreach (var value in Enum.GetValues<CommandCategory>().Where(c => c != CommandCategory.RemoteTarget))
            Chip("Cat_" + value, value);
        App.LanguageChanged += Render;
        Render();
    }

    internal void Attach(Desk next)
    {
        (desk, computer) = (next, next.Target);
        next.Changed += Label;
        ((RadioButton)Categories.Children[0]).IsChecked = true;
        Search.Text = "";
        Render();
    }

    /// <summary>The panes beside the commands, the last one that was started first.</summary>
    internal CommandPane[] Beside => Place.Children.OfType<CommandPane>().Reverse().ToArray();
    internal CommandPane? Front => front;

    /// <summary>Shows what a command prints. What the others have printed can still be chosen.</summary>
    internal void Put(CommandPane pane)
    {
        Place.Children.Remove(pane);
        Place.Children.Add(pane);
        pane.Stand(PanePlace.Beside);
        Choose(pane);
    }

    internal void Take(CommandPane pane)
    {
        if (!Place.Children.Contains(pane)) return;
        Place.Children.Remove(pane);
        pane.Visibility = Visibility.Visible;
        Choose(front == pane ? Beside.FirstOrDefault() : front);
    }

    private void Choose(CommandPane? pane)
    {
        front = pane;
        foreach (var one in Beside) one.Visibility = one == pane ? Visibility.Visible : Visibility.Collapsed;
        Idle.Visibility = pane is null ? Visibility.Visible : Visibility.Collapsed;
        Label();
    }

    /// <summary>Names the outputs that can be chosen, and says which commands are still running.</summary>
    private void Label()
    {
        var choices = Beside.Select(p => new Choice(p.IsLive ? p.Caption + " · " + App.Text("OutcomeRunning") : p.Caption, p)).ToArray();
        listing = true;
        Runs.ItemsSource = choices;
        Runs.SelectedItem = choices.FirstOrDefault(c => c.Pane == front);
        Runs.Visibility = choices.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
        listing = false;
    }

    private void RunChosen(object sender, SelectionChangedEventArgs e)
    {
        if (!listing && Runs.SelectedItem is Choice choice) Choose(choice.Pane);
    }

    private CommandPlan Plan(ReadyCommand command) => computer is null ? command.Plan() : command.TargetPlan();

    /// <summary>Shows only the steps of one common support case, in order.</summary>
    public void ShowScenario(string id)
    {
        scenario = Toolbox.Scenarios.First(s => s.Id == id);
        foreach (RadioButton chip in Categories.Children) chip.IsChecked = false;
        category = null;
        Search.Text = "";
        Render();
    }

    private RadioButton Chip(string key, CommandCategory? value)
    {
        var chip = new RadioButton { GroupName = "Category" };
        chip.SetResourceReference(StyleProperty, "Chip");
        chip.SetResourceReference(ContentControl.ContentProperty, key);
        chip.Checked += (_, _) =>
        {
            category = value;
            scenario = null;
            Render();
        };
        Categories.Children.Add(chip);
        return chip;
    }

    private void SearchChanged(object sender, TextChangedEventArgs e) => Render();

    private bool Matches(ReadyCommand command)
    {
        var term = Search.Text.Trim();
        if (term.Length == 0) return true;
        var culture = CultureInfo.GetCultureInfo(App.English ? "en-US" : "tr-TR");
        return new[] { App.Text("Cmd_" + command.Id), App.Text("Cmd_" + command.Id + "_Desc"), Plan(command).Display }
            .Any(text => culture.CompareInfo.IndexOf(text, term, CompareOptions.IgnoreCase) >= 0);
    }

    private void Render()
    {
        if (List is null) return;
        Help.Text = computer is null ? App.Text("CommandsHelp")
            : string.Format(App.Text("CommandsHelpRemote"), computer.Snapshot.ComputerName, computer.AccountName);
        List.Children.Clear();
        var commands = scenario is not null
            ? scenario.CommandIds.Select(Toolbox.Command)
            : Toolbox.Commands.Where(c => !c.NeedsTarget && (category is null || c.Category == category));
        if (scenario is not null)
            List.Children.Add(Ui.Text("Scn_" + scenario.Id, "CardTitle"));
        var step = 0;
        foreach (var command in commands.Where(Matches))
            List.Children.Add(Card(command, scenario is null ? null : ++step));
        if (List.Children.Count == 0) List.Children.Add(Ui.Text("NoMatches", "Caption"));
        Scroller.ScrollToTop();
    }

    private Border Card(ReadyCommand command, int? step)
    {
        var plan = Plan(command);
        var panel = new StackPanel();
        var title = Ui.Text("Cmd_" + command.Id, "CardTitle", new Thickness(0, 0, 0, 2));
        if (step is null) panel.Children.Add(title);
        else
        {
            var row = new DockPanel();
            row.Children.Add(new TextBlock { Text = step + ". ", FontSize = 15, FontWeight = FontWeights.SemiBold });
            row.Children.Add(title);
            panel.Children.Add(row);
        }
        panel.Children.Add(Ui.Text("Cmd_" + command.Id + "_Desc", "Caption"));
        var line = new TextBlock
        {
            Text = "> " + plan.Display, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = plan.Display,
            Margin = new Thickness(0, 6, 0, 8), FontSize = 11
        };
        line.SetResourceReference(TextBlock.FontFamilyProperty, "Mono");
        line.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        panel.Children.Add(line);

        var actions = new WrapPanel();
        var run = Ui.Button("Run", (_, _) => desk?.Run(command), primary: true);
        System.Windows.Automation.AutomationProperties.SetAutomationId(run, "Run_" + command.Id);
        actions.Children.Add(run);
        var copy = Ui.Button("Copy", (sender, _) =>
            ((Button)sender).SetResourceReference(ContentControl.ContentProperty, Ui.TryCopy(plan.Display) ? "Copied" : "CopyFailed"));
        actions.Children.Add(copy);
        if (command.NeedsElevation && computer is null) actions.Children.Add(Ui.Badge("BadgeAdmin", "Warn"));
        if (command.ChangesSystem) actions.Children.Add(Ui.Badge("BadgeChanges", "Bad"));
        foreach (var badge in actions.Children.OfType<Border>()) badge.VerticalAlignment = VerticalAlignment.Center;
        panel.Children.Add(actions);

        var card = Ui.Panel(panel);
        card.Padding = new Thickness(14);
        card.Margin = new Thickness(0, 0, 0, 10);
        return card;
    }
}
