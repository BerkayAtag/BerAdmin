using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using BerAdmin.Core;

namespace BerAdmin.Desktop.Views;

/// <summary>Asks for the name of a file or folder.</summary>
public partial class PromptWindow : Window
{
    public PromptWindow(string title, string question, string name, bool isFile)
    {
        InitializeComponent();
        Title = title;
        Question.Text = question;
        Answer.Text = name;
        // The ending usually stays, so only the part before it is ready to be typed over.
        Loaded += (_, _) => { Answer.Focus(); Answer.Select(0, isFile ? Path.GetFileNameWithoutExtension(name).Length : name.Length); };
        SourceInitialized += (_, _) => Ui.TitleBar(this);
    }

    public string Entered => Answer.Text.Trim();

    /// <returns>Null when the user has changed their mind.</returns>
    public static string? Ask(Window? owner, string title, string question, string name = "", bool isFile = false)
    {
        var window = new PromptWindow(title, question, name, isFile) { Owner = owner };
        return window.ShowDialog() == true ? window.Entered : null;
    }

    private void AnswerChanged(object sender, TextChangedEventArgs e)
    {
        Accept.IsEnabled = RemotePath.IsName(Entered);
        Problem.Text = Entered.Length > 0 && !Accept.IsEnabled ? App.Text("FileNameInvalid") : "";
    }

    private void AcceptClick(object sender, RoutedEventArgs e) => DialogResult = true;
}
