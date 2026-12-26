using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Terramap.Core.Saves;

namespace Terramap.Gui;

public partial class WorldPickerWindow : Window
{
    private readonly Func<WorldSearchResult> _searcher;
    private string? _lastSelectedPath;

    public WorldSaveCandidate? SelectedWorld { get; private set; }
    public bool BrowseRequested { get; private set; }
    public WorldSearchResult SearchResult { get; private set; } = new([], [], []);
    public IReadOnlyList<WorldSaveCandidate> Candidates => SearchResult.Worlds;
    public bool EmptyStateVisible => EmptyPanel.Visibility == Visibility.Visible;
    public string Summary => SummaryText.Text;

    public WorldPickerWindow(Func<WorldSearchResult> searcher)
    {
        _searcher = searcher;
        InitializeComponent();
        RefreshWorlds();
    }

    private void RefreshWorlds()
    {
        string? previousPath = (WorldList.SelectedItem as WorldSaveCandidate)?.FilePath
                               ?? _lastSelectedPath;
        _lastSelectedPath = previousPath;
        SearchResult = _searcher();
        WorldList.ItemsSource = SearchResult.Worlds;

        bool empty = SearchResult.Worlds.Count == 0;
        EmptyPanel.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        WorldList.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        SummaryText.Text = SearchResult.Roots.Count == 0
            ? "没有发现常见的 Terraria 存档目录。"
            : $"检查了 {SearchResult.Roots.Count} 个已知位置，找到 {SearchResult.Worlds.Count} 个 .wld 文件（按修改时间从新到旧）。";

        if (previousPath is not null)
        {
            WorldSaveCandidate? previous = SearchResult.Worlds.FirstOrDefault(
                candidate => string.Equals(candidate.FilePath, previousPath,
                    StringComparison.OrdinalIgnoreCase));
            if (previous is not null) WorldList.SelectedItem = previous;
        }

        OpenButton.IsEnabled = WorldList.SelectedItem is WorldSaveCandidate;
    }

    private void OnRefreshClick(object sender, RoutedEventArgs e) => RefreshWorlds();

    private void OnWorldSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        OpenButton.IsEnabled = WorldList.SelectedItem is WorldSaveCandidate;
        if (WorldList.SelectedItem is WorldSaveCandidate selected)
            _lastSelectedPath = selected.FilePath;
    }

    private void OnWorldDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
            ConfirmSelection();
    }

    private void OnOpenSelectedClick(object sender, RoutedEventArgs e) => ConfirmSelection();

    private void ConfirmSelection()
    {
        if (WorldList.SelectedItem is not WorldSaveCandidate selected) return;
        SelectedWorld = selected;
        DialogResult = true;
    }

    private void OnBrowseClick(object sender, RoutedEventArgs e)
    {
        BrowseRequested = true;
        DialogResult = false;
    }

    public async Task CaptureClientToPngAsync(string path)
    {
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        UpdateLayout();
        DpiScale dpi = VisualTreeHelper.GetDpi(RootLayout);
        int pixelWidth = Math.Max(1, (int)Math.Ceiling(RootLayout.ActualWidth * dpi.DpiScaleX));
        int pixelHeight = Math.Max(1, (int)Math.Ceiling(RootLayout.ActualHeight * dpi.DpiScaleY));
        var bitmap = new RenderTargetBitmap(pixelWidth, pixelHeight, 96 * dpi.DpiScaleX,
            96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
        bitmap.Render(RootLayout);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        encoder.Save(stream);
    }
}
