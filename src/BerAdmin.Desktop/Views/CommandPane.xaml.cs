using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using BerAdmin.Core;

namespace BerAdmin.Desktop.Views;

/// <summary>One ready command and what it prints.</summary>
public partial class CommandPane : Pane
{
    private readonly IConnectedComputer computer;
    private readonly ReadyCommand command;

    /// <param name="computer">Where it runs.</param>
    /// <param name="own">Windows' own tool for the same work on this computer.</param>
    internal CommandPane(ReadyCommand command, IConnectedComputer computer, LocalTool? own = null)
    {
        (this.command, this.computer) = (command, computer);
        InitializeComponent();
        Begin(Bar, computer, "Command_" + command.Id);
        if (own is not null) Bar.Add("OpenNative", async () => await ToolPane.LaunchHereAsync(computer, own, text => Bar.Say(text)));
        Output.TakeOut.Click += (_, _) => Move();
        Output.RunningChanged += Tell;
    }

    internal ReadyCommand Command => command;
    private protected override string Named => App.Text("Cmd_" + command.Id);
    public override bool IsLive => Output.IsRunning;
    internal override (Size Usual, Size Least) Room => (new(900, 600), new(480, 300));
    private protected override void Stop() => Output.Stop();

    internal override void Stand(PanePlace where)
    {
        base.Stand(where);
        // Beside the commands there is no bar, so its button stands next to the name.
        Output.TakeOut.Visibility = where == PanePlace.Beside ? Visibility.Visible : Visibility.Collapsed;
        Output.Heading.Visibility = where == PanePlace.Page ? Visibility.Collapsed : Visibility.Visible;
    }

    private CommandPlan? plan;
    /// <summary>Whether this is what runs, or ran last. A connection test can be run against one computer after the other.</summary>
    internal bool Does(CommandPlan other) => plan is not null && plan.Arguments.SequenceEqual(other.Arguments);

    /// <summary>For checks: the command has ended.</summary>
    internal Task Running { get; private set; } = Task.CompletedTask;

    /// <summary>Whether it may run was asked before. See <see cref="OutputPanel.Allowed"/>.</summary>
    internal void Run(CommandPlan plan) => Running = Output.RunAsync(this.plan = plan, computer is LocalComputer ? null : computer);
}
