using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace BerAdmin.Desktop.Views;

/// <summary>Where a pane stands.</summary>
internal enum PanePlace
{
    /// <summary>Over a page of the main window, with a way back to it.</summary>
    Page,
    /// <summary>Part of a page, beside what has opened it.</summary>
    Beside,
    /// <summary>In a window of its own.</summary>
    Window
}

/// <summary>
/// What BerAdmin opens for a tool, a command or a session. It opens in the main window, and stands in a window of its own
/// once the user takes it out. It is the same pane in both, so nothing is read or started again on the way.
/// </summary>
public abstract class Pane : UserControl
{
    private PaneBar bar = null!;
    private IConnectedComputer computer = null!;

    /// <summary>What it is, without the computer.</summary>
    internal string Caption { get; private set; } = "";
    /// <summary>What it is and on which computer.</summary>
    internal string Title { get; private set; } = "";
    internal PanePlace Where { get; private set; }
    /// <summary>The window it has been taken out into.</summary>
    internal PaneWindow? Own { get; set; }
    internal bool IsClosed { get; private set; }

    /// <summary>Something goes on in it that ends with it.</summary>
    public virtual bool IsLive => false;
    /// <summary>It holds a session in which somebody works, over a connection of its own.</summary>
    internal virtual bool IsSession => false;
    /// <summary>What goes on in it is the user's own work, so nothing that ends it goes on without a question.</summary>
    internal virtual bool AsksFirst => IsSession;
    /// <summary>Going back only puts it out of sight.</summary>
    internal virtual bool Keeps => IsLive;
    /// <summary>The size of a window for it, and the smallest one it can do with.</summary>
    internal virtual (Size Usual, Size Least) Room => (new(1080, 720), new(680, 420));

    /// <summary>Its name has changed, or whether something goes on in it.</summary>
    internal event Action? Changed;
    internal event Action? Closed;
    internal event Action? BackAsked;
    internal event Action? MoveAsked;

    /// <summary>To be called when the parts of the pane are there.</summary>
    private protected void Begin(PaneBar top, IConnectedComputer on, string id)
    {
        (bar, computer) = (top, on);
        AutomationProperties.SetAutomationId(this, id);
        bar.Attach(on);
        bar.BackAsked += () => BackAsked?.Invoke();
        bar.MoveAsked += Move;
        App.LanguageChanged += Rename;
        Rename();
    }

    private protected void Move() => MoveAsked?.Invoke();
    private protected void Tell() => Changed?.Invoke();

    private protected abstract string Named { get; }

    private void Rename()
    {
        Caption = Named;
        Title = Caption + " · " + Titles.Name(computer);
        bar.Heading.Text = Caption;
        Tell();
    }

    /// <summary>Puts on what belongs to a place and off what the place itself says.</summary>
    internal virtual void Stand(PanePlace where)
    {
        Where = where;
        bar.Stand(where, IsSession);
    }

    /// <summary>Its connection has ended, so the main window has no place for it any more.</summary>
    internal void Release() => bar.Move.Visibility = Visibility.Collapsed;

    /// <summary>It has come to the front.</summary>
    internal virtual void Enter() { }

    /// <summary>For good: what goes on in it ends.</summary>
    public void Close()
    {
        if (IsClosed) return;
        IsClosed = true;
        App.LanguageChanged -= Rename;
        bar.Detach();
        Stop();
        Closed?.Invoke();
    }

    private protected abstract void Stop();
}
