using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using BerAdmin.Core;

namespace BerAdmin.Desktop.Views;

public partial class ToolsView : UserControl
{
    public ToolsView()
    {
        InitializeComponent();
        foreach (var tool in Toolbox.Tools)
        {
            var panel = new StackPanel();
            panel.Children.Add(Ui.Text("Tool_" + tool.Id, "CardTitle", new Thickness(0, 0, 0, 2)));
            panel.Children.Add(new TextBlock { Text = tool.Argument ?? tool.Program, FontSize = 11, Opacity = 0.65 });
            var button = new Button
            {
                Content = panel, HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(14, 12, 14, 12), Margin = new Thickness(0, 0, 10, 10)
            };
            button.SetResourceReference(BackgroundProperty, "Surface");
            button.SetResourceReference(System.Windows.Automation.AutomationProperties.NameProperty, "Tool_" + tool.Id);
            button.Click += (_, _) => Open(tool);
            Tiles.Children.Add(button);
        }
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
            outcome = e.NativeErrorCode == 1223 ? App.Text("OutcomeCanceled") : App.Text("ClientFailed");
            Note.Text = name + ": " + outcome;
            Note.Visibility = Visibility.Visible;
        }
        App.Log.Add(new(DateTimeOffset.Now, name, tool.Argument ?? tool.Program, outcome, ""));
    }
}
