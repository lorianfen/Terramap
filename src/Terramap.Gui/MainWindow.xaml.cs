using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using SkiaSharp;
using Terramap.Core.Analysis;
using Terramap.Core.Catalogs;
using Terramap.Core.Items;
using Terramap.Core.Model;
using Terramap.Core.Ores;
using Terramap.Core.Parser;
using Terramap.Core.Saves;
using Terramap.Core.Search;
using Terramap.Gui.Controls;
using Terramap.Gui.Services;
using Terramap.Rendering;
using Terramap.Rendering.Textures;

namespace Terramap.Gui;

public partial class MainWindow : Window
{
    // A vanilla 8400x2400 world has 5016 chunks. Keeping decoded chunks for the
    // continuous GUI session avoids re-inflating the whole map on every fit
    // frame and keeps the fit view inside the M2 p95 target.
    private const int GuiTileCacheCapacity = 8192;

    private WorldDocument? _document;
    private TileColorTable? _colors;
    private TerraMapColorProfile? _terraMapProfile;
    private TerrariaTextureSet? _textureSet;
    private TileNameCatalog? _tileNames;
    private TileNamePinyinCatalog? _tilePinyin;
    private TileStyleNameCatalog? _tileStyleNames;
    private DisplayNameCatalog? _displayNames;
    private ItemNameCatalog? _itemNames;
    private ItemLocationResult? _location;
    private ChestItemIndex? _chestItemIndex;
    private readonly Dictionary<int, (int X, int Y)[]> _searchTilePositions = [];
    private IReadOnlyList<SearchResultRow> _searchResults = [];
    private int _searchResultIndex = -1;
    private int _searchOccurrenceIndex = -1;
    private IReadOnlyList<(int X, int Y)> _searchOccurrences = [];
    private bool _searchOccurrencesLimited;
    private bool _searchSelectionFromCode = false;
    private (int X, int Y)? _searchFlashTile;
    private DispatcherTimer? _searchFlashTimer;
    private int _searchFlashStep;
    private CancellationTokenSource? _searchPositionScanCancellation;
    private WorldMinimapBitmap? _minimapBitmap;
    private bool _minimapDragging;
    private int _minimapBuildCount;
    private bool _measurementMode;
    private (int X, int Y)? _measureA;
    private (int X, int Y)? _measureB;
    private (int X, int Y)? _measurePreview;
    private DispatcherTimer? _measureFlashTimer;
    private int _measureFlashStep;
    private bool _measureFlashVisible = true;
    private ChestHitIndex? _chestHits;
    private NearbyBiomeCatalog? _biomeCatalog;
    private string? _worldPath;
    private string? _cliPath;
    private string? _textureStatusSummary;
    private TerrariaTextureDiscovery? _textureDiscovery;
    private bool _suppressLegendSelection;
    private bool _loading;
    private bool _exporting;
    private bool _suppressNavEvents;
    private CancellationTokenSource? _exportCancellation;
    private readonly DispatcherTimer _feedbackTimer;
    private string? _feedbackDetails;
    private bool _headerActionsStacked;
#if SMOKE_TESTS
    private bool _smokeFontScaleApplied;
#endif
    private TileLegendSortField _tileLegendSortField = TileLegendSortField.Count;
    private string _currentPage = "map";
    private IReadOnlyList<TileLegendItem> _allTileLegendItems = [];
    private IReadOnlyDictionary<int, IReadOnlyList<(int X, int Y)>> _sparseTilePositions =
        new Dictionary<int, IReadOnlyList<(int X, int Y)>>();
    private readonly HashSet<int> _selectedTileIds = [];
    private readonly Dictionary<int, ImageSource?> _itemIconCache = [];
    private readonly TextureSettingsStore _textureSettings;
    private int _hoverTileX = -1;
    private int _hoverTileY = -1;
    private int _displayedTileX = -1;
    private int _displayedTileY = -1;
    private HoverTarget? _hoverTarget;
    private HoverTarget? _pinnedHover;

    public MainWindow()
    {
        InitializeComponent();
        _feedbackTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _feedbackTimer.Tick += OnFeedbackTimerTick;
        _textureSettings = TextureSettingsStore.Load();
        UpdateFavoriteButtonState();
        FontFallbackNotice.Visibility = ThemeManager.FontFallbackInUse ? Visibility.Visible : Visibility.Collapsed;

        // Windows 10's Settings app sizes itself to the usable desktop area.
        // Keep the comfortable 1340x840 default when it fits, and shrink only
        // for smaller 100%-scale displays.
        Rect workArea = SystemParameters.WorkArea;
        Width = Math.Min(1340, Math.Max(MinWidth, workArea.Width - 24));
        Height = Math.Min(840, Math.Max(MinHeight, workArea.Height - 24));

        NavMap.Checked += OnNavigationChecked;
        NavWorld.Checked += OnNavigationChecked;
        NavAbout.Checked += OnNavigationChecked;

        MapCanvas.FrameRendered += OnFrameRendered;
        MapCanvas.RenderFailed += OnViewportRenderFailed;
        MapCanvas.HoverChanged += OnViewportHoverChanged;
        MapCanvas.HoverClicked += OnViewportHoverClicked;
        MapCanvas.SpawnPointUnavailable += OnSpawnPointUnavailable;
        MapCanvas.MouseRightButtonDown += OnMapCanvasRightButtonDown;
        TileLegendFilterBox.TextChanged += OnTileLegendFilterChanged;
        PageHeaderGrid.SizeChanged += OnPageHeaderSizeChanged;

        _cliPath = ExportCliRunner.FindExecutable();
        ShowPage("map");
        if (!string.IsNullOrWhiteSpace(_textureSettings.Warning))
            ShowNotice(_textureSettings.Warning, false, false, true);
        RefreshCommandStates();
        UpdateHeaderResponsiveLayout();
    }

    private void OnPageHeaderSizeChanged(object sender, SizeChangedEventArgs e) =>
        UpdateHeaderResponsiveLayout();

    private void UpdateHeaderResponsiveLayout()
    {
        if (PageHeaderGrid.ActualWidth <= 0) return;
        PageHeadingPanel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        HeaderActionsPanel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        bool shouldStack = PageHeadingPanel.DesiredSize.Width + 24 + HeaderActionsPanel.DesiredSize.Width >
                           PageHeaderGrid.ActualWidth + 0.5;
        PageHeadingPanel.InvalidateMeasure();
        HeaderActionsPanel.InvalidateMeasure();
        if (shouldStack == _headerActionsStacked) return;

        _headerActionsStacked = shouldStack;
        Grid.SetRow(HeaderActionsPanel, shouldStack ? 1 : 0);
        Grid.SetColumn(HeaderActionsPanel, shouldStack ? 0 : 1);
        Grid.SetColumnSpan(HeaderActionsPanel, shouldStack ? 2 : 1);
        HeaderActionsPanel.Margin = shouldStack ? new Thickness(0, 12, 0, 0) : new Thickness(0);
    }

    public string CurrentPageKey => _currentPage;
    public ViewportFrameInfo? ViewportInfo => MapCanvas.LastFrameInfo;
    public string? CurrentWorldName => _document?.Header.WorldName;
    public string? CurrentWorldPath => _worldPath;
    public Guid CurrentWorldGuid => _document?.Header.WorldGuid ?? Guid.Empty;
    public int CurrentWorldTilesWide => _document?.Tiles.Width ?? 0;
    public int CurrentWorldTilesHigh => _document?.Tiles.Height ?? 0;
    public int CurrentWorldSpawnX => _document?.Header.SpawnX ?? -1;
    public int CurrentWorldSpawnY => _document?.Header.SpawnY ?? -1;
    public bool CurrentWorldHasValidSpawnPoint => _document?.Header.HasValidSpawnPoint ?? false;
    public bool SpawnButtonEnabled => RecenterButton.IsEnabled;
    public string SpawnButtonLabel => SpawnButtonText.Text;
    public int TileLegendDistinctCount => _allTileLegendItems.Count;
    public long TileLegendTotalCount { get; private set; }
    public IReadOnlyList<int> TileLegendIds => _allTileLegendItems.Select(item => item.TileId).ToArray();
    public IReadOnlyList<long> TileLegendCounts => _allTileLegendItems.Select(item => item.Count).ToArray();
    public IReadOnlyList<string> TileLegendDisplayNames => _allTileLegendItems.Select(item => item.Name).ToArray();
    public int TileLegendSelectedCount => _selectedTileIds.Count;
    public bool IsTileLegendResetEnabled => TileLegendResetButton.IsEnabled;
    public IReadOnlyList<int> TileLegendSelectedIds => _selectedTileIds.OrderBy(id => id).ToArray();
    public string HoverWallSummary => HoverWallText.Text;
    public string HoverLiquidSummary => HoverLiquidText.Text;
    public string HoverBiomeSummary => HoverBiomeText.Text;
    public string HoverObjectSummary => HoverObjectNameText.Text;
    public string HoverChestSummary => HoverChestPanelVisible ? HoverObjectNameText.Text : string.Empty;
    public bool HoverChestPanelVisible => HoverChestPanel.Visibility == Visibility.Visible;
    public bool HoverIdentityVisible => HoverIdentityHeader.Visibility == Visibility.Visible;
    public bool HoverEmptyPromptVisible => HoverEmptyText.Visibility == Visibility.Visible;
    public bool HoverPinnedIndicatorVisible => HoverPinnedBadge.Visibility == Visibility.Visible;
    public bool HoverUnpinButtonVisible => HoverUnpinButton.Visibility == Visibility.Visible;
    public bool IsHoverPinned => _pinnedHover is not null;
    public string PinnedHoverKind => _pinnedHover?.Kind.ToString() ?? string.Empty;
    public IReadOnlyList<string> HoverChestItemSummaries =>
        HoverChestItemsList.Items.OfType<HoverChestItemRow>()
            .Select(row => $"{row.Name} {row.Quantity}").ToArray();
    public string HoverChestTextureNotice => HoverChestTextureNoticeText.Text;
    public bool HoverChestTextureNoticeVisible =>
        HoverChestTextureNoticeText.Visibility == Visibility.Visible;
    public string ActiveFontFamilyName => ThemeManager.ActiveFontFamilyName;
    public bool FontFallbackInUse => ThemeManager.FontFallbackInUse;
    public bool FontFallbackNoticeIsVisible => FontFallbackNotice.Visibility == Visibility.Visible;
#if SMOKE_TESTS
    public double BodyFontSizeDips => FontSize;
    public double CaptionFontSizeDips => ReadStyleFontSize("CaptionStyle");
    public double SectionTitleFontSizeDips => ReadStyleFontSize("SectionTitleStyle");
#endif
    public bool TileLegendFilterPlaceholderVisible =>
        TileLegendFilterPlaceholder.Visibility == Visibility.Visible;
    public string TileLegendFilterPlaceholderText => TileLegendFilterPlaceholder.Text;
    public int TileLegendVisibleCount => TileLegendList.Items.Count;
    public bool TileLegendEmptyTextVisible => TileLegendEmptyText.Visibility == Visibility.Visible;
    public IReadOnlyList<string> TileLegendSortOptions => ["数量", "名称"];
    public string TileLegendSortSelectedText => TileLegendSortButton.Content?.ToString() ?? string.Empty;
    public bool TileLegendSortButtonMatchesResetStyle =>
        ReferenceEquals(TileLegendSortButton.Style, TileLegendResetButton.Style);
    public bool TileLegendSortByName => _tileLegendSortField == TileLegendSortField.Name;
    public IReadOnlyList<string> TileLegendVisibleNames => TileLegendList.Items
        .OfType<TileLegendItem>().Select(item => item.Name).ToArray();
    public string TileLegendFilterText => TileLegendFilterBox.Text;
    public double TileLegendScrollOffset =>
        FindDescendant<ScrollViewer>(TileLegendList)?.VerticalOffset ?? 0;
    public double TileLegendScrollableHeight =>
        FindDescendant<ScrollViewer>(TileLegendList)?.ScrollableHeight ?? 0;
    public (int Chest, int Pot, int Ore) MarkerDataCounts => _location is null
        ? (0, 0, 0)
        : (_location.ChestMarkers.Count, _location.PotMarkers.Count, _location.OreMarkers.Count);
    public IReadOnlyList<int> SparseTileLegendIds => _sparseTilePositions.Keys
        .OrderBy(id => _sparseTilePositions[id].Count).ThenBy(id => id).ToArray();
    public string SearchSummary => SearchSummaryText.Text;
    public int SearchResultCount => _searchResults.Count;
    public IReadOnlyList<string> SearchResultTitles => _searchResults.Select(result => result.Title).ToArray();
    public IReadOnlyList<string> SearchResultKinds => _searchResults.Select(result => result.Kind).ToArray();
    public IReadOnlyList<string> SearchResultDetails => _searchResults.Select(result => result.Detail).ToArray();
    public string SearchPositionSummary => SearchPositionText.Text;
    public int SearchOccurrenceCount => _searchOccurrences.Count;
    public int SearchOccurrenceIndex => _searchOccurrenceIndex;
    public bool SearchPreviousEnabled => SearchPreviousButton.IsEnabled;
    public bool SearchNextEnabled => SearchNextButton.IsEnabled;
    public bool SearchPlaceholderVisible => SearchPlaceholder.Visibility == Visibility.Visible;
    public bool SearchResultsVisible => SearchResultList.Visibility == Visibility.Visible;
    public bool SearchButtonsSameRowWithoutOverflow
    {
        get
        {
            if (SearchGoButton.ActualWidth <= 0 || SearchResetButton.ActualWidth <= 0 ||
                SearchCard.ActualWidth <= 0)
                return false;
            Point go = SearchGoButton.TranslatePoint(new Point(0, 0), SearchCard);
            Point reset = SearchResetButton.TranslatePoint(new Point(0, 0), SearchCard);
            return Grid.GetColumn(SearchGoButton) == 1 &&
                   Grid.GetColumn(SearchResetButton) == 2 &&
                   Math.Abs(go.Y - reset.Y) < 0.5 &&
                   reset.X > go.X &&
                   reset.X + SearchResetButton.ActualWidth <= SearchCard.ActualWidth + 0.5;
        }
    }
    public bool SearchFlashVisible => SearchFlashRectangle.Visibility == Visibility.Visible;
    public int SearchFlashTileX => _searchFlashTile?.X ?? -1;
    public int SearchFlashTileY => _searchFlashTile?.Y ?? -1;
    public bool SearchResetEnabled => SearchResetButton.IsEnabled;
    public int ChestSearchItemKindCount => _chestItemIndex?.Items.Count ?? 0;
    public string FirstChestSearchItemName => _chestItemIndex?.Items.FirstOrDefault()?.Name ?? string.Empty;
    public int FirstChestSearchItemTotalStack => _chestItemIndex?.Items.FirstOrDefault()?.TotalStack ?? 0;
    public int FirstChestSearchItemChestCount => _chestItemIndex?.Items.FirstOrDefault()?.ChestCount ?? 0;
    public int RecentWorldCount => _textureSettings.RecentWorlds.Count;
    public IReadOnlyList<string> RecentWorldNames =>
        _textureSettings.RecentWorlds.Select(entry => entry.WorldName).ToArray();
    public bool IsCurrentWorldFavorite => _document is not null &&
        _textureSettings.RecentWorlds.Any(entry => entry.WorldGuid == _document.Header.WorldGuid &&
                                                   entry.IsFavorite);
    public string SeedCopyButtonText => CopySeedButton.Content?.ToString() ?? string.Empty;
    public string FavoriteWorldButtonText => FavoriteWorldButton.Content?.ToString() ?? string.Empty;
    public bool SeedCopyEnabled => CopySeedButton.IsEnabled;
    public string CurrentWorldSeed => _document?.Header.Seed ?? string.Empty;
    public string WorldInfoValue(string label) =>
        WorldHeaderItems.Items.OfType<InfoItem>().FirstOrDefault(item => item.Label == label)?.Value ?? string.Empty;
    public IReadOnlyList<string> WorldNpcNames => _document is null
        ? []
        : _document.Npcs.Select(npc =>
                NpcProfessionCatalog.GetProfessionName(npc.SpriteId) ?? $"未知职业 #{npc.SpriteId}")
            .Distinct(StringComparer.Ordinal).OrderBy(name => name, StringComparer.Ordinal).ToArray();
    public IReadOnlyList<string> NavigationLabels =>
        new[] { NavMap, NavWorld, NavAbout }.Select(AutomationProperties.GetName).ToArray();
    public IReadOnlyList<string> MapSidebarBlockTitles => GetTopLevelCardTitles(MapSidebarScroll);
    public IReadOnlyList<string> ZoomButtonLabels =>
        new[] { FitButton, ZoomOneButton, ZoomHalfButton }.Select(button => button.Content?.ToString() ?? "").ToArray();
    public IReadOnlyList<string> MapToolbarActions =>
        ZoomPanel.Children.OfType<Button>().Select(button => AutomationProperties.GetName(button)).ToArray();
    public IReadOnlyList<string> WorldContentLabels =>
        WorldContentItems.Items.OfType<InfoItem>().Select(item => item.Label).ToArray();
    public IReadOnlyList<string> WorldHeaderLabels =>
        WorldHeaderItems.Items.OfType<InfoItem>().Select(item => item.Label).ToArray();
    public IReadOnlyList<string> WorldInfoGroupTitles =>
        GetTaggedTextValues(WorldInfoCard, "WorldInfoGroup").ToArray();
    public bool WorldInfoUsesUnifiedCard =>
        IsDescendantOf(WorldHeaderItems, WorldInfoCard) &&
        IsDescendantOf(WorldContentItems, WorldInfoCard);
    public IReadOnlyList<string> AboutBlockTitles => GetTopLevelCardTitles(AboutPage);
    public IReadOnlyList<string> AboutSectionTitles =>
        GetTaggedTextValues(AboutPage, "AboutSection").ToArray();
    public IReadOnlyList<string> HoverFieldLabels =>
        GetTaggedTextValues(HoverDetailsPanel, "HoverFieldLabel").ToArray();
    public IReadOnlyList<string> HeaderActionLabels =>
        new[] { HeaderOpenButton, HeaderSaveWindowButton, HeaderExportMapButton }
            .Select(AutomationProperties.GetName).ToArray();
    public IReadOnlyList<string> HeaderActionTexts =>
        new[] { HeaderOpenText.Text, HeaderSaveWindowText.Text, HeaderExportMapText.Text };
    public bool HeaderOpenEnabled => HeaderOpenButton.IsEnabled;
    public bool HeaderSaveWindowEnabled => HeaderSaveWindowButton.IsEnabled;
    public bool HeaderExportMapEnabled => HeaderExportMapButton.IsEnabled;
    public bool HeaderActionsSharePanel =>
        HeaderActionsPanel.IsAncestorOf(HeaderOpenButton) &&
        HeaderActionsPanel.IsAncestorOf(HeaderSaveWindowButton) &&
        HeaderActionsPanel.IsAncestorOf(HeaderExportMapButton);
    public bool HeaderActionsAreStacked => _headerActionsStacked;
    public bool IsExporting => _exporting;
    public bool ExportBusyVisible => ExportBusyPanel.Visibility == Visibility.Visible;
    public bool ExportMapButtonVisible => HeaderExportMapButton.Visibility == Visibility.Visible;
    public bool ExportCancelEnabled => HeaderCancelExportButton.IsEnabled;
    public string ExportBusyLabel => ExportBusyText.Text;
    public bool FeedbackVisible => FeedbackToast.Visibility == Visibility.Visible;
    public string FeedbackTitle => FeedbackTitleText.Text;
    public string FeedbackMessage => FeedbackMessageText.Text;
    public bool FeedbackDetailsAvailable => FeedbackDetailsButton.Visibility == Visibility.Visible;
    public bool FeedbackDismissVisible => FeedbackDismissButton.Visibility == Visibility.Visible;
    public string FeedbackDetailsText => _feedbackDetails ?? string.Empty;
#if SMOKE_TESTS
    public bool SmokeFontScaleApplied => _smokeFontScaleApplied;
#endif
    public IReadOnlyList<ClickableControlAudit> GetClickableControlAudit()
    {
        var controls = new List<ClickableControlAudit>();
        CollectClickableControls(RootLayout, controls);
        return controls;
    }

    private static void CollectClickableControls(
        DependencyObject parent, List<ClickableControlAudit> controls)
    {
        if (parent is Button button && button.GetType() == typeof(Button))
            controls.Add(Audit("Button", button, AutomationProperties.GetName(button)));
        else if (parent is RadioButton radio)
            controls.Add(Audit("RadioButton", radio, AutomationProperties.GetName(radio)));
        else if (parent is ListBoxItem item)
            controls.Add(Audit("ListBoxItem", item,
                (item.DataContext as TileLegendItem)?.Name ?? item.DataContext?.ToString() ?? string.Empty));
        int count = VisualTreeHelper.GetChildrenCount(parent);
        for (int index = 0; index < count; index++)
            CollectClickableControls(VisualTreeHelper.GetChild(parent, index), controls);
    }

    private static ClickableControlAudit Audit(string kind, Control control, string label) => new(
        kind,
        label,
        control.BorderThickness.Left,
        control.MinHeight,
        control.MinWidth,
        control.FocusVisualStyle is not null,
        control.IsEnabled,
        control.ActualWidth,
        control.ActualHeight,
        BrushArgb(control.Background),
        BrushArgb(control.BorderBrush),
        BrushArgb(control.Foreground));

    private static string BrushArgb(Brush? brush) =>
        brush is SolidColorBrush solid ? solid.Color.ToString(CultureInfo.InvariantCulture) : string.Empty;

    public IReadOnlyList<string> MapSidebarClippedText
    {
        get
        {
            var clipped = new List<string>();
            CollectClippedText(MapSidebarScroll, clipped);
            return clipped;
        }
    }
    public IReadOnlyList<string> HeaderClippedText
    {
        get
        {
            var clipped = new List<string>();
            CollectClippedText(PageHeaderGrid, clipped);
            return clipped;
        }
    }
    public string MapSidebarScrollMetrics
    {
        get
        {
            var content = MapSidebarScroll.Content as FrameworkElement;
            double cardWidth = content is Panel panel
                ? panel.Children.OfType<FrameworkElement>().FirstOrDefault()?.ActualWidth ?? 0
                : 0;
            return $"actual={MapSidebarScroll.ActualWidth:0.##};viewport={MapSidebarScroll.ViewportWidth:0.##};" +
                   $"extent={MapSidebarScroll.ExtentWidth:0.##};content={content?.ActualWidth:0.##};" +
                   $"contentDesired={content?.DesiredSize.Width:0.##};card={cardWidth:0.##}";
        }
    }
#if SMOKE_TESTS
    public bool Stage6RemovedElementsAbsent =>
        FindName("HeaderWorldBadge") is null &&
        FindName("SideWorldName") is null &&
        FindName("NavExport") is null &&
        FindName("ExportPage") is null &&
        FindName("SaveFrameButton") is null;
    public bool Stage8RemovedElementsAbsent =>
        FindName("ViewportStatusCard") is null &&
        FindName("WindowStatusText") is null &&
        FindName("MapFooterText") is null &&
        FindName("MapViewportLabel") is null &&
        FindName("ExportPpt1") is null &&
        FindName("ExportPpt2") is null &&
        FindName("HoverTileText") is null &&
        FindName("HoverPositionText") is null &&
        FindName("HoverMarkerText") is null &&
        FindName("HoverBiomeEvidenceText") is null &&
        FindName("AboutPaletteText") is null &&
        FindName("ColorStyleNote") is null;
    public bool Stage10RemovedElementsAbsent =>
        FindName("ExportCard") is null &&
        FindName("ExportViewportButton") is null &&
        FindName("ExportProgressBar") is null &&
        FindName("ExportStatusText") is null &&
        FindName("CancelExportButton") is null &&
        FindName("ExportLogBorder") is null &&
        FindName("ExportLogBox") is null &&
        FindName("TileLegendSummaryText") is null &&
        FindName("TileLegendSelectionText") is null &&
        FindName("ExportMapButton") is null;
#endif

    public string FooterTagline => "Terramap 桌面浏览器 · 本地 · CPU 渲染";
    public (int X, int Y)? FirstChestTile =>
        _location is { ChestMarkers.Count: > 0 } location
            ? (location.ChestMarkers[0].TileX, location.ChestMarkers[0].TileY)
            : null;
    public IReadOnlyList<(int X, int Y)> FirstChestHitTiles =>
        _chestHits is { Count: > 0 } hits
            ? (hits.Hits.FirstOrDefault(hit => hit.Chest.Items.Count > 0) ?? hits.Hits[0]).Tiles().ToArray()
            : [];

    public void NavigateTo(string pageKey)
    {
        ShowPage(pageKey);
    }

#if SMOKE_TESTS
    public void ApplyHoverForSmoke(int tileX, int tileY, double fractionX, double fractionY) =>
        OnViewportHoverChanged(MapCanvas, new ViewportHoverInfo(tileX, tileY, fractionX, fractionY));

    public void ClickHoverForSmoke(int tileX, int tileY, double fractionX, double fractionY)
    {
        var info = new ViewportHoverInfo(tileX, tileY, fractionX, fractionY);
        OnViewportHoverChanged(MapCanvas, info);
        OnViewportHoverClicked(MapCanvas, info);
    }

    public void CancelHoverPinForSmoke() => CancelHoverPin();

    public (int X, int Y)? FindBlankHoverTileForSmoke()
    {
        if (_document is null) return null;
        for (int y = 0; y < _document.Tiles.Height; y++)
        {
            for (int x = 0; x < _document.Tiles.Width; x++)
            {
                if (ResolveHoverTarget(x, y) is null) return (x, y);
            }
        }
        return null;
    }

    public (int X, int Y)? FindNonChestHoverTileForSmoke()
    {
        if (_document is null) return null;
        for (int y = 0; y < _document.Tiles.Height; y++)
        {
            for (int x = 0; x < _document.Tiles.Width; x++)
            {
                TileCell cell = _document.Tiles.GetTile(x, y);
                if (cell.IsActive && _chestHits?.GetAt(x, y) is null)
                    return (x, y);
            }
        }
        return null;
    }

    public void SelectTileLegendForSmoke(IEnumerable<int> tileIds)
    {
        var requested = new HashSet<int>(tileIds);
        TileLegendList.UnselectAll();
        foreach (TileLegendItem item in _allTileLegendItems)
        {
            if (!requested.Contains(item.TileId)) continue;
            if (TileLegendList.Items.Contains(item)) TileLegendList.SelectedItems.Add(item);
        }
    }

    public void ResetTileLegendForSmoke() =>
        OnTileLegendResetClick(this, new RoutedEventArgs());

    public void SetTileLegendFilterForSmoke(string text) => TileLegendFilterBox.Text = text;

    public void ApplyTextureRootForSmoke(string path) => ApplyTextureRoot(path);

    public Task RunExportMapForSmokeAsync(string outputPath) =>
        RunMapExportAsync(outputPath);

    public void CancelExportForSmoke() => OnCancelExportClick(this, new RoutedEventArgs());

    public void DismissFeedbackForSmoke() => HideFeedback();

#endif

#if SMOKE_TESTS
    public bool ApplySmokeFontScale(double factor)
    {
        if (_smokeFontScaleApplied || factor <= 1.0) return false;
        var elements = new List<DependencyObject>();
        CollectFontSizeElements(RootLayout, elements);
        var originals = new List<(DependencyObject Element, double Size)>();
        foreach (DependencyObject element in elements)
        {
            double size = element switch
            {
                TextBlock text => text.FontSize,
                Control control => control.FontSize,
                _ => 0,
            };
            if (size > 0) originals.Add((element, size));
        }
        foreach ((DependencyObject element, double size) in originals)
        {
            double scaled = Math.Round(size * factor, 3);
            switch (element)
            {
                case TextBlock text:
                    text.FontSize = scaled;
                    break;
                case Control control:
                    control.FontSize = scaled;
                    break;
            }
        }
        _smokeFontScaleApplied = true;
        UpdateLayout();
        UpdateHeaderResponsiveLayout();
        return true;
    }

    private static void CollectFontSizeElements(DependencyObject parent, List<DependencyObject> elements)
    {
        if (parent is TextBlock or Control) elements.Add(parent);
        int count = VisualTreeHelper.GetChildrenCount(parent);
        for (int index = 0; index < count; index++)
            CollectFontSizeElements(VisualTreeHelper.GetChild(parent, index), elements);
    }

    private static double ReadStyleFontSize(string key)
    {
        if (Application.Current.TryFindResource(key) is not Style style) return 0;
        foreach (SetterBase setterBase in style.Setters)
        {
            if (setterBase is Setter { Property: not null, Value: double size } setter &&
                setter.Property == TextBlock.FontSizeProperty)
                return size;
        }
        return 0;
    }

#endif

    private static IReadOnlyList<string> GetTopLevelCardTitles(DependencyObject container)
    {
        DependencyObject? content = container switch
        {
            ScrollViewer scroll => scroll.Content as DependencyObject,
            _ => container,
        };
        if (content is not Panel panel) return [];
        var titles = new List<string>();
        foreach (Border card in panel.Children.OfType<Border>())
        {
            var texts = new List<string>();
            CollectTextValues(card, texts);
            if (texts.Count > 0) titles.Add(texts[0]);
        }
        return titles;
    }

    private static T? FindDescendant<T>(DependencyObject parent) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(parent);
        for (int index = 0; index < count; index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, index);
            if (child is T match) return match;
            if (FindDescendant<T>(child) is { } descendant) return descendant;
        }
        return null;
    }

    private static bool IsDescendantOf(DependencyObject node, DependencyObject ancestor)
    {
        for (DependencyObject? current = node; current is not null;
             current = VisualTreeHelper.GetParent(current))
        {
            if (ReferenceEquals(current, ancestor)) return true;
        }
        return false;
    }

    private static IReadOnlyList<string> GetTaggedTextValues(DependencyObject root, string tag)
    {
        var values = new List<string>();
        CollectTaggedTextValues(root, tag, values);
        return values;
    }

    private static void CollectTaggedTextValues(DependencyObject parent, string tag, List<string> values)
    {
        if (parent is TextBlock textBlock && string.Equals(textBlock.Tag as string, tag, StringComparison.Ordinal) &&
            !string.IsNullOrWhiteSpace(textBlock.Text))
            values.Add(textBlock.Text);
        int count = VisualTreeHelper.GetChildrenCount(parent);
        for (int index = 0; index < count; index++)
            CollectTaggedTextValues(VisualTreeHelper.GetChild(parent, index), tag, values);
    }

    private static void CollectTextValues(DependencyObject parent, List<string> values)
    {
        if (parent is TextBlock textBlock && !string.IsNullOrWhiteSpace(textBlock.Text))
            values.Add(textBlock.Text);
        int count = VisualTreeHelper.GetChildrenCount(parent);
        for (int index = 0; index < count; index++)
            CollectTextValues(VisualTreeHelper.GetChild(parent, index), values);
    }

    private static void CollectClippedText(DependencyObject parent, List<string> clipped)
    {
        if (parent is TextBlock textBlock && textBlock.IsVisible && !string.IsNullOrWhiteSpace(textBlock.Text) &&
            textBlock.TextWrapping == TextWrapping.NoWrap && textBlock.ActualWidth > 0)
        {
            var formatted = new FormattedText(
                textBlock.Text,
                CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                new Typeface(textBlock.FontFamily, textBlock.FontStyle, textBlock.FontWeight, textBlock.FontStretch),
                textBlock.FontSize,
                Brushes.Black,
                VisualTreeHelper.GetDpi(textBlock).PixelsPerDip);
            double naturalWidth = formatted.WidthIncludingTrailingWhitespace +
                                  textBlock.Padding.Left + textBlock.Padding.Right;
            double actualWidth = textBlock.ActualWidth + 0.5;
            if (naturalWidth > actualWidth)
            {
                string text = textBlock.Text.Replace('\r', ' ').Replace('\n', ' ');
                clipped.Add($"{text} (natural={naturalWidth:0.#}; actual={textBlock.ActualWidth:0.#}; trimming={textBlock.TextTrimming})");
            }
        }
        int count = VisualTreeHelper.GetChildrenCount(parent);
        for (int index = 0; index < count; index++)
            CollectClippedText(VisualTreeHelper.GetChild(parent, index), clipped);
    }

#if SMOKE_TESTS
    public void SaveViewportSnapshotForSmoke(string path) =>
        SaveViewportSnapshotWithOverlays(path);

#endif
    private void SaveViewportSnapshotWithOverlays(string path)
    {
        if (ViewportInfo is not { } info || MapCanvas.ActualWidth <= 0 || MapCanvas.ActualHeight <= 0)
            throw new InvalidOperationException("There is no viewport frame to save.");
        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        using SKBitmap frame = MapCanvas.SnapshotCurrentFrame()
            ?? throw new InvalidOperationException("There is no viewport frame to save.");
        using SKSurface surface = SKSurface.Create(
            new SKImageInfo(frame.Width, frame.Height, SKColorType.Rgba8888, SKAlphaType.Premul))
            ?? throw new InvalidOperationException("SkiaSharp could not create a viewport snapshot surface.");

        SKCanvas canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        canvas.DrawBitmap(frame, 0, 0);
        double scaleX = frame.Width / MapCanvas.ActualWidth;
        double scaleY = frame.Height / MapCanvas.ActualHeight;
        double strokeScale = (scaleX + scaleY) / 2;

        // Save the active overlays in the same order as the visual tree:
        // viewport frame (including tile highlighting), search box, measurement.
        if (_searchFlashTile is { } tile &&
            tile.X >= info.VisibleTileMinX && tile.X <= info.VisibleTileMaxX &&
            tile.Y >= info.VisibleTileMinY && tile.Y <= info.VisibleTileMaxY &&
            SearchFlashRectangle.Width > 0 && SearchFlashRectangle.Height > 0)
        {
            SKRect rectangle = OverlayRectangle(
                SearchFlashRectangle, scaleX, scaleY);
            float radiusX = (float)(SearchFlashRectangle.RadiusX * scaleX);
            float radiusY = (float)(SearchFlashRectangle.RadiusY * scaleY);
            using var fill = new SKPaint
            {
                IsAntialias = true,
                Style = SKPaintStyle.Fill,
                Color = ToSkiaColor(SearchFlashRectangle.Fill),
            };
            canvas.DrawRoundRect(rectangle, radiusX, radiusY, fill);
            using var stroke = OverlayStroke(SearchFlashRectangle, strokeScale);
            canvas.DrawRoundRect(rectangle, radiusX, radiusY, stroke);
        }

        if (_measureA is not null && MeasureRegionOutline.Width > 0 && MeasureRegionOutline.Height > 0)
        {
            SKRect rectangle = OverlayRectangle(MeasureRegionOutline, scaleX, scaleY);
            using var fill = new SKPaint
            {
                IsAntialias = true,
                Style = SKPaintStyle.Fill,
                Color = ToSkiaColor(MeasureRegionOutline.Fill),
            };
            canvas.DrawRect(rectangle, fill);
            using var stroke = OverlayStroke(MeasureRegionOutline, strokeScale);
            if (MeasureRegionOutline.StrokeDashArray is { Count: > 0 } dash)
            {
                float thickness = (float)(MeasureRegionOutline.StrokeThickness * strokeScale);
                stroke.PathEffect = SKPathEffect.CreateDash(
                    dash.Select(value => (float)(value * thickness)).ToArray(), 0);
            }
            canvas.DrawRect(rectangle, stroke);
        }

        using SKImage snapshot = surface.Snapshot();
        string temporaryPath = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            using SKData data = snapshot.Encode(SKEncodedImageFormat.Png, 100)
                ?? throw new InvalidOperationException("SkiaSharp did not produce PNG data.");
            using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                data.SaveTo(stream);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        }
    }

    private static SKRect OverlayRectangle(System.Windows.Shapes.Rectangle rectangle, double scaleX, double scaleY) =>
        new(
            (float)(Canvas.GetLeft(rectangle) * scaleX),
            (float)(Canvas.GetTop(rectangle) * scaleY),
            (float)(Canvas.GetLeft(rectangle) * scaleX + rectangle.Width * scaleX),
            (float)(Canvas.GetTop(rectangle) * scaleY + rectangle.Height * scaleY));

    private static SKPaint OverlayStroke(System.Windows.Shapes.Rectangle rectangle, double scale) =>
        new()
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            Color = ToSkiaColor(rectangle.Stroke),
            StrokeWidth = (float)(rectangle.StrokeThickness * scale),
        };

    private static SKColor ToSkiaColor(Brush? brush)
    {
        if (brush is not SolidColorBrush solid) return SKColors.Transparent;
        Color color = solid.Color;
        return new SKColor(color.R, color.G, color.B, color.A);
    }

#if SMOKE_TESTS
    public void ScrollMapSidebarToEndForSmoke() => MapSidebarScroll.ScrollToEnd();

    public void ScrollMapSidebarToTopForSmoke() => MapSidebarScroll.ScrollToTop();

#endif
    public async Task OpenWorldFromPathAsync(string path, bool showErrorDialog = true)
    {
        if (_loading) return;
        if (_exporting)
        {
            MessageBox.Show(this, "请先等待当前导出结束或取消导出。", "Terramap",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _loading = true;
        RefreshCommandStates();
        string fullPath = Path.GetFullPath(path);
        SetBusy(true, "正在读取世界…", Path.GetFileName(fullPath));
        string? rememberedTextureRoot = _textureSettings.TextureRoot;

        try
        {
            (WorldDocument Document, TileColorTable Colors, TerraMapColorProfile TerraMapProfile, TerrariaTextureSet? Textures, TerrariaTextureDiscovery TextureDiscovery, TileNameCatalog TileNames, TileNamePinyinCatalog TilePinyin, TileStyleNameCatalog TileStyleNames, DisplayNameCatalog DisplayNames, ItemNameCatalog ItemNames, ItemLocationResult Location, ChestHitIndex ChestHits, NearbyBiomeCatalog BiomeCatalog, IReadOnlyDictionary<int, long> Histogram, IReadOnlyDictionary<int, IReadOnlyList<(int X, int Y)>> SparseTilePositions, WorldMinimapBitmap Minimap) loaded =
                await Task.Run(() =>
            {
                WorldDocument loadedDocument = WorldFileReader.ReadFile(fullPath, maxCachedChunks: GuiTileCacheCapacity);
                string colorsPath = ExportCliRunner.FindColorTable()
                    ?? throw new FileNotFoundException("找不到图格颜色表（data/tile-color-table.json）。");
                string dataDirectory = Path.GetDirectoryName(colorsPath)!;
                TileColorTable loadedColors = TileColorTable.Load(colorsPath);
                TerraMapColorProfile loadedTerraMapProfile = TerraMapColorProfile.Load(
                    Path.Combine(dataDirectory, "terramap-1.4.5-color-profile.json"));
                TileTextureMetadata loadedTextureMetadata = TileTextureMetadata.Load(
                    Path.Combine(dataDirectory, "tile-texture-metadata.json"));
                TerrariaTextureDiscovery textureDiscovery = TerrariaTextureLocator.Discover(rememberedTextureRoot);
                TerrariaTextureSet? loadedTextures = textureDiscovery.ImagesDirectory is null
                    ? null
                    : new TerrariaTextureSet(textureDiscovery.ImagesDirectory, loadedTextureMetadata);
                string namesPath = Path.Combine(dataDirectory, "tile-names-zh.json");
                TileNameCatalog loadedNames = TileNameCatalog.Load(namesPath);
                TileNamePinyinCatalog loadedPinyin = TileNamePinyinCatalog.Load(
                    Path.Combine(dataDirectory, "tile-name-pinyin-zh.json"));
                TileStyleNameCatalog loadedStyleNames = TileStyleNameCatalog.Load(
                    Path.Combine(dataDirectory, "tile-style-names-zh.json"));
                DisplayNameCatalog loadedDisplayNames = DisplayNameCatalog.Load(
                    Path.Combine(dataDirectory, "object-names-zh.json"));
                ItemNameCatalog loadedItemNames = ItemNameCatalog.Load(
                    Path.Combine(dataDirectory, "item-names-zh.json"));
                OreCatalog loadedOres = OreCatalog.Load(Path.Combine(dataDirectory, "ore-catalog.json"));
                var locator = new ItemLocator(loadedColors, loadedOres, new UnconfirmedOreWorldPolicy());
                ItemLocationResult loadedLocation = locator.Locate(loadedDocument);
                TileHistogramResult histogramResult =
                    TileHistogram.CountActiveTilesWithSparsePositions(loadedDocument.Tiles, 256);
                ChestHitIndex loadedChestHits = ChestHitIndex.Build(loadedDocument);
                NearbyBiomeCatalog loadedBiomeCatalog = NearbyBiomeCatalog.Load(
                    Path.Combine(dataDirectory, "biome-evidence.json"));
                WorldMinimapBitmap loadedMinimap = WorldMinimapBuilder.Build(
                    loadedDocument,
                    new TerraMapColorResolver(loadedTerraMapProfile, loadedDocument.Header, loadedDocument.Tiles),
                    WorldMinimapBuilder.DefaultWidth);
                return (loadedDocument, loadedColors, loadedTerraMapProfile, loadedTextures,
                    textureDiscovery, loadedNames, loadedPinyin, loadedStyleNames, loadedDisplayNames, loadedItemNames,
                    loadedLocation, loadedChestHits, loadedBiomeCatalog,
                    histogramResult.Counts, histogramResult.SparsePositions, loadedMinimap);
            });

            _document = loaded.Document;
            _colors = loaded.Colors;
            _terraMapProfile = loaded.TerraMapProfile;
            _textureSet = loaded.Textures;
            _textureDiscovery = loaded.TextureDiscovery;
            _tileNames = loaded.TileNames;
            _tilePinyin = loaded.TilePinyin;
            _tileStyleNames = loaded.TileStyleNames;
            _displayNames = loaded.DisplayNames;
            _itemNames = loaded.ItemNames;
            _location = loaded.Location;
            _chestHits = loaded.ChestHits;
            _biomeCatalog = loaded.BiomeCatalog;
            _sparseTilePositions = loaded.SparseTilePositions;
            _worldPath = fullPath;
            _chestItemIndex = _itemNames is null ? null : ChestItemIndex.Build(_document.Chests, _itemNames);
            ResetSearchState();
            LegacyTerramapFileCleanup.CleanupForWorld(fullPath, _document.Header);
            _textureSettings.RecordWorldOpened(_document, fullPath, DateTimeOffset.UtcNow);
            CancelMeasurement();
            _itemIconCache.Clear();
            _selectedTileIds.Clear();
            _pinnedHover = null;
            _hoverTarget = null;
            _hoverTileX = -1;
            _hoverTileY = -1;
            ClearHoverDetails();

            MapCanvas.Open(
                _document, _colors, CreateTerraMapResolver(), initialZoom: 1,
                textures: _textureSet);
            InitializeMinimap(loaded.Minimap);
            UpdateTextureStatus(showNotice: true);
            PopulateWorldInfo();
            PopulateTileLegend(loaded.Histogram);
            UpdateWorldBadges();

            NavMap.IsChecked = true;
            ShowPage("map");
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);
            await MapCanvas.WaitForCurrentFrameAsync();
            RefreshCommandStates();
            SetBusy(false);
        }
        catch (Exception exception)
        {
            SetBusy(false);
            ShowNotice($"打开世界失败：{exception.Message}", showChooseTexture: false,
                showRetryTexture: false, canDismiss: true);
            if (!showErrorDialog)
                throw;
            MessageBox.Show(this,
                $"无法打开这个世界。\n\n{exception.Message}",
                "Terramap — 打开失败",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        finally
        {
            _loading = false;
            SetBusy(false);
            RefreshCommandStates();
        }
    }

    /// <summary>
    /// Developer smoke-test hook: the app can render its own client area to
    /// PNG while shown off-screen. This does not use the OS screenshot APIs.
    /// </summary>
    public async Task CaptureClientToPngAsync(string path)
    {
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        RootLayout.UpdateLayout();
        DpiScale dpi = VisualTreeHelper.GetDpi(RootLayout);
        int pixelWidth = Math.Max(1, (int)Math.Ceiling(RootLayout.ActualWidth * dpi.DpiScaleX));
        int pixelHeight = Math.Max(1, (int)Math.Ceiling(RootLayout.ActualHeight * dpi.DpiScaleY));
        var bitmap = new RenderTargetBitmap(
            pixelWidth,
            pixelHeight,
            96 * dpi.DpiScaleX,
            96 * dpi.DpiScaleY,
            PixelFormats.Pbgra32);
        bitmap.Render(RootLayout);

        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        encoder.Save(stream);
    }

    private async void OnOpenWorldClick(object sender, RoutedEventArgs e)
    {
        await ChooseAndOpenWorldAsync();
    }

    private async Task ChooseAndOpenWorldAsync()
    {
        if (_loading || _exporting) return;

        string? currentDirectory = string.IsNullOrEmpty(_worldPath)
            ? null
            : Path.GetDirectoryName(_worldPath);
        var picker = new WorldPickerWindow(() => BuildWorldPickerSearchResult(currentDirectory))
        {
            Owner = this,
        };
        picker.ShowDialog();
        if (picker.SelectedWorld is { } selected)
        {
            await OpenWorldFromPathAsync(selected.FilePath);
            return;
        }

        if (picker.BrowseRequested)
            await BrowseAndOpenWorldAsync(currentDirectory);
    }

    private WorldSearchResult BuildWorldPickerSearchResult(string? currentDirectory)
    {
        WorldSearchResult found = WorldLocator.FindKnownWorlds(currentDirectory);
        var merged = new List<WorldSaveCandidate>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (WorldHistoryEntry entry in _textureSettings.RecentWorlds
                     .OrderByDescending(item => item.IsFavorite)
                     .ThenByDescending(item => item.LastOpenedUtc))
        {
            if (!File.Exists(entry.FilePath)) continue;
            try
            {
                WorldSaveCandidate candidate = WorldLocator.DescribeFile(
                    entry.FilePath, entry.IsFavorite ? "★ 收藏" : "最近打开");
                if (seen.Add(candidate.FilePath)) merged.Add(candidate);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                                  NotSupportedException or ArgumentException)
            {
                // A stale history entry must not prevent the normal world list.
            }
        }

        foreach (WorldSaveCandidate candidate in found.Worlds)
            if (seen.Add(candidate.FilePath)) merged.Add(candidate);
        return found with { Worlds = merged.ToArray() };
    }

    private async Task BrowseAndOpenWorldAsync(string? initialDirectory)
    {
        var dialog = new OpenFileDialog
        {
            Title = "打开 Terraria 世界",
            Filter = "Terraria 世界 (*.wld)|*.wld|所有文件 (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false,
        };
        if (!string.IsNullOrEmpty(initialDirectory) && Directory.Exists(initialDirectory))
            dialog.InitialDirectory = initialDirectory;
        else if (!string.IsNullOrEmpty(_worldPath))
            dialog.InitialDirectory = Path.GetDirectoryName(_worldPath);

        if (dialog.ShowDialog(this) == true)
            await OpenWorldFromPathAsync(dialog.FileName);
    }

    private async void OnSearchGoClick(object sender, RoutedEventArgs e) => await RunSearchAsync();

    private async void OnSearchBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await RunSearchAsync();
    }

    private void OnSearchBoxTextChanged(object sender, TextChangedEventArgs e)
    {
        SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;
        UpdateSearchResetButtonState();
    }

    private async void OnSearchResultSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_searchSelectionFromCode) return;
        if (SearchResultList.SelectedIndex >= 0)
            await ActivateSearchResultAsync(SearchResultList.SelectedIndex);
    }

    private async void OnSearchNextClick(object sender, RoutedEventArgs e) =>
        await MoveSearchOccurrenceAsync(1);

    private async void OnSearchPreviousClick(object sender, RoutedEventArgs e) =>
        await MoveSearchOccurrenceAsync(-1);

    private void OnSearchResetClick(object sender, RoutedEventArgs e)
    {
        if (_document is null) return;
        ResetSearchState();
        SearchBox.Focus();
    }

#if SMOKE_TESTS
    public async Task RunSearchForSmokeAsync(string query)
    {
        SearchBox.Text = query;
        await RunSearchAsync();
    }

    public async Task SelectSearchResultForSmokeAsync(int index)
    {
        _searchSelectionFromCode = true;
        try
        {
            SearchResultList.SelectedIndex = index;
        }
        finally
        {
            _searchSelectionFromCode = false;
        }

        await ActivateSearchResultAsync(index);
    }

    public async Task SearchNextForSmokeAsync() => await MoveSearchOccurrenceAsync(1);

    public async Task SearchPreviousForSmokeAsync() => await MoveSearchOccurrenceAsync(-1);

#endif
    private async Task RunSearchAsync()
    {
        if (_document is null || _chestItemIndex is null) return;
        CancelSearchPositionScan();
        await Task.CompletedTask;
        string query = SearchBox.Text.Trim();
        ClearSearchFlash();
        if (query.Length == 0)
        {
            ResetSearchResults();
            SearchSummaryText.Text = "输入图格名或物品名。";
            return;
        }

        var rows = new List<SearchResultRow>();
        foreach (TileLegendItem tile in _allTileLegendItems.Where(item =>
                     item.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                     item.TileId.ToString(CultureInfo.InvariantCulture) == query))
        {
            rows.Add(new SearchResultRow("图格", tile.Name, $"全图 {tile.Count:N0} 格",
                tile.TileId, null, tile.Count));
        }

        ChestItemGroup[] groups = _chestItemIndex.Search(query).ToArray();
        foreach (ChestItemGroup group in groups)
        {
            rows.Add(new SearchResultRow("箱子物品", group.Name,
                $"共 {group.TotalStack:N0} 个 · {group.ChestCount:N0} 个箱子", null, group, 0));
        }

        _searchResults = rows;
        _searchResultIndex = -1;
        _searchOccurrenceIndex = -1;
        _searchOccurrences = [];
        _searchOccurrencesLimited = false;
        SearchResultList.ItemsSource = _searchResults;
        SearchResultList.SelectedIndex = -1;
        SearchResultList.Visibility = rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        SearchPreviousButton.IsEnabled = false;
        SearchNextButton.IsEnabled = false;
        SearchPositionText.Text = string.Empty;
        SearchSummaryText.Text = rows.Count == 0
            ? $"未找到匹配“{query}”的图格名或箱内物品。"
            : $"找到 {rows.Count} 项：图格 {rows.Count(row => row.TileId is not null)}、箱子物品 {groups.Length}。选择一项定位。";
        UpdateSearchResetButtonState();
    }

    private void ResetSearchResults()
    {
        CancelSearchPositionScan();
        _searchResults = [];
        _searchResultIndex = -1;
        _searchOccurrenceIndex = -1;
        _searchOccurrences = [];
        _searchOccurrencesLimited = false;
        SearchResultList.ItemsSource = null;
        SearchResultList.Visibility = Visibility.Collapsed;
        SearchPreviousButton.IsEnabled = false;
        SearchNextButton.IsEnabled = false;
        SearchPositionText.Text = string.Empty;
        UpdateSearchResetButtonState();
    }

    private void ResetSearchState()
    {
        _searchTilePositions.Clear();
        ResetSearchResults();
        SearchBox.Text = string.Empty;
        SearchSummaryText.Text = "输入图格名或物品名。";
        SearchPlaceholder.Visibility = Visibility.Visible;
        ClearSearchFlash();
        UpdateSearchResetButtonState();
    }

    private void UpdateSearchResetButtonState()
    {
        SearchResetButton.IsEnabled = _document is not null &&
            (!string.IsNullOrEmpty(SearchBox.Text) || _searchResults.Count > 0 || _searchFlashTile is not null);
    }

    private async Task ActivateSearchResultAsync(int index)
    {
        if (_document is null || index < 0 || index >= _searchResults.Count) return;
        CancelSearchPositionScan();
        SearchResultRow row = _searchResults[index];
        _searchResultIndex = index;
        _searchOccurrenceIndex = -1;
        _searchOccurrences = [];
        _searchOccurrencesLimited = false;
        if (row.TileId is int tileId)
        {
            if (!_searchTilePositions.TryGetValue(tileId, out (int X, int Y)[]? positions))
            {
                var scanCancellation = new CancellationTokenSource();
                _searchPositionScanCancellation = scanCancellation;
                SearchPositionText.Text = "正在后台扫描图格位置…";
                try
                {
                    positions = await Task.Run(
                        () => FindTilePositions(tileId, scanCancellation.Token),
                        scanCancellation.Token);
                    if (!ReferenceEquals(_searchPositionScanCancellation, scanCancellation)) return;
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                finally
                {
                    if (ReferenceEquals(_searchPositionScanCancellation, scanCancellation))
                        _searchPositionScanCancellation = null;
                    scanCancellation.Dispose();
                }
                _searchTilePositions[tileId] = positions;
            }

            _searchOccurrences = positions;
            _searchOccurrencesLimited = positions.Length < row.TotalCount;
        }
        else if (row.ChestGroup is { } group)
        {
            _searchOccurrences = group.ChestIndices
                .Select(chestIndex => _document.Chests[chestIndex])
                .Select(chest => (chest.X, chest.Y))
                .ToArray();
        }

        bool hasPositions = _searchOccurrences.Count > 0;
        SearchPreviousButton.IsEnabled = hasPositions;
        SearchNextButton.IsEnabled = hasPositions;
        if (!hasPositions)
        {
            SearchPositionText.Text = "没有可定位的位置";
            return;
        }
        await MoveSearchOccurrenceAsync(1);
    }

    private void CancelSearchPositionScan()
    {
        CancellationTokenSource? cancellation = _searchPositionScanCancellation;
        _searchPositionScanCancellation = null;
        cancellation?.Cancel();
    }

    private (int X, int Y)[] FindTilePositions(int tileId, CancellationToken cancellationToken)
    {
        const int limit = 50_000;
        var hits = new List<(int X, int Y)>();
        foreach (TileHit hit in _document!.Tiles.ScanTiles(cell => cell.IsActive && cell.TileId == tileId))
        {
            cancellationToken.ThrowIfCancellationRequested();
            hits.Add((hit.X, hit.Y));
            if (hits.Count >= limit) break;
        }

        hits.Sort((left, right) =>
        {
            int byY = left.Y.CompareTo(right.Y);
            return byY != 0 ? byY : left.X.CompareTo(right.X);
        });
        return hits.ToArray();
    }

    private async Task MoveSearchOccurrenceAsync(int direction)
    {
        int count = _searchOccurrences.Count;
        if (count == 0) return;
        _searchOccurrenceIndex = _searchOccurrenceIndex < 0
            ? (direction >= 0 ? 0 : count - 1)
            : (_searchOccurrenceIndex + direction + count) % count;
        (int x, int y) = _searchOccurrences[_searchOccurrenceIndex];
        string suffix = _searchOccurrencesLimited ? " · 仅前 50,000 处" : string.Empty;
        SearchPositionText.Text = $"第 {_searchOccurrenceIndex + 1:N0} / {count:N0} 处{suffix}";
        await LocateSearchTargetAsync(x, y);
    }

    private async Task LocateSearchTargetAsync(int tileX, int tileY)
    {
        if (_document is null) return;
        MapCanvas.CenterOnTile(tileX, tileY);
        await MapCanvas.WaitForCurrentFrameAsync();
        ShowSearchFlash(tileX, tileY);
    }

    private void ShowSearchFlash(int tileX, int tileY)
    {
        _searchFlashTile = (tileX, tileY);
        _searchFlashStep = 0;
        if (_searchFlashTimer is null)
        {
            _searchFlashTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            _searchFlashTimer.Tick += OnSearchFlashTimerTick;
        }
        UpdateSearchFlashPosition();
        SearchFlashRectangle.Visibility = Visibility.Visible;
        _searchFlashTimer.Stop();
        _searchFlashTimer.Start();
    }

    private void OnSearchFlashTimerTick(object? sender, EventArgs e)
    {
        if (_searchFlashTile is null)
        {
            _searchFlashTimer?.Stop();
            return;
        }

        _searchFlashStep++;
        if (_searchFlashStep >= 8)
        {
            _searchFlashTimer?.Stop();
            SearchFlashRectangle.Visibility = Visibility.Visible;
            return;
        }
        SearchFlashRectangle.Visibility = _searchFlashStep % 2 == 0
            ? Visibility.Visible
            : Visibility.Collapsed;
        UpdateSearchFlashPosition();
    }

    private void ClearSearchFlash()
    {
        _searchFlashTimer?.Stop();
        _searchFlashTile = null;
        SearchFlashRectangle.Visibility = Visibility.Collapsed;
    }

    private void UpdateSearchFlashPosition()
    {
        if (_searchFlashTile is not { } tile || ViewportInfo is not { } info)
        {
            if (_searchFlashTile is null) SearchFlashRectangle.Visibility = Visibility.Collapsed;
            return;
        }

        if (info.WidthPx <= 0 || info.HeightPx <= 0 || MapCanvas.ActualWidth <= 0) return;
        double dipPerPixel = MapCanvas.ActualWidth / info.WidthPx;
        double centerX = info.WidthPx / 2.0 + (tile.X + 0.5 - info.CenterTileX) * info.TilePixels;
        double centerY = info.HeightPx / 2.0 + (tile.Y + 0.5 - info.CenterTileY) * info.TilePixels;
        bool inside = tile.X >= info.VisibleTileMinX && tile.X <= info.VisibleTileMaxX &&
                      tile.Y >= info.VisibleTileMinY && tile.Y <= info.VisibleTileMaxY;
        if (!inside)
        {
            SearchFlashRectangle.Visibility = Visibility.Collapsed;
            return;
        }

        double side = Math.Clamp(info.TilePixels * dipPerPixel + 6, 18, 64);
        SearchFlashRectangle.Width = side;
        SearchFlashRectangle.Height = side;
        Canvas.SetLeft(SearchFlashRectangle, centerX * dipPerPixel - side / 2);
        Canvas.SetTop(SearchFlashRectangle, centerY * dipPerPixel - side / 2);
        SearchFlashRectangle.Visibility = Visibility.Visible;
    }

    private (double X, double Y, double TileDip)? TryGetTileDipPoint(int tileX, int tileY)
    {
        if (ViewportInfo is not { } info || MapCanvas.ActualWidth <= 0 || MapCanvas.ActualHeight <= 0 ||
            info.WidthPx <= 0 || info.HeightPx <= 0)
            return null;
        double scaleX = MapCanvas.ActualWidth / info.WidthPx;
        double scaleY = MapCanvas.ActualHeight / info.HeightPx;
        double px = info.WidthPx / 2.0 + (tileX + 0.5 - info.CenterTileX) * info.TilePixels;
        double py = info.HeightPx / 2.0 + (tileY + 0.5 - info.CenterTileY) * info.TilePixels;
        return (px * scaleX, py * scaleY, info.TilePixels * scaleX);
    }

    public bool MinimapVisible => MinimapPanel.Visibility == Visibility.Visible;
    public bool MinimapImageReady => MinimapImage.Source is not null;
    public int MinimapPixelWidth => _minimapBitmap?.Width ?? 0;
    public int MinimapPixelHeight => _minimapBitmap?.Height ?? 0;
    public int MinimapBuildCount => _minimapBuildCount;
    public double MinimapPanelPadding => MinimapPanel.Padding.Left;
    public bool MinimapHasCaptionText => FindDescendant<TextBlock>(MinimapPanel) is not null;
    public (double Left, double Top, double Width, double Height) MinimapViewportGeometry =>
        (Canvas.GetLeft(MinimapViewportRect), Canvas.GetTop(MinimapViewportRect),
            MinimapViewportRect.Width, MinimapViewportRect.Height);
    public bool MeasurementMode => _measurementMode;
    public string MeasurementReadout => MeasureReadoutText.Text;
    public bool MeasurementReadoutVisible => MeasureReadoutPanel.Visibility == Visibility.Visible;
    public bool MeasurementLineVisible =>
        MeasureRegionOutline.Visibility == Visibility.Visible;
    public bool MeasurementRegionVisible => MeasureRegionOutline.Visibility == Visibility.Visible;
    public (double Left, double Top, double Width, double Height) MeasurementRegionGeometry =>
        (Canvas.GetLeft(MeasureRegionOutline), Canvas.GetTop(MeasureRegionOutline),
            MeasureRegionOutline.Width, MeasureRegionOutline.Height);
    public (int X, int Y)? MeasurementStart => _measureA;
    public (int X, int Y)? MeasurementEnd => _measureB;
    public bool MeasurementFlashing => _measureFlashTimer?.IsEnabled == true;
    public bool MeasurementResultIsBesideButton =>
        MeasureReadoutPanel.Parent is Panel panel && panel.Children.Contains(MeasureReadoutPanel) &&
        ReferenceEquals(panel, MeasureButton.Parent);
    public bool MeasurementResultStyleMatchesOverlay =>
        ReferenceEquals(MeasureReadoutPanel.Style, ViewportOverlayPanel.Style) &&
        ReferenceEquals(MeasureReadoutText.Style, MapOverlayText.Style) &&
        MeasureReadoutPanel.Padding == ViewportOverlayPanel.Padding &&
        MeasureReadoutPanel.CornerRadius == ViewportOverlayPanel.CornerRadius &&
        MeasureReadoutText.FontSize == MapOverlayText.FontSize &&
        MeasureReadoutText.FontWeight == MapOverlayText.FontWeight &&
        MeasureReadoutText.Foreground == MapOverlayText.Foreground;
    public bool MeasurementOutlineFollowsSearchStyle =>
        (MeasureRegionOutline.Stroke as SolidColorBrush)?.Color ==
        (SearchFlashRectangle.Stroke as SolidColorBrush)?.Color &&
        MeasureRegionOutline.StrokeThickness == SearchFlashRectangle.StrokeThickness &&
        (MeasureRegionOutline.Fill as SolidColorBrush)?.Color ==
        (SearchFlashRectangle.Fill as SolidColorBrush)?.Color &&
        MeasureRegionOutline.StrokeDashArray is { Count: > 0 } &&
        SearchFlashRectangle.StrokeDashArray is null or { Count: 0 } &&
        MeasureRegionOutline.RadiusX == 0 && SearchFlashRectangle.RadiusX > 0;

    private void OnMapCanvasRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_document is null || _worldPath is null) return;
        if (_measurementMode || _measureA is not null || _measureB is not null)
        {
            CancelMeasurement();
            e.Handled = true;
        }
    }

    private void OnMeasureClick(object sender, RoutedEventArgs e)
    {
        if (_document is null) return;
        if (_measurementMode)
        {
            CancelMeasurement();
            return;
        }
        StopMeasurementFlash();
        _measureA = null;
        _measureB = null;
        _measurePreview = null;
        _measurementMode = true;
        MeasureButton.Content = "取消测距";
        UpdateMeasurementVisual();
    }

#if SMOKE_TESTS
    public void ToggleMeasurementForSmoke() => OnMeasureClick(this, new RoutedEventArgs());
    public void MeasureHoverForSmoke(int tileX, int tileY) => UpdateMeasurementPreview(tileX, tileY);
    public void MeasureClickForSmoke(int tileX, int tileY) => HandleMeasurementClick(tileX, tileY);
    public void CancelMeasurementForSmoke() => CancelMeasurement();

#endif
    private void HandleMeasurementClick(int tileX, int tileY)
    {
        if (!_measurementMode || !IsInsideWorld(tileX, tileY)) return;
        if (_measureA is null)
        {
            _measureA = (tileX, tileY);
            _measurePreview = (tileX, tileY);
            _measureB = null;
            UpdateMeasurementVisual();
            return;
        }
        _measureB = (tileX, tileY);
        _measurePreview = null;
        _measurementMode = false;
        MeasureButton.Content = "测距";
        UpdateMeasurementVisual();
        StartMeasurementFlash();
    }

    private void UpdateMeasurementPreview(int tileX, int tileY)
    {
        if (!_measurementMode || _measureA is null || !IsInsideWorld(tileX, tileY)) return;
        _measurePreview = (tileX, tileY);
        UpdateMeasurementVisual();
    }

    private void CancelMeasurement()
    {
        StopMeasurementFlash();
        _measurementMode = false;
        _measureA = null;
        _measureB = null;
        _measurePreview = null;
        MeasureButton.Content = "测距";
        UpdateMeasurementVisual();
    }

    private void StartMeasurementFlash()
    {
        if (_measureFlashTimer is null)
        {
            _measureFlashTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            _measureFlashTimer.Tick += OnMeasureFlashTimerTick;
        }

        _measureFlashStep = 0;
        _measureFlashVisible = true;
        _measureFlashTimer.Stop();
        _measureFlashTimer.Start();
    }

    private void StopMeasurementFlash()
    {
        _measureFlashTimer?.Stop();
        _measureFlashStep = 0;
        _measureFlashVisible = true;
    }

    private void OnMeasureFlashTimerTick(object? sender, EventArgs e)
    {
        if (_measurementMode || _measureB is null)
        {
            StopMeasurementFlash();
            UpdateMeasurementVisual();
            return;
        }

        _measureFlashStep++;
        if (_measureFlashStep >= 8)
        {
            _measureFlashTimer?.Stop();
            _measureFlashVisible = true;
            UpdateMeasurementVisual();
            return;
        }

        _measureFlashVisible = _measureFlashStep % 2 == 0;
        UpdateMeasurementVisual();
    }

    private void UpdateMeasurementVisual()
    {
        if (_measureA is not { } start)
        {
            MeasureReadoutPanel.Visibility = Visibility.Collapsed;
            MeasureReadoutText.Text = string.Empty;
            MeasureRegionOutline.Visibility = Visibility.Collapsed;
            return;
        }

        (int X, int Y)? end = _measurementMode ? _measurePreview : _measureB;
        if (end is not { } finish)
        {
            MeasureReadoutPanel.Visibility = Visibility.Collapsed;
            MeasureReadoutText.Text = string.Empty;
            MeasureRegionOutline.Visibility = Visibility.Collapsed;
            return;
        }

        int widthTiles = Math.Abs(finish.X - start.X);
        int heightTiles = Math.Abs(finish.Y - start.Y);
        MeasureReadoutPanel.Visibility = Visibility.Visible;
        MeasureReadoutText.Text = $"{widthTiles}x{heightTiles}";
        (double X, double Y, double TileDip)? a = TryGetTileDipPoint(start.X, start.Y);
        (double X, double Y, double TileDip)? b = TryGetTileDipPoint(finish.X, finish.Y);
        if (a is null || b is null)
        {
            MeasureRegionOutline.Visibility = Visibility.Collapsed;
            return;
        }

        double tileWidth = a.Value.TileDip;
        Canvas.SetLeft(MeasureRegionOutline, Math.Min(a.Value.X, b.Value.X) - tileWidth / 2);
        Canvas.SetTop(MeasureRegionOutline, Math.Min(a.Value.Y, b.Value.Y) - tileWidth / 2);
        MeasureRegionOutline.Width = (widthTiles + 1) * tileWidth;
        MeasureRegionOutline.Height = (heightTiles + 1) * tileWidth;
        MeasureRegionOutline.Visibility = _measureFlashVisible
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private void InitializeMinimap(WorldMinimapBitmap bitmap)
    {
        _minimapBitmap = bitmap;
        _minimapBuildCount++;
        BitmapSource source = BitmapSource.Create(
            bitmap.Width, bitmap.Height, 96, 96, PixelFormats.Bgra32, null,
            bitmap.Bgra32, bitmap.Width * 4);
        source.Freeze();
        MinimapImage.Source = source;
        MinimapHost.Width = bitmap.Width;
        MinimapHost.Height = bitmap.Height;
        MinimapPanel.Visibility = Visibility.Visible;
        _minimapDragging = false;
        UpdateMinimapViewportRect();
    }

    private void UpdateMinimapViewportRect()
    {
        if (_document is null || _minimapBitmap is null || ViewportInfo is not { } info ||
            info.TilePixels <= 0 || MinimapHost.Width <= 0 || MinimapHost.Height <= 0)
            return;
        double worldWidth = _document.Tiles.Width;
        double worldHeight = _document.Tiles.Height;
        double visibleWidth = info.WidthPx / info.TilePixels;
        double visibleHeight = info.HeightPx / info.TilePixels;
        double left = Math.Clamp(info.CenterTileX - visibleWidth / 2, 0, worldWidth);
        double top = Math.Clamp(info.CenterTileY - visibleHeight / 2, 0, worldHeight);
        double right = Math.Clamp(info.CenterTileX + visibleWidth / 2, 0, worldWidth);
        double bottom = Math.Clamp(info.CenterTileY + visibleHeight / 2, 0, worldHeight);
        if (right <= left) right = Math.Min(worldWidth, left + 1);
        if (bottom <= top) bottom = Math.Min(worldHeight, top + 1);
        double leftDip = left / worldWidth * MinimapHost.Width;
        double topDip = top / worldHeight * MinimapHost.Height;
        double widthDip = Math.Max(1, (right - left) / worldWidth * MinimapHost.Width);
        double heightDip = Math.Max(1, (bottom - top) / worldHeight * MinimapHost.Height);
        Canvas.SetLeft(MinimapViewportRect, leftDip);
        Canvas.SetTop(MinimapViewportRect, topDip);
        MinimapViewportRect.Width = widthDip;
        MinimapViewportRect.Height = heightDip;
    }

    private void OnMinimapMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_document is null || _minimapBitmap is null) return;
        _minimapDragging = true;
        MinimapOverlayCanvas.CaptureMouse();
        NavigateMinimapAtPoint(e.GetPosition(MinimapOverlayCanvas));
        e.Handled = true;
    }

    private void OnMinimapMouseMove(object sender, MouseEventArgs e)
    {
        if (!_minimapDragging) return;
        if (e.LeftButton == MouseButtonState.Pressed)
            NavigateMinimapAtPoint(e.GetPosition(MinimapOverlayCanvas));
        e.Handled = true;
    }

    private void OnMinimapMouseUp(object sender, MouseButtonEventArgs e)
    {
        _minimapDragging = false;
        if (MinimapOverlayCanvas.IsMouseCaptured) MinimapOverlayCanvas.ReleaseMouseCapture();
        e.Handled = true;
    }

    private void OnMinimapLostMouseCapture(object sender, MouseEventArgs e) =>
        _minimapDragging = false;

    private void NavigateMinimapAtPoint(Point point)
    {
        if (_document is null || _minimapBitmap is null ||
            MinimapHost.Width <= 0 || MinimapHost.Height <= 0)
            return;
        double fractionX = Math.Clamp(point.X / MinimapHost.Width, 0, 1);
        double fractionY = Math.Clamp(point.Y / MinimapHost.Height, 0, 1);
        int tileX = Math.Clamp((int)Math.Floor(fractionX * _document.Tiles.Width),
            0, _document.Tiles.Width - 1);
        int tileY = Math.Clamp((int)Math.Floor(fractionY * _document.Tiles.Height),
            0, _document.Tiles.Height - 1);
        if (ViewportInfo?.IsFitZoom == true)
            MapCanvas.CenterOnTile(tileX, tileY);
        else
            MapCanvas.CenterOnTilePreservingZoom(tileX, tileY);
    }

#if SMOKE_TESTS
    public async Task NavigateMinimapForSmokeAsync(double fractionX, double fractionY)
    {
        if (_document is null || _minimapBitmap is null) return;
        var point = new Point(
            Math.Clamp(fractionX, 0, 0.999999) * MinimapHost.Width,
            Math.Clamp(fractionY, 0, 0.999999) * MinimapHost.Height);
        NavigateMinimapAtPoint(point);
        await MapCanvas.WaitForCurrentFrameAsync();
    }

#endif
    private async void OnWindowDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (!e.Data.GetDataPresent(DataFormats.FileDrop) ||
            e.Data.GetData(DataFormats.FileDrop) is not string[] files)
            return;

        string? world = files.FirstOrDefault(file =>
            file.EndsWith(".wld", StringComparison.OrdinalIgnoreCase) && File.Exists(file));
        if (world is not null) await OpenWorldFromPathAsync(world);
    }

    private void OnWindowDragOver(object sender, DragEventArgs e)
    {
        bool hasWorld = e.Data.GetDataPresent(DataFormats.FileDrop) &&
                        e.Data.GetData(DataFormats.FileDrop) is string[] files &&
                        files.Any(file => file.EndsWith(".wld", StringComparison.OrdinalIgnoreCase));
        e.Effects = hasWorld ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnNavigationChecked(object sender, RoutedEventArgs e)
    {
        if (_suppressNavEvents || sender is not RadioButton button) return;
        if (button.Tag is string key) ShowPage(key);
    }

    private void ShowPage(string key)
    {
        _currentPage = key;
        MapPage.Visibility = key == "map" ? Visibility.Visible : Visibility.Collapsed;
        WorldPage.Visibility = key == "world" ? Visibility.Visible : Visibility.Collapsed;
        AboutPage.Visibility = key == "about" ? Visibility.Visible : Visibility.Collapsed;

        (string title, string subtitle) = key switch
        {
            "world" => ("世界信息", "来自 .wld 头部的世界参数与区段计数。"),
            "about" => ("指南与关于", "数据来源、许可和这个桌面外壳的边界。"),
            _ => ("地图浏览", "在世界上拖动、缩放，实时查看原始图格的颜色。"),
        };
        PageTitleText.Text = title;
        PageSubtitleText.Text = subtitle;
        UpdateHeaderResponsiveLayout();

        _suppressNavEvents = true;
        try
        {
            NavMap.IsChecked = key == "map";
            NavWorld.IsChecked = key == "world";
            NavAbout.IsChecked = key == "about";
        }
        finally
        {
            _suppressNavEvents = false;
        }

        if (key == "map")
        {
            _ = Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                if (_currentPage == "map") MapCanvas.RefreshForVisibility();
            }));
        }
    }

    private void OnZoomPresetClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string text }) return;
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double zoom))
            MapCanvas.SetZoom(zoom);
    }

    public string? TerraMapColorStyleId => _terraMapProfile?.StyleId;

    private TerraMapColorResolver CreateTerraMapResolver()
    {
        if (_document is null || _terraMapProfile is null)
            throw new InvalidOperationException("The world and TerraMap profile must be loaded first.");
        return new TerraMapColorResolver(_terraMapProfile, _document.Header, _document.Tiles);
    }

    private void UpdatePaletteLabels()
    {
        if (_colors is null) return;
        string name = _terraMapProfile?.DisplayName ?? _colors.PaletteId;
        InfoPaletteBadge.Text = $"颜色 {name}";
    }

    private uint GetLegendTileColor(int tileId)
    {
        if (_terraMapProfile is not null &&
            _terraMapProfile.GetTileColor(tileId, 0) is uint terraMapColor)
            return terraMapColor;
        return _colors!.GetTileColor(tileId);
    }

    private void OnFitClick(object sender, RoutedEventArgs e)
    {
        MapCanvas.FitToWindow();
    }

    private void OnRecenterClick(object sender, RoutedEventArgs e)
    {
        TryGoToSpawn();
    }

#if SMOKE_TESTS
    public bool GoToSpawnForSmoke() => TryGoToSpawn();

#endif
    private bool TryGoToSpawn()
    {
        if (MapCanvas.GoToSpawn()) return true;
        ShowSpawnPointUnavailable();
        return false;
    }

    private void OnSpawnPointUnavailable(object? sender, EventArgs e) => ShowSpawnPointUnavailable();

    private void ShowSpawnPointUnavailable()
    {
        ShowFeedback(FeedbackTone.Info, "没有可用的出生点",
            "当前世界的 SpawnX/SpawnY 缺失或无效，无法定位到出生点。", autoDismiss: true);
    }

    private void OnViewportHoverChanged(object? sender, ViewportHoverInfo? hover)
    {
        if (_document is null)
            return;
        if (hover is null || !IsInsideWorld(hover.TileX, hover.TileY))
        {
            _hoverTileX = -1;
            _hoverTileY = -1;
            _hoverTarget = null;
            if (_pinnedHover is null) ClearHoverDetails();
            return;
        }

        _hoverTileX = hover.TileX;
        _hoverTileY = hover.TileY;
        if (_measurementMode && _measureA is not null)
        {
            _measurePreview = (hover.TileX, hover.TileY);
            UpdateMeasurementVisual();
        }
        _hoverTarget = ResolveHoverTarget(hover.TileX, hover.TileY);
        if (_pinnedHover is null)
            ShowHoverTarget(_hoverTarget, hover.TileX, hover.TileY, pinned: false);
    }

    private void OnViewportHoverClicked(object? sender, ViewportHoverInfo? hover)
    {
        if (_document is null) return;
        if (_measurementMode)
        {
            if (hover is not null && IsInsideWorld(hover.TileX, hover.TileY))
                HandleMeasurementClick(hover.TileX, hover.TileY);
            return;
        }
        HoverTarget? clicked = hover is not null && IsInsideWorld(hover.TileX, hover.TileY)
            ? ResolveHoverTarget(hover.TileX, hover.TileY)
            : null;
        if (clicked is { } target)
        {
            _pinnedHover = _pinnedHover == target ? null : target;
            ShowHoverTarget(target, hover!.TileX, hover.TileY, pinned: _pinnedHover is not null);
        }
        else
        {
            if (_pinnedHover is null) return;
            _pinnedHover = null;
            if (hover is not null && IsInsideWorld(hover.TileX, hover.TileY))
                ShowHoverTarget(null, hover.TileX, hover.TileY, pinned: false);
            else
                ClearHoverDetails();
        }
    }

    private void OnUnpinHoverClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        CancelHoverPin();
    }

    private void CancelHoverPin()
    {
        if (_pinnedHover is null) return;
        _pinnedHover = null;
        RefreshHoverDisplay();
    }

    private void RefreshHoverDisplay()
    {
        if (_pinnedHover is { } pinned)
        {
            ShowHoverTarget(pinned,
                _hoverTileX >= 0 ? _hoverTileX : pinned.TileX,
                _hoverTileY >= 0 ? _hoverTileY : pinned.TileY,
                pinned: true);
        }
        else if (_hoverTileX >= 0 && _hoverTileY >= 0)
        {
            ShowHoverTarget(_hoverTarget, _hoverTileX, _hoverTileY, pinned: false);
        }
        else
        {
            ClearHoverDetails();
        }
    }

    private bool IsInsideWorld(int tileX, int tileY) =>
        _document is not null &&
        (uint)tileX < (uint)_document.Tiles.Width &&
        (uint)tileY < (uint)_document.Tiles.Height;

    private HoverTarget? ResolveHoverTarget(int tileX, int tileY)
    {
        if (!IsInsideWorld(tileX, tileY)) return null;
        if (_chestHits?.GetAt(tileX, tileY) is { } chestHit)
            return new HoverTarget(HoverTargetKind.Chest, chestHit.AnchorX, chestHit.AnchorY,
                chestHit.RecordIndex);

        TileCell cell = _document!.Tiles.GetTile(tileX, tileY);
        if (cell.IsActive) return new HoverTarget(HoverTargetKind.Tile, tileX, tileY);
        if (cell.WallId != 0) return new HoverTarget(HoverTargetKind.Wall, tileX, tileY);
        if (cell.Liquid != LiquidKind.None && cell.LiquidAmount > 0)
            return new HoverTarget(HoverTargetKind.Liquid, tileX, tileY);
        return null;
    }

    private void ShowHoverTarget(HoverTarget? target, int fallbackTileX, int fallbackTileY, bool pinned)
    {
        if (_document is null) return;
        int tileX = fallbackTileX;
        int tileY = fallbackTileY;
        ChestHit? chestHit = null;
        if (target is { Kind: HoverTargetKind.Chest } chestTarget)
        {
            chestHit = _chestHits?.Hits.FirstOrDefault(hit => hit.RecordIndex == chestTarget.ChestRecordIndex);
            if (chestHit is null)
            {
                target = null;
            }
            else
            {
                tileX = chestHit.AnchorX;
                tileY = chestHit.AnchorY;
            }
        }
        else if (target is { } value)
        {
            tileX = value.TileX;
            tileY = value.TileY;
        }

        if (!IsInsideWorld(tileX, tileY))
        {
            ClearHoverDetails();
            return;
        }
        TileCell cell = _document.Tiles.GetTile(tileX, tileY);
        HoverEmptyText.Visibility = Visibility.Collapsed;
        HoverDetailsPanel.Visibility = Visibility.Visible;
        HoverIdentityHeader.Visibility = Visibility.Visible;
        HoverPinnedBadge.Visibility = pinned ? Visibility.Visible : Visibility.Collapsed;
        HoverUnpinButton.Visibility = pinned ? Visibility.Visible : Visibility.Collapsed;

        string wallName = _displayNames?.GetWallName(cell.WallId) ?? $"墙 #{cell.WallId}";
        HoverWallText.Text = cell.WallId == 0 ? "无" : wallName;
        HoverLiquidText.Text = cell.Liquid == LiquidKind.None || cell.LiquidAmount == 0
            ? "无"
            : $"{LiquidZh(cell.Liquid)} · {cell.LiquidAmount * 100.0 / 255.0:0}%";

        HideHoverChest();
        if (chestHit is not null)
        {
            HoverObjectNameText.Text = ChestDisplayName(chestHit.Chest);
            ShowHoverChestContents(chestHit.Chest);
        }
        else if (target is { } resolved)
        {
            HoverObjectNameText.Text = HoverTargetName(resolved, cell);
        }
        else
        {
            HoverObjectNameText.Text = "无识别对象";
        }

        if (tileX != _displayedTileX || tileY != _displayedTileY)
            UpdateHoverBiome(tileX, tileY);
        _displayedTileX = tileX;
        _displayedTileY = tileY;
    }

    private string HoverTargetName(HoverTarget target, TileCell cell) => target.Kind switch
    {
        HoverTargetKind.Tile => _tileNames is null
            ? $"图格 #{cell.TileId}"
            : _tileStyleNames?.ResolveName(_tileNames, cell.TileId, cell.FrameU, cell.FrameV)
              ?? _tileNames.GetTileName(cell.TileId),
        HoverTargetKind.Wall => _displayNames?.GetWallName(cell.WallId) ?? $"墙 #{cell.WallId}",
        HoverTargetKind.Liquid => LiquidZh(cell.Liquid),
        _ => "无识别对象",
    };

    private string ChestDisplayName(Chest chest)
    {
        string chestName = _displayNames?.GetChestName(chest.Name) ?? "箱子";
        return chestName == "箱子" ? "宝箱" : $"宝箱 · {chestName}";
    }

    private void ClearHoverDetails()
    {
        _displayedTileX = -1;
        _displayedTileY = -1;
        _hoverTileX = -1;
        _hoverTileY = -1;
        HoverDetailsPanel.Visibility = Visibility.Collapsed;
        HoverEmptyText.Visibility = Visibility.Visible;
        HoverIdentityHeader.Visibility = Visibility.Collapsed;
        HoverPinnedBadge.Visibility = Visibility.Collapsed;
        HoverUnpinButton.Visibility = Visibility.Collapsed;
        HideHoverChest();
    }

    private void HideHoverChest()
    {
        HoverChestPanel.Visibility = Visibility.Collapsed;
        HoverChestItemsList.ItemsSource = null;
        HoverChestEmptyText.Visibility = Visibility.Collapsed;
        HoverChestTextureNoticeText.Visibility = Visibility.Collapsed;
    }

    private void ShowHoverChestContents(Chest chest)
    {
        HoverChestPanel.Visibility = Visibility.Visible;
        if (chest.Items.Count == 0)
        {
            HoverChestEmptyText.Text = "空箱";
            HoverChestEmptyText.Visibility = Visibility.Visible;
            return;
        }

        var rows = new List<HoverChestItemRow>(chest.Items.Count);
        bool missingIcon = false;
        foreach (ChestItem item in chest.Items.OrderBy(item => item.Slot))
        {
            string name = _itemNames?.GetItemName(item.ItemId) ?? $"物品 #{item.ItemId}";
            ImageSource? icon = LoadItemIcon(item.ItemId);
            missingIcon |= icon is null;
            rows.Add(new HoverChestItemRow(icon, name, $"×{item.Stack:N0}"));
        }
        HoverChestItemsList.ItemsSource = rows;
        if (missingIcon)
        {
            HoverChestTextureNoticeText.Text = rows.Any(row => row.Icon is not null)
                ? "部分物品贴图不可用，仅显示名称"
                : "贴图不可用，仅显示名称";
            HoverChestTextureNoticeText.Visibility = Visibility.Visible;
        }
    }

    private ImageSource? LoadItemIcon(int itemId)
    {
        if (itemId <= 0 || _textureSet is null) return null;
        if (_itemIconCache.TryGetValue(itemId, out ImageSource? cached)) return cached;
        ImageSource? icon = null;
        if (_textureSet.TryGetNamedTexture($"Item_{itemId}", out DecodedXnbTexture? texture) &&
            texture is not null)
        {
            // Some Terraria item icons are vertical animation sheets. Until the
            // optional frame metadata is available, draw the first square frame.
            int frameHeight = texture.Width > 0 && texture.Height > texture.Width &&
                              texture.Height % texture.Width == 0
                ? texture.Width
                : texture.Height;
            int width = texture.Width;
            int height = Math.Min(frameHeight, texture.Height);
            byte[] bgra = new byte[checked(width * height * 4)];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int source = (y * width + x) * 4;
                    int target = (y * width + x) * 4;
                    bgra[target] = texture.Rgba[source + 2];
                    bgra[target + 1] = texture.Rgba[source + 1];
                    bgra[target + 2] = texture.Rgba[source];
                    bgra[target + 3] = texture.Rgba[source + 3];
                }
            }
            BitmapSource iconSource = BitmapSource.Create(
                width, height, 96, 96, PixelFormats.Pbgra32, null, bgra, width * 4);
            iconSource.Freeze();
            icon = iconSource;
        }
        _itemIconCache[itemId] = icon;
        return icon;
    }

    private void UpdateHoverBiome(int tileX, int tileY)
    {
        if (_document is null || _biomeCatalog is null) return;
        NearbyBiomeResult result = _biomeCatalog.Classify(
            _document.Tiles, tileX, tileY,
            _document.Header.SeedFlags.HasFlag(WorldSeedFlags.SkyblockWorld));
        HoverBiomeText.Text = result.Matches.Count == 0
            ? "未知（证据不足）"
            : string.Join(" / ", result.Matches.Select(match =>
                match.IsFallback
                    ? $"{match.Name}（默认）"
                    : match.Approximate ? $"{match.Name}（近似）" : match.Name));
    }

    private void OnFrameRendered(object? sender, ViewportFrameInfo info)
    {
        int centerX = (int)Math.Floor(info.CenterTileX);
        int centerY = (int)Math.Floor(info.CenterTileY);
        string zoomText = info.Zoom.ToString("0.###", CultureInfo.InvariantCulture);
        string fitSuffix = info.IsFitZoom ? " · 适应窗口" : string.Empty;

        MapOverlayText.Text = $"X {centerX:N0}   ·   Y {centerY:N0}   ·   {zoomText}×{fitSuffix}";
        RefreshCommandStates();
        if (_searchFlashTile is not null) UpdateSearchFlashPosition();
        if (_measureA is not null) UpdateMeasurementVisual();
        if (_minimapBitmap is not null) UpdateMinimapViewportRect();
    }

    public string TextureStatusSummary => _textureStatusSummary ?? string.Empty;
    public bool TextureSetAvailable => _textureSet?.HasUsableDirectory == true;
    public int TextureFailureCount => _textureSet?.FailedTextureCount ?? 0;
    public string? TextureLastError => _textureSet?.LastError;
    public int TextureDecodedCount => _textureSet?.DecodedTextureCount ?? 0;
    public string TextureDiscoverySource => _textureDiscovery?.Source ?? string.Empty;
    public string? TextureDiscoveryWarning => _textureDiscovery?.Warning;
    public string? TextureSettingsPath => _textureSettings.SettingsPath;
    public string? SavedTextureRoot => _textureSettings.TextureRoot;
    public string PageNoticeSummary => PageNoticeBar.Visibility == Visibility.Visible ? PageNoticeText.Text : string.Empty;

    private void UpdateTextureStatus(bool showNotice)
    {
        if (TerrariaTextureLocator.IsDisabled() ||
            string.Equals(_textureDiscovery?.Source, "disabled", StringComparison.Ordinal))
        {
            _textureStatusSummary = "贴图：已由 TERRAMAP_DISABLE_TEXTURES 关闭；当前使用纯色渲染。";
            if (showNotice)
                ShowNotice("贴图已关闭（TERRAMAP_DISABLE_TEXTURES），当前使用纯色渲染。",
                    false, false, true);
            return;
        }
        if (_textureSet is null)
        {
            _textureStatusSummary =
                "贴图：未找到本机 Terraria 的 Content/Images（不随程序分发），回退纯色。" +
                "请指定 Terraria 安装目录，可把 TERRAMAP_TEXTURE_ROOT 指向安装根、Content 或 Content/Images。";
            if (showNotice)
            {
                string warning = _textureDiscovery?.Warning is { Length: > 0 } detail
                    ? $"（{detail}）"
                    : string.Empty;
                ShowNotice(
                    $"未找到 Terraria 安装{warning}。当前使用纯色渲染。请指定 Terraria 安装目录。",
                    showChooseTexture: true, showRetryTexture: true, canDismiss: true);
            }
            return;
        }
        TerrariaTextureSet set = _textureSet;
        if (!set.HasUsableDirectory)
        {
            _textureStatusSummary =
                $"贴图：{set.ImagesDirectory} 缺少 Tiles_0.xnb；回退 TerraMap 动态色。";
            if (showNotice)
            {
                ShowNotice(
                    $"Terraria 贴图目录不可用（{set.ImagesDirectory} 缺少 Tiles_0.xnb），已回退纯色。请指定 Terraria 安装目录。",
                    showChooseTexture: true, showRetryTexture: true, canDismiss: true);
            }
            return;
        }
        string failure = set.FailedTextureCount > 0
            ? $"缺失/错误 {set.FailedTextureCount} 个，缺失格回退动态色（{set.LastError}）。"
            : "缺失/错误为 0；缺失格回退动态色。";
        _textureStatusSummary =
            $"贴图：本机 Terraria XNB（{set.ImagesDirectory}，不随程序分发，© Re-Logic）。" +
            $"缩放≥0.5×（8px/图格）显示图格/墙/液体贴图；按邻接自动选帧，含墙缝、锚点与斜率；" +
            $"适应窗口用动态色。{failure}";
        if (showNotice && set.FailedTextureCount > 0)
        {
            ShowNotice(
                $"部分 Terraria 贴图无法读取（{set.FailedTextureCount} 个），缺失格已回退纯色。详情：{set.LastError}",
                showChooseTexture: true, showRetryTexture: true, canDismiss: true);
        }
        else if (showNotice)
        {
            if (!string.IsNullOrWhiteSpace(_textureDiscovery?.Warning))
            {
                ShowNotice(
                    $"{_textureDiscovery.Warning}。当前使用 {set.ImagesDirectory}。",
                    showChooseTexture: true, showRetryTexture: true, canDismiss: true);
            }
            else
            {
                HideNotice();
            }
        }
    }

    private void ShowNotice(
        string text,
        bool showChooseTexture,
        bool showRetryTexture,
        bool canDismiss)
    {
        PageNoticeText.Text = text;
        PageNoticeBar.Visibility = Visibility.Visible;
        ChooseTextureButton.Visibility = showChooseTexture ? Visibility.Visible : Visibility.Collapsed;
        RetryTextureButton.Visibility = showRetryTexture ? Visibility.Visible : Visibility.Collapsed;
        DismissNoticeButton.Visibility = canDismiss ? Visibility.Visible : Visibility.Collapsed;
    }

    private void HideNotice()
    {
        PageNoticeBar.Visibility = Visibility.Collapsed;
        PageNoticeText.Text = string.Empty;
    }

    private void OnDismissNoticeClick(object sender, RoutedEventArgs e) => HideNotice();

    private void OnChooseTextureClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "选择 Terraria 安装目录（安装根、Content 或 Content\\Images）",
            Multiselect = false,
        };
        if (dialog.ShowDialog(this) == true)
            ApplyTextureRoot(dialog.FolderName);
    }

    private void OnRetryTextureClick(object sender, RoutedEventArgs e)
    {
        TerrariaTextureDiscovery discovery = TerrariaTextureLocator.Discover(_textureSettings.TextureRoot);
        _textureDiscovery = discovery;
        if (discovery.ImagesDirectory is { } directory)
            ApplyTextureRoot(directory);
        else
            UpdateTextureStatus(showNotice: true);
    }

    private void ApplyTextureRoot(string candidate)
    {
        if (!TerrariaTextureLocator.TryNormalize(candidate, out string imagesDirectory))
        {
            ShowNotice(
                "所选目录不是可用的 Terraria 安装：请选择包含 Content\\Images\\Tiles_0.xnb 的安装根、Content 或 Images 目录。",
                showChooseTexture: true, showRetryTexture: true, canDismiss: true);
            return;
        }

        try
        {
            string colorsPath = ExportCliRunner.FindColorTable()
                ?? throw new FileNotFoundException("找不到图格颜色表（data/tile-color-table.json）。");
            TileTextureMetadata metadata = TileTextureMetadata.Load(
                Path.Combine(Path.GetDirectoryName(colorsPath)!, "tile-texture-metadata.json"));
            var set = new TerrariaTextureSet(imagesDirectory, metadata);
            _textureSet = set;
            _textureDiscovery = new TerrariaTextureDiscovery(imagesDirectory, "manual", null);
            _itemIconCache.Clear();
            MapCanvas.SetTextures(set);
            if (_document is not null) RefreshHoverDisplay();
            bool saved = _textureSettings.TrySaveTextureRoot(imagesDirectory, out string? warning);
            UpdateTextureStatus(showNotice: true);
            if (!saved || !string.IsNullOrWhiteSpace(warning))
            {
                ShowNotice(
                    $"已启用本机 Terraria 贴图：{imagesDirectory}。" +
                    (string.IsNullOrWhiteSpace(warning) ? string.Empty : $" {warning}"),
                    showChooseTexture: true, showRetryTexture: true, canDismiss: true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            ShowNotice(
                $"无法启用该目录的 Terraria 贴图：{exception.Message}。当前继续使用纯色渲染，请指定有效的 Terraria 安装目录。",
                showChooseTexture: true, showRetryTexture: true, canDismiss: true);
        }
    }

    private void OnViewportRenderFailed(object? sender, Exception exception)
    {
        ShowNotice($"视口渲染失败：{exception.Message}", false, false, true);
    }

    private void UpdateWorldBadges()
    {
        if (_document is null) return;
        WorldHeader header = _document.Header;
        NavWorldName.Text = header.WorldName;
        NavWorldMeta.Text = $"{header.TilesWide:N0} × {header.TilesHigh:N0} · {DifficultyZh(header.DifficultyName)}";
        Title = $"Terramap — {header.WorldName}";
    }

    private void PopulateTileLegend(IReadOnlyDictionary<int, long> histogram)
    {
        if (_colors is null) return;
        var entries = new List<TileLegendItem>(histogram.Count);
        long total = 0;

        foreach ((int tileId, long count) in histogram)
        {
            uint argb = GetLegendTileColor(tileId);
            var swatch = new SolidColorBrush(Color.FromArgb(
                (byte)Argb.Alpha(argb),
                (byte)Argb.Red(argb),
                (byte)Argb.Green(argb),
                (byte)Argb.Blue(argb)));
            swatch.Freeze();
            string name = _tileNames?.GetTileName(tileId) ?? $"图格 #{tileId}";
            string pinyinKey = _tilePinyin is not null && _tilePinyin.TryGetKey(tileId, out string key)
                ? key
                : string.Empty;
            entries.Add(new TileLegendItem(
                tileId,
                name,
                count,
                count.ToString("N0"),
                pinyinKey,
                swatch,
                $"图格 #{tileId} · #{argb:X8} · {count:N0} 格"));
            total += count;
        }

        _allTileLegendItems = TileLegendOrdering.Sort(
            entries, _tileLegendSortField,
            item => item.TileId, item => item.Name, item => item.Count, item => item.PinyinKey);
        TileLegendTotalCount = total;
        _selectedTileIds.Clear();
        TileLegendFilterBox.Text = string.Empty;
        ApplyTileLegendFilter();
    }

    private void OnTileLegendSortToggleClick(object sender, RoutedEventArgs e)
    {
        TileLegendSortField next = _tileLegendSortField == TileLegendSortField.Count
            ? TileLegendSortField.Name
            : TileLegendSortField.Count;
        ApplyTileLegendSort(next);
    }

    private void ApplyTileLegendSort(TileLegendSortField field)
    {
        _tileLegendSortField = field;
        TileLegendSortButton.Content = field == TileLegendSortField.Name ? "名称" : "数量";
        if (_allTileLegendItems.Count == 0) return;

        _allTileLegendItems = TileLegendOrdering.Sort(
            _allTileLegendItems, _tileLegendSortField,
            item => item.TileId, item => item.Name, item => item.Count, item => item.PinyinKey);
        ApplyTileLegendFilter();
        ScrollTileLegendToTop();
    }

    private void ScrollTileLegendToTop()
    {
        TileLegendList.UpdateLayout();
        FindDescendant<ScrollViewer>(TileLegendList)?.ScrollToTop();
    }

#if SMOKE_TESTS
    public void SetTileLegendSortForSmoke(int index)
    {
        if (index is < 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(index));
        ApplyTileLegendSort(index == 1 ? TileLegendSortField.Name : TileLegendSortField.Count);
    }

    public void ScrollTileLegendToEndForSmoke()
    {
        TileLegendList.UpdateLayout();
        FindDescendant<ScrollViewer>(TileLegendList)?.ScrollToEnd();
    }

#endif
    private void OnTileLegendFilterChanged(object? sender, TextChangedEventArgs e)
    {
        TileLegendFilterPlaceholder.Visibility = string.IsNullOrEmpty(TileLegendFilterBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;
        ApplyTileLegendFilter();
    }

    private void ApplyTileLegendFilter()
    {
        string query = TileLegendFilterBox.Text.Trim();
        IReadOnlyList<TileLegendItem> filtered;
        if (query.Length == 0)
        {
            filtered = _allTileLegendItems;
        }
        else
        {
            filtered = _allTileLegendItems
                .Where(item => item.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                               item.TileId.ToString(CultureInfo.InvariantCulture).Contains(query, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        _suppressLegendSelection = true;
        try
        {
            TileLegendList.ItemsSource = filtered;
            TileLegendList.UnselectAll();
            foreach (TileLegendItem item in filtered)
            {
                if (_selectedTileIds.Contains(item.TileId))
                    TileLegendList.SelectedItems.Add(item);
            }
        }
        finally
        {
            _suppressLegendSelection = false;
        }
        TileLegendEmptyText.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateTileLegendSelectionUi();
    }

    private void OnTileLegendSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressLegendSelection) return;
        foreach (TileLegendItem item in e.AddedItems.OfType<TileLegendItem>())
            _selectedTileIds.Add(item.TileId);
        foreach (TileLegendItem item in e.RemovedItems.OfType<TileLegendItem>())
            _selectedTileIds.Remove(item.TileId);
        UpdateTileLegendSelectionUi();
    }

    private void OnTileLegendResetClick(object sender, RoutedEventArgs e)
    {
        if (_selectedTileIds.Count == 0) return;
        _selectedTileIds.Clear();
        _suppressLegendSelection = true;
        try
        {
            TileLegendList.UnselectAll();
        }
        finally
        {
            _suppressLegendSelection = false;
        }
        UpdateTileLegendSelectionUi();
    }

    private void UpdateTileLegendSelectionUi()
    {
        TileLegendResetButton.IsEnabled = _selectedTileIds.Count > 0;
        MapCanvas.SetHighlightedTileIds(_selectedTileIds, _selectedTileIds
            .Where(_sparseTilePositions.ContainsKey)
            .ToDictionary(id => id, id => _sparseTilePositions[id]));
    }

    private void PopulateWorldInfo()
    {
        if (_document is null || _colors is null || _worldPath is null) return;
        WorldHeader header = _document.Header;
        long fileBytes = new FileInfo(_worldPath).Length;

        InfoWorldName.Text = header.WorldName;
        InfoWorldSubtitle.Text =
            $"{header.TilesWide:N0} × {header.TilesHigh:N0} 图格 · {DifficultyZh(header.DifficultyName)} · " +
            $"{(header.IsCrimson ? "猩红" : "腐化")} · {(header.IsHardMode ? "困难模式" : "普通模式")}";
        InfoVersionBadge.Text = header.KnownGameVersion is { Length: > 0 } known
            ? $"版本 {known}（{header.FileVersion}）"
            : $"文件版本 {header.FileVersion}";
        InfoFileBadge.Text = $"文件 {FormatBytes(fileBytes)}";
        UpdatePaletteLabels();

        WorldHeaderItems.ItemsSource = new InfoItem[]
        {
            new("文件名", Path.GetFileName(_worldPath)),
            new("文件大小", FormatBytes(fileBytes)),
            new("文件版本", header.FileVersion.ToString(CultureInfo.InvariantCulture)),
            new("已知发行版", header.KnownGameVersion ?? "—"),
            new("生成器版本", header.WorldGeneratorVersion.ToString(CultureInfo.InvariantCulture)),
            new("世界种子", string.IsNullOrWhiteSpace(header.Seed) ? "—" : header.Seed),
            new("难度", DifficultyZh(header.DifficultyName)),
            new("邪恶", header.IsCrimson ? "猩红" : "腐化"),
            new("困难模式", header.IsHardMode ? "是" : "否"),
            new("特殊种子标志", FormatSeedFlags(header.SeedFlags)),
            new("世界尺寸", $"{header.TilesWide:N0} × {header.TilesHigh:N0} 图格"),
            new("世界出生点", header.HasValidSpawnPoint
                ? $"{header.SpawnX}, {header.SpawnY}"
                : $"未记录或无效（SpawnX={header.SpawnX}, SpawnY={header.SpawnY}）"),
            new("世界标识（GUID）", header.WorldGuid.ToString("D")),
            new("世界编号", header.WorldId.ToString(CultureInfo.InvariantCulture)),
            new("路径", _worldPath),
            new("Boss / 事件状态", FormatWorldProgress(header)),
            new("已有 NPC", FormatWorldNpcNames()),
        };

        WorldContentItems.ItemsSource = new InfoItem[]
        {
            new("宝箱", _document.Chests.Count.ToString("N0")),
            new("告示牌", _document.Signs.Count.ToString("N0")),
            new("非玩家角色", _document.Npcs.Count.ToString("N0")),
            new("微光城镇非玩家角色记录", _document.ShimmeredTownNpcIds.Count.ToString("N0")),
            new("图格区块", $"{_document.Tiles.ChunkCountX} × {_document.Tiles.ChunkCountY} = " +
                               $"{((long)_document.Tiles.ChunkCountX * _document.Tiles.ChunkCountY):N0}"),
        };

        UpdateFavoriteButtonState();
    }

    private string FormatWorldNpcNames()
    {
        string[] names = WorldNpcNames.ToArray();
        return names.Length == 0 ? "未发现城镇 NPC 记录" : string.Join("、", names);
    }

    private static string FormatWorldProgress(WorldHeader header)
    {
        WorldProgress progress = header.Progress;
        var defeated = new List<string>();
        var pending = new List<string>();
        void Add(string name, bool downed)
        {
            (downed ? defeated : pending).Add(name);
        }

        Add("克苏鲁之眼", progress.DownedBoss1);
        Add("世界吞噬怪 / 克苏鲁之脑", progress.DownedBoss2);
        Add("骷髅王", progress.DownedBoss3);
        Add("蜂王", progress.DownedQueenBee);
        Add("毁灭者", progress.DownedMechBoss1);
        Add("双子魔眼", progress.DownedMechBoss2);
        Add("机械骷髅王", progress.DownedMechBoss3);
        Add("史莱姆王", progress.DownedSlimeKing);
        Add("世纪之花", progress.DownedPlantBoss);
        Add("石巨人", progress.DownedGolem);
        Add("哥布林军队", progress.DownedGoblins);
        Add("小丑", progress.DownedClown);
        Add("雪人军团", progress.DownedFrost);
        Add("海盗入侵", progress.DownedPirates);
        if (progress.DownedMechBossAny) defeated.Add("任一机械 Boss");
        return string.Join('\n',
            $"已击败：{(defeated.Count == 0 ? "无" : string.Join("、", defeated))}",
            $"未击败：{(pending.Count == 0 ? "无" : string.Join("、", pending))}",
            "后期Boss/节日事件：未记录（当前版本尚未解析）");
    }

    private void UpdateFavoriteButtonState()
    {
        bool hasWorld = _document is not null && _worldPath is not null;
        FavoriteWorldButton.IsEnabled = hasWorld;
        CopySeedButton.IsEnabled = hasWorld &&
            !string.IsNullOrWhiteSpace(_document?.Header.Seed);
        bool favorite = IsCurrentWorldFavorite;
        FavoriteWorldButton.Content = favorite ? "★ 已收藏" : "☆ 收藏世界";
        FavoriteWorldButton.ToolTip = favorite ? "取消收藏当前世界" : "把当前世界加入收藏";
        AutomationProperties.SetName(FavoriteWorldButton,
            favorite ? "取消收藏当前世界" : "收藏当前世界");
    }

    private void OnCopySeedClick(object sender, RoutedEventArgs e)
    {
        if (_document is null) return;
        string seed = _document.Header.Seed;
        if (string.IsNullOrWhiteSpace(seed))
        {
            ShowFeedback(FeedbackTone.Info, "没有可复制的种子", "当前世界的种子为空。", autoDismiss: true);
            return;
        }
        try
        {
            Clipboard.SetText(seed);
            ShowFeedback(FeedbackTone.Success, "已复制世界种子", seed, autoDismiss: true);
        }
        catch (Exception exception) when (exception is System.Runtime.InteropServices.COMException or
                                              System.Runtime.InteropServices.ExternalException)
        {
            ShowFeedback(FeedbackTone.Error, "复制种子失败", exception.Message, autoDismiss: true);
        }
    }

#if SMOKE_TESTS
    public void CopySeedForSmoke() => OnCopySeedClick(this, new RoutedEventArgs());

    public void ToggleFavoriteForSmoke() => OnFavoriteWorldClick(this, new RoutedEventArgs());

    public WorldPickerWindow CreateWorldPickerForSmoke() =>
        new(() => BuildWorldPickerSearchResult(string.IsNullOrEmpty(_worldPath)
            ? null
            : Path.GetDirectoryName(_worldPath)));

#endif
    private void OnFavoriteWorldClick(object sender, RoutedEventArgs e)
    {
        if (_document is null || _worldPath is null) return;
        bool favorite = !IsCurrentWorldFavorite;
        _textureSettings.SetFavorite(_document, _worldPath, favorite, DateTimeOffset.UtcNow);
        UpdateFavoriteButtonState();
        ShowFeedback(FeedbackTone.Info, favorite ? "已收藏世界" : "已取消收藏",
            _document.Header.WorldName, autoDismiss: true);
    }

    private void OnSaveViewportClick(object sender, RoutedEventArgs e)
    {
        SaveCurrentViewport();
    }

    private void SaveCurrentViewport()
    {
        if (_document is null || _worldPath is null || MapCanvas.LastFrameInfo is null) return;
        ViewportFrameInfo info = MapCanvas.LastFrameInfo;
        int centerX = (int)Math.Floor(info.CenterTileX);
        int centerY = (int)Math.Floor(info.CenterTileY);
        string zoomText = info.Zoom.ToString("0.###", CultureInfo.InvariantCulture);
        string stem = Path.GetFileNameWithoutExtension(_worldPath);
        var dialog = new SaveFileDialog
        {
            Title = "保存窗口",
            Filter = "PNG 图像 (*.png)|*.png",
            DefaultExt = ".png",
            AddExtension = true,
            FileName = $"{stem}-视口-{centerX}-{centerY}-缩放{zoomText}.png",
            InitialDirectory = Path.GetDirectoryName(_worldPath) ?? Environment.CurrentDirectory,
        };
        if (dialog.ShowDialog(this) != true) return;

        try
        {
            SaveViewportSnapshotWithOverlays(dialog.FileName);
            ShowFeedback(FeedbackTone.Success, "保存窗口完成", $"输出：{dialog.FileName}",
                autoDismiss: true);
        }
        catch (Exception exception)
        {
            ShowFeedback(FeedbackTone.Error, "保存窗口失败",
                $"错误：{exception.Message}\n输出：{dialog.FileName}", exception.ToString());
        }
    }

    private async void OnExportMapClick(object sender, RoutedEventArgs e)
    {
        if (_document is null || _worldPath is null || _exporting) return;
        if (_cliPath is null)
        {
            ShowFeedback(FeedbackTone.Error, "导出地图失败",
                "未找到 terrascope.exe。请把命令行程序与桌面外壳放在同一目录，或先构建命令行的 Release 输出。");
            return;
        }

        const int pixelsPerTile = 1;
        const string extension = ".png";
        var dialog = new SaveFileDialog
        {
            Title = "导出地图",
            Filter = "PNG 图像 (*.png)|*.png",
            DefaultExt = extension,
            AddExtension = true,
            OverwritePrompt = true,
            FileName = $"{Path.GetFileNameWithoutExtension(_worldPath)}-地图-每图格{pixelsPerTile}像素{extension}",
            InitialDirectory = Path.GetDirectoryName(_worldPath) ?? Environment.CurrentDirectory,
        };
        if (dialog.ShowDialog(this) != true) return;

        string outputPath = dialog.FileName;
        if (!outputPath.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            outputPath = Path.ChangeExtension(outputPath, extension);

        await RunMapExportAsync(outputPath);
    }

    private async Task RunMapExportAsync(string outputPath)
    {
        if (_document is null || _worldPath is null || _cliPath is null || _exporting) return;

        const int pixelsPerTile = 1;
        string worldPath = _worldPath;
        string cliPath = _cliPath;
        HideFeedback();
        _exporting = true;
        _exportCancellation = new CancellationTokenSource();
        ExportBusyText.Text = "正在导出地图…";
        RefreshCommandStates();
        UpdateHeaderResponsiveLayout();

        try
        {
            ExportCliResult result = await ExportCliRunner.RunAsync(
                cliPath,
                worldPath,
                outputPath,
                pixelsPerTile,
                _exportCancellation.Token);

            if (result.Canceled)
            {
                ShowFeedback(FeedbackTone.Info, "已取消导出地图",
                    $"输出文件可能尚未生成：{outputPath}", autoDismiss: true);
            }
            else if (result.ExitCode == 0)
            {
                ShowFeedback(FeedbackTone.Success, "导出地图完成", $"输出：{outputPath}",
                    autoDismiss: true);
            }
            else
            {
                bool outputExists = File.Exists(outputPath);
                ShowFeedback(
                    FeedbackTone.Error,
                    $"导出地图失败（退出码 {result.ExitCode}）",
                    $"说明：{DescribeExportExitCode(result.ExitCode)}\n" +
                    $"错误摘要：{SummarizeExportError(result)}\n" +
                    $"输出：{outputPath}（{(outputExists ? "已生成，可能不完整" : "未生成")}）",
                    BuildExportDetails(worldPath, outputPath, result, null));
            }
        }
        catch (Exception exception)
        {
            ShowFeedback(
                FeedbackTone.Error,
                "导出地图失败",
                $"错误：{exception.Message}\n输出：{outputPath}",
                BuildExportDetails(worldPath, outputPath, null, exception));
        }
        finally
        {
            _exportCancellation.Dispose();
            _exportCancellation = null;
            _exporting = false;
            ExportBusyText.Text = "正在导出地图…";
            RefreshCommandStates();
            UpdateHeaderResponsiveLayout();
        }
    }

    private void OnCancelExportClick(object sender, RoutedEventArgs e)
    {
        if (!_exporting) return;
        _exportCancellation?.Cancel();
        HeaderCancelExportButton.IsEnabled = false;
        ExportBusyText.Text = "正在取消导出…";
    }

    private static string DescribeExportExitCode(int exitCode) => exitCode switch
    {
        1 => "内部错误或验收断言失败",
        2 => "命令或参数错误",
        3 => "世界文件格式错误或不支持的版本",
        4 => "文件 I/O 或数据表错误",
        5 => "需要先用 Terraria 服务端生成世界",
        _ => "未知错误",
    };

    private static string SummarizeExportError(ExportCliResult result)
    {
        string text = string.IsNullOrWhiteSpace(result.StandardError)
            ? result.StandardOutput
            : result.StandardError;
        string[] lines = text.Split(
            ["\r\n", "\n", "\r"],
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string? summary = lines.FirstOrDefault(line =>
                             line.StartsWith("error", StringComparison.OrdinalIgnoreCase) ||
                             line.Contains("Exception", StringComparison.OrdinalIgnoreCase))
                         ?? lines.LastOrDefault();
        if (string.IsNullOrWhiteSpace(summary)) return "命令行没有提供错误摘要";
        return summary.Length <= 240 ? summary : summary[..239] + "…";
    }

    private static string BuildExportDetails(
        string worldPath,
        string outputPath,
        ExportCliResult? result,
        Exception? exception)
    {
        var detail = new StringBuilder();
        detail.AppendLine("操作：导出地图");
        detail.AppendLine($"世界：{worldPath}");
        detail.AppendLine($"输出：{outputPath}");
        string commandLine =
            $"terrascope export \"{worldPath}\" --output \"{outputPath}\" --pixels-per-tile 1";
        detail.AppendLine($"命令行：{commandLine}");
        if (result is not null)
            detail.AppendLine($"退出码：{result.ExitCode}（{DescribeExportExitCode(result.ExitCode)}）");
        if (exception is not null)
            detail.AppendLine($"异常：{exception}");
        if (result is not null)
        {
            detail.AppendLine();
            detail.AppendLine("--- stdout ---");
            detail.AppendLine(result.StandardOutput.Trim());
            detail.AppendLine();
            detail.AppendLine("--- stderr ---");
            detail.AppendLine(result.StandardError.Trim());
        }
        return detail.ToString();
    }

    private void ShowFeedback(
        FeedbackTone tone,
        string title,
        string message,
        string? details = null,
        bool autoDismiss = false)
    {
        _feedbackTimer.Stop();
        _feedbackDetails = details;
        FeedbackTitleText.Text = title;
        FeedbackMessageText.Text = message;
        FeedbackDetailsButton.Visibility = details is null ? Visibility.Collapsed : Visibility.Visible;
        FeedbackTitleText.SetResourceReference(TextBlock.ForegroundProperty,
            tone == FeedbackTone.Error ? "Brush.Error" : "Brush.TextPrimary");
        FeedbackToast.SetResourceReference(Border.BorderBrushProperty,
            tone == FeedbackTone.Error ? "Brush.Error" :
            tone == FeedbackTone.Success ? "Brush.Success" : "Brush.ControlBorder");
        FeedbackToast.Visibility = Visibility.Visible;
        if (autoDismiss) _feedbackTimer.Start();
    }

    private void HideFeedback()
    {
        _feedbackTimer.Stop();
        FeedbackToast.Visibility = Visibility.Collapsed;
        _feedbackDetails = null;
    }

    private void OnFeedbackTimerTick(object? sender, EventArgs e) => HideFeedback();

    private void OnFeedbackDismissClick(object sender, RoutedEventArgs e) => HideFeedback();

    private void OnFeedbackDetailsClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_feedbackDetails)) return;
        var dialog = new ExportDetailsWindow(FeedbackTitleText.Text, _feedbackDetails)
        {
            Owner = this,
        };
        dialog.ShowDialog();
    }

    private void RefreshCommandStates()
    {
        bool loaded = _document is not null;
        bool hasFrame = loaded && MapCanvas.LastFrameInfo is not null;
        ViewportFrameInfo? frame = MapCanvas.LastFrameInfo;

        EmptyState.Visibility = loaded ? Visibility.Collapsed : Visibility.Visible;
        ZoomPanel.IsEnabled = loaded;
        ZoomOneButton.IsEnabled = loaded && frame is not null && frame.FitZoom <= 1.0 + 1e-9;
        ZoomHalfButton.IsEnabled = loaded && frame is not null && frame.FitZoom <= 0.5 + 1e-9;
        bool validSpawn = loaded && _document!.Header.HasValidSpawnPoint;
        RecenterButton.IsEnabled = validSpawn;
        RecenterButton.ToolTip = validSpawn
            ? "出生点（1× 居中 · Home 键）"
            : "没有可用的出生点（SpawnX/SpawnY 缺失或无效）";
        MeasureButton.IsEnabled = loaded && !_exporting && !_loading;
        HeaderSaveWindowButton.IsEnabled = hasFrame && !_exporting && !_loading;
        HeaderExportMapButton.IsEnabled = loaded && _cliPath is not null && !_exporting && !_loading;
        HeaderExportMapButton.Visibility = _exporting ? Visibility.Collapsed : Visibility.Visible;
        ExportBusyPanel.Visibility = _exporting ? Visibility.Visible : Visibility.Collapsed;
        HeaderCancelExportButton.IsEnabled = _exporting &&
                                             _exportCancellation is { IsCancellationRequested: false };
        HeaderOpenButton.IsEnabled = !_loading && !_exporting;
        EmptyOpenButton.IsEnabled = !_loading && !_exporting;
    }

    private void SetBusy(bool busy, string title = "", string detail = "")
    {
        BusyOverlay.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        if (busy)
        {
            BusyTitle.Text = title;
            BusyDetail.Text = detail;
        }
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && (_measurementMode || _measureA is not null || _measureB is not null))
        {
            e.Handled = true;
            CancelMeasurement();
            return;
        }
        if (e.Key == Key.Escape && _pinnedHover is not null)
        {
            e.Handled = true;
            CancelHoverPin();
            return;
        }
        if (e.Key == Key.O && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            e.Handled = true;
            _ = ChooseAndOpenWorldAsync();
        }
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        _exportCancellation?.Cancel();
        MapCanvas.ReleaseSession();
    }

    private static string DifficultyZh(string difficultyName) => difficultyName switch
    {
        "Classic" => "经典",
        "Expert" => "专家",
        "Master" => "大师",
        "Journey" => "旅行",
        _ => "未知",
    };

    private static string LiquidZh(LiquidKind liquid) => liquid switch
    {
        LiquidKind.Water => "水",
        LiquidKind.Lava => "熔岩",
        LiquidKind.Honey => "蜂蜜",
        LiquidKind.Shimmer => "微光",
        _ => "无",
    };

    private static string FormatSeedFlags(WorldSeedFlags flags)
    {
        var names = new List<string>();
        if (flags.HasFlag(WorldSeedFlags.DrunkWorld)) names.Add("醉酒世界");
        if (flags.HasFlag(WorldSeedFlags.GoodWorld)) names.Add("祝福世界");
        if (flags.HasFlag(WorldSeedFlags.TenthAnniversaryWorld)) names.Add("十周年世界");
        if (flags.HasFlag(WorldSeedFlags.DontStarveWorld)) names.Add("饥荒世界");
        if (flags.HasFlag(WorldSeedFlags.NotTheBeesWorld)) names.Add("无蜂世界");
        if (flags.HasFlag(WorldSeedFlags.RemixWorld)) names.Add("混搭世界");
        if (flags.HasFlag(WorldSeedFlags.NoTrapsWorld)) names.Add("无陷阱世界");
        if (flags.HasFlag(WorldSeedFlags.ZenithWorld)) names.Add("天顶世界");
        if (flags.HasFlag(WorldSeedFlags.SkyblockWorld)) names.Add("空岛世界");
        return names.Count == 0 ? "无" : string.Join(" · ", names);
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes:N0} B";
        double kilobytes = bytes / 1024.0;
        if (kilobytes < 1024) return $"{kilobytes:N1} KB";
        return $"{kilobytes / 1024.0:N1} MB";
    }

    private enum FeedbackTone
    {
        Info,
        Success,
        Error,
    }

    private enum HoverTargetKind
    {
        Tile,
        Wall,
        Liquid,
        Chest,
    }

    private readonly record struct HoverTarget(
        HoverTargetKind Kind,
        int TileX,
        int TileY,
        int ChestRecordIndex = -1);

    public sealed record ClickableControlAudit(
        string Kind,
        string Label,
        double BorderThickness,
        double MinHeight,
        double MinWidth,
        bool HasFocusVisualStyle,
        bool IsEnabled,
        double ActualWidth,
        double ActualHeight,
        string Background,
        string BorderBrush,
        string Foreground);

    private sealed record InfoItem(string Label, string Value);

    private sealed record SearchResultRow(
        string Kind,
        string Title,
        string Detail,
        int? TileId,
        ChestItemGroup? ChestGroup,
        long TotalCount);

    private sealed record HoverChestItemRow(ImageSource? Icon, string Name, string Quantity);

    private sealed record TileLegendItem(
        int TileId,
        string Name,
        long Count,
        string CountText,
        string PinyinKey,
        SolidColorBrush Swatch,
        string Tooltip);
}
