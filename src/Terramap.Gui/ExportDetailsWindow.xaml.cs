using System.Windows;

namespace Terramap.Gui;

public partial class ExportDetailsWindow : Window
{
    public ExportDetailsWindow(string summary, string details)
    {
        InitializeComponent();
        SummaryText.Text = summary;
        DetailsTextBox.Text = details;
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
