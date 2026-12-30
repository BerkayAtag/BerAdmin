using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using BerAdmin.Core;

namespace BerAdmin.Desktop.Views;

/// <summary>One ready command and what it prints.</summary>
public partial class CommandWindow : Window
{
    private readonly IConnectedComputer computer;

    /// <param name="computer">Where it runs.</param>
    /// <param name="own">Windows' own tool for the same work on this computer.</param>
    internal CommandWindow(ReadyCommand command, IConnectedComputer computer, LocalTool? own = null)
    {
        this.computer = computer;
        InitializeComponent();
        Bar.Attach(computer);
        AutomationProperties.SetAutomationId(this, "Command_" + command.Id);
        if (own is not null) Bar.Add("OpenNative", () => ToolWindow.LaunchHere(own, App.Text("Tool_" + own.Id), text => Bar.Say(text)));
        void Render() => Title = App.Text("Cmd_" + command.Id) + " · " + Titles.Name(computer);
        App.LanguageChanged += Render;
        Render();
        SourceInitialized += (_, _) => Ui.TitleBar(this);
        Closed += (_, _) => { App.LanguageChanged -= Render; Bar.Detach(); Output.Stop(); };
    }

    /// <summary>For checks: the command has ended.</summary>
    internal Task Running { get; private set; } = Task.CompletedTask;

    /// <summary>Whether it may run was asked before. See <see cref="OutputPanel.Allowed"/>.</summary>
    internal void Run(CommandPlan plan) => Running = Output.RunAsync(plan, computer.IsHere ? null : computer);
}
