using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using BerAdmin.Core;

namespace BerAdmin.Desktop.Views;

public partial class CommandsView : UserControl
{
    private CommandCategory? category;
    private Scenario? scenario;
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

    /// <summary>The computer the commands run on; null for this one.</summary>
    internal void Attach(IConnectedComputer? next)
    {
        computer = next;
        Output.Clear();
        ((RadioButton)Categories.Children[0]).IsChecked = true;
        Search.Text = "";
        Render();
    }

    public void Stop() => Output.Stop();

    private CommandPlan Plan(ReadyCommand command) => computer is null ? command.Plan() : command.TargetPlan();

    /// <summary>Starts one command that was chosen on another page. It asks first, as always, when it changes something.</summary>
    public async void Run(string id) => await Output.RunAsync(Plan(Toolbox.Command(id)), computer);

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
        var run = Ui.Button("Run", async (_, _) => await Output.RunAsync(plan, computer), primary: true);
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
