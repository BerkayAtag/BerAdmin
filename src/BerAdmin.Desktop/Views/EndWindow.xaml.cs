using System.Windows;

namespace BerAdmin.Desktop.Views;

/// <summary>
/// Asks before processes are ended. A program that runs as several processes can be ended as a whole: Windows gives a
/// browser or an office program that has lost one of them a new one.
/// </summary>
public partial class EndWindow : Window
{
    private readonly int id;
    private readonly int[] same;
    private int[] chosen = [];

    /// <param name="same">Every process of the program, the chosen one among them.</param>
    public EndWindow(string name, int id, int[] same, string computer)
    {
        InitializeComponent();
        (this.id, this.same) = (id, same);
        var count = same.Length;
        Question.Text = string.Format(App.Text(count > 1 ? "EndProgramConfirm" : "EndProcessConfirm"), name, id, computer, count);
        All.Content = count > 1 ? string.Format(App.Text("EndAll"), count) : App.Text("EndProcess");
        One.Content = string.Format(App.Text("EndOne"), id);
        One.Visibility = count > 1 ? Visibility.Visible : Visibility.Collapsed;
        Loaded += (_, _) => Cancel.Focus();
        SourceInitialized += (_, _) => Ui.TitleBar(this);
    }

    /// <returns>The processes to end; none when the user has changed their mind.</returns>
    public static int[] Ask(Window? owner, string name, int id, int[] same, string computer)
    {
        var window = new EndWindow(name, id, same, computer) { Owner = owner };
        window.ShowDialog();
        return window.chosen;
    }

    private void AllClick(object sender, RoutedEventArgs e) => Finish(same);
    private void OneClick(object sender, RoutedEventArgs e) => Finish([id]);

    private void Finish(int[] ids)
    {
        chosen = ids;
        DialogResult = true;
    }
}
