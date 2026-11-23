using Desktidy.Services;
using System.IO;
using System.Windows;

namespace Desktidy;

public partial class MainWindow : Window
{
    private readonly Classifier _classifier =
        new(Path.Combine(AppContext.BaseDirectory, "data", "categories.json"));

    public MainWindow()
    {
        InitializeComponent();
        Rescan();
    }

    private void Rescan_Click(object sender, RoutedEventArgs e) => Rescan();

    private void Rescan()
    {
        var items = DesktopScanner.Scan();
        foreach (var i in items) i.Category = _classifier.Classify(i);
        items = items.OrderBy(i => i.Category).ThenBy(i => i.Name).ToList();
        Grid.ItemsSource = items;
        var other = items.Count(i => i.Category == "其他");
        var dump = Environment.GetEnvironmentVariable("DESKTIDY_DUMP");
        if (!string.IsNullOrEmpty(dump))
            File.WriteAllLines(dump, items.Select(i => $"{i.Category}	{i.Name}	{i.Target}"));
        Summary.Text = $"共 {items.Count} 個項目，未分類 {other} 個";
    }
}
