using System;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace BerAdmin.Desktop.Views;

public partial class HistoryView : UserControl
{
    public HistoryView()
    {
        InitializeComponent();
        App.Log.Changed += Render;
        App.LanguageChanged += Render;
        Render();
    }

    private static string Build() => App.Log.ToReport(
        App.Text("ReportHeading") + " — " + Environment.MachineName, DateTimeOffset.Now);

    private void Render()
    {
        bool any = App.Log.Entries.Count > 0;
        Save.IsEnabled = CopyReport.IsEnabled = Clear.IsEnabled = any;
        Report.Text = any ? Build() : App.Text("LogEmpty");
        Note.Text = "";
    }

    private void SaveClick(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            FileName = $"BerAdmin-{Environment.MachineName}-{DateTime.Now:yyyyMMdd-HHmm}.txt",
            Filter = "Text|*.txt"
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            File.WriteAllText(dialog.FileName, Build(), new UTF8Encoding(true));
            Note.Text = App.Text("Saved");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Note.Text = App.Text("SaveFailed") + " " + error.Message;
        }
    }

    private void CopyClick(object sender, RoutedEventArgs e) =>
        Note.Text = App.Text(Ui.TryCopy(Build()) ? "Copied" : "CopyFailed");

    private void ClearClick(object sender, RoutedEventArgs e) => App.Log.Clear();
}
