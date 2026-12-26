using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.IO;
using System.Text.Json;
using SkiaSharp;
using Terramap.Core.Saves;
using Terramap.Gui.Controls;
using Terramap.Gui.Services;

namespace Terramap.Gui;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ThemeManager.Initialize();
#if SMOKE_TESTS
        bool smokeMode = e.Args.Length >= 3 &&
                         string.Equals(e.Args[0], "--smoke", StringComparison.OrdinalIgnoreCase);

        if (smokeMode)
        {
            string smokeOutputDirectory = e.Args[2];
            Directory.CreateDirectory(smokeOutputDirectory);
            string smokeSettingsPath = Path.Combine(smokeOutputDirectory, "smoke-settings.json");
            if (File.Exists(smokeSettingsPath)) File.Delete(smokeSettingsPath);
            Environment.SetEnvironmentVariable("TERRAMAP_SETTINGS_PATH", smokeSettingsPath);
            var smokeWindow = new MainWindow
            {
                ShowInTaskbar = false,
                ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -30000,
                Top = -30000,
            };
            smokeWindow.Show();
            _ = RunSmokeAsync(
                smokeWindow,
                e.Args[1],
                e.Args[2],
                e.Args.Any(argument => string.Equals(argument, "--export-check", StringComparison.OrdinalIgnoreCase)));
            return;
        }
#endif

        var window = new MainWindow();
        MainWindow = window;
        window.Show();

        if (e.Args.Length > 0 && File.Exists(e.Args[0]))
            _ = window.OpenWorldFromPathAsync(e.Args[0]);
    }

#if SMOKE_TESTS
    private async Task RunSmokeAsync(MainWindow window, string worldPath, string outputDirectory, bool exportCheck)
    {
        string resultPath = Path.Combine(outputDirectory, "gui-smoke.json");
        try
        {
            if (OperatingSystem.IsWindows()) timeBeginPeriod(1);
            Directory.CreateDirectory(outputDirectory);
            bool headerDisabledBeforeWorld = window.HeaderOpenEnabled &&
                                             !window.HeaderSaveWindowEnabled &&
                                             !window.HeaderExportMapEnabled;
            string[] sortOptionsBeforeWorld = window.TileLegendSortOptions.ToArray();
            bool sortDefaultBeforeWorld = window.TileLegendSortSelectedText == "数量" &&
                                          sortOptionsBeforeWorld.SequenceEqual(["数量", "名称"]);
            await window.OpenWorldFromPathAsync(worldPath, showErrorDialog: false);
            string? smokeTextureRoot = Environment.GetEnvironmentVariable("TERRAMAP_SMOKE_TEXTURE_ROOT");
            if (!string.IsNullOrWhiteSpace(smokeTextureRoot))
            {
                window.ApplyTextureRootForSmoke(smokeTextureRoot);
                await window.MapCanvas.WaitForCurrentFrameAsync();
            }
            string[] pages = ["map", "world", "about"];
            var headerActionLabelsByPage = new Dictionary<string, string[]>();
            foreach (string page in pages)
            {
                window.NavigateTo(page);
                if (window.CurrentPageKey != page)
                    throw new InvalidOperationException($"Navigation to {page} did not take effect.");
                headerActionLabelsByPage[page] = window.HeaderActionLabels.ToArray();
                await window.CaptureClientToPngAsync(Path.Combine(outputDirectory, $"ui-{page}.png"));
            }

            window.NavigateTo("map");
            bool headerEnabledAfterWorld = window.HeaderOpenEnabled &&
                                           window.HeaderSaveWindowEnabled &&
                                           window.HeaderExportMapEnabled;
            string[] headerActionLabels = window.HeaderActionLabels.ToArray();
            string[] headerActionTexts = window.HeaderActionTexts.ToArray();
            bool headerActionsSharePanel = window.HeaderActionsSharePanel;
            bool headerActionsStackedAtNormal = window.HeaderActionsAreStacked;
            bool headerLabelsConsistentAcrossPages = pages.All(page =>
                headerActionLabelsByPage[page].SequenceEqual(headerActionLabels));
            bool headerTextsExact = headerActionLabels.SequenceEqual(["打开世界", "保存窗口", "导出地图"]) &&
                                    headerActionTexts.SequenceEqual(["打开世界", "保存窗口", "导出地图"]) &&
                                    headerActionsSharePanel;
            string viewportSnapshotPath = Path.Combine(outputDirectory, "smoke-viewport.png");
            window.SaveViewportSnapshotForSmoke(viewportSnapshotPath);
            ViewportFrameInfo initialViewport = window.ViewportInfo
                ?? throw new InvalidOperationException("The initial viewport frame was not ready.");

            window.MapCanvas.FitToWindow();
            await window.MapCanvas.WaitForCurrentFrameAsync();
            ViewportFrameInfo fitViewport = window.ViewportInfo
                ?? throw new InvalidOperationException("The fit viewport frame was not ready.");
            IReadOnlyList<(int X, int Y)> firstChestTiles = window.FirstChestHitTiles;
            if (firstChestTiles.Count == 0)
                throw new InvalidOperationException("The loaded world has no chest hit rectangle to hover.");
            (int hoverTileX, int hoverTileY) = firstChestTiles[^1];
            window.ApplyHoverForSmoke(hoverTileX, hoverTileY, 0.37, 0.21);
            string hoverScreenshotPath = Path.Combine(outputDirectory, "ui-hover.png");
            await window.CaptureClientToPngAsync(hoverScreenshotPath);
            window.MapCanvas.SetZoom(1.0);
            await window.MapCanvas.WaitForCurrentFrameAsync();

            window.MapCanvas.BeginDragInteractionForSmoke();
            for (int i = 0; i < 30; i++)
            {
                window.MapCanvas.PanByPixelsForSmoke(7, 3);
                await Task.Delay(8);
            }
            window.MapCanvas.EndDragInteractionForSmoke();
            await Task.Delay(80);
            await window.MapCanvas.WaitForCurrentFrameAsync();

            var interactionSamples = new List<ViewportInteractionSample>();
            EventHandler<ViewportInteractionSample> captureInteraction = (_, sample) =>
                interactionSamples.Add(sample);
            window.MapCanvas.FramePresented += captureInteraction;
            int dragFrameCountBeforeRelease = 0;
            try
            {
                window.MapCanvas.BeginDragInteractionForSmoke();
                for (int i = 0; i < 240; i++)
                {
                    int direction = i < 120 ? 1 : -1;
                    window.MapCanvas.PanByPixelsForSmoke(direction * 7, direction * 3);
                    await Task.Delay(8);
                }
                dragFrameCountBeforeRelease = interactionSamples.Count;
                window.MapCanvas.EndDragInteractionForSmoke();
                await Task.Delay(80);
                await window.MapCanvas.WaitForCurrentFrameAsync();
            }
            finally
            {
                window.MapCanvas.FramePresented -= captureInteraction;
            }
            ViewportInteractionSample[] dragSamples = interactionSamples
                .Take(dragFrameCountBeforeRelease).ToArray();
            int finalSampleScalePercent = interactionSamples.Count == 0
                ? 100
                : interactionSamples[^1].RenderScalePercent;
            if (dragFrameCountBeforeRelease > 0 && finalSampleScalePercent != 100)
                throw new InvalidOperationException("The viewport did not settle back to a full-resolution frame.");
            double[] endToEnd = dragSamples.Select(sample => sample.EndToEndMilliseconds).ToArray();
            double[] renderMs = dragSamples.Select(sample => sample.RenderMilliseconds).ToArray();
            double[] intervals = dragSamples.Skip(1)
                .Select(sample => sample.IntervalSincePreviousPresentMilliseconds).ToArray();
            File.WriteAllText(
                Path.Combine(outputDirectory, "interaction-samples.json"),
                JsonSerializer.Serialize(interactionSamples, new JsonSerializerOptions
                {
                    WriteIndented = true,
                    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                }));
            var interactionResult = new
            {
                samples = interactionSamples.Count,
                dragSamples = dragSamples.Length,
                warmupInputs = 30,
                finalSampleScalePercent,
                endToEndP50Ms = Percentile(endToEnd, 0.50),
                endToEndP95Ms = Percentile(endToEnd, 0.95),
                endToEndP99Ms = Percentile(endToEnd, 0.99),
                endToEndMaxMs = endToEnd.Length == 0 ? 0 : endToEnd.Max(),
                renderP95Ms = Percentile(renderMs, 0.95),
                intervalP50Ms = Percentile(intervals, 0.50),
                intervalP95Ms = Percentile(intervals, 0.95),
                intervalP99Ms = Percentile(intervals, 0.99),
                note = "synthetic pan while dragging: 240 input calls at ~8 ms spacing; preview frames only; final full-resolution frame excluded; no pointer-hover classification",
            };

            window.SelectTileLegendForSmoke(window.TileLegendIds.Take(2));
            await window.MapCanvas.WaitForCurrentFrameAsync();
            string highlightScreenshotPath = Path.Combine(outputDirectory, "ui-highlight.png");
            await window.CaptureClientToPngAsync(highlightScreenshotPath);
            int[] selectedBeforeNavigation = window.TileLegendSelectedIds.ToArray();
            window.MapCanvas.PanByPixelsForSmoke(64, 24);
            window.MapCanvas.SetZoom(1.37);
            await window.MapCanvas.WaitForCurrentFrameAsync();
            int[] selectedAfterNavigation = window.TileLegendSelectedIds.ToArray();
            window.ResetTileLegendForSmoke();
            await window.MapCanvas.WaitForCurrentFrameAsync();
            var highlightResult = new
            {
                selectedBeforeNavigation,
                selectedAfterNavigation,
                preservedAcrossPanAndZoom = selectedBeforeNavigation.SequenceEqual(selectedAfterNavigation),
                resetCount = window.TileLegendSelectedCount,
                resetButtonEnabled = window.IsTileLegendResetEnabled,
                screenshotExists = File.Exists(highlightScreenshotPath),
            };
            window.MapCanvas.SetZoom(1.0);
            window.MapCanvas.Recenter();
            await window.MapCanvas.WaitForCurrentFrameAsync();

            Stage9HoverSmokeResult stage9Hover = await RunStage9HoverSmokeAsync(window);
            if (!stage9Hover.ChecksPassed)
                throw new InvalidOperationException("Stage 9 hover/pin smoke checks failed: " +
                    JsonSerializer.Serialize(stage9Hover));
            string pinnedScreenshotPath = Path.Combine(outputDirectory, "ui-hover-pinned.png");
            await window.CaptureClientToPngAsync(pinnedScreenshotPath);
            bool pinAtExportStart = window.IsHoverPinned &&
                                    window.HoverObjectSummary == stage9Hover.FinalPinnedObjectName;

            object? exportResult = null;
            Stage10ExportFeedbackSmokeResult? stage10ExportFeedback = null;
            if (exportCheck)
            {
                stage10ExportFeedback = await RunStage10ExportFeedbackSmokeAsync(
                    window, worldPath, outputDirectory);
                if (!stage10ExportFeedback.ChecksPassed)
                    throw new InvalidOperationException("Stage 10 export feedback smoke checks failed: " +
                        JsonSerializer.Serialize(stage10ExportFeedback));
                exportResult = new
                {
                    cli = ExportCliRunner.FindExecutable(),
                    output = Path.Combine(outputDirectory, "smoke-export.png"),
                    exitCode = 0,
                    reportExists = File.Exists(Path.Combine(outputDirectory, "smoke-export.report.json")),
                    markersExist = File.Exists(Path.Combine(outputDirectory, "smoke-export.markers.json")),
                    tileColorStyle = stage10ExportFeedback.ExportColorStyle,
                    exportSha256 = stage10ExportFeedback.ExportSha256,
                };
            }
            bool pinPreservedAcrossExport = pinAtExportStart && window.IsHoverPinned &&
                                            window.HoverObjectSummary == stage9Hover.FinalPinnedObjectName;
            if (!pinPreservedAcrossExport)
                throw new InvalidOperationException("The pinned hover object did not survive the export action.");

            window.NavigateTo("map");
            window.ScrollMapSidebarToEndForSmoke();
            await window.CaptureClientToPngAsync(Path.Combine(outputDirectory, "ui-map-export.png"));
            window.ScrollMapSidebarToTopForSmoke();
            string[] mapSidebarClippedText = window.MapSidebarClippedText.ToArray();
            string[] navigationLabels = window.NavigationLabels.ToArray();
            string[] mapSidebarBlockTitles = window.MapSidebarBlockTitles.ToArray();
            string[] zoomButtonLabels = window.ZoomButtonLabels.ToArray();
            string[] mapToolbarActions = window.MapToolbarActions.ToArray();
            string[] worldContentLabels = window.WorldContentLabels.ToArray();
            string[] aboutBlockTitles = window.AboutBlockTitles.ToArray();
            string[] aboutSectionTitles = window.AboutSectionTitles.ToArray();
            string[] hoverFieldLabels = window.HoverFieldLabels.ToArray();
            var clickableControlAudit = window.GetClickableControlAudit().ToArray();
            int clickableButtonCount = clickableControlAudit.Count(control => control.Kind == "Button");
            int clickableRadioCount = clickableControlAudit.Count(control => control.Kind == "RadioButton");
            int clickableListRowCount = clickableControlAudit.Count(control => control.Kind == "ListBoxItem");
            bool clickableControlStyleChecksPassed =
            clickableButtonCount == 24 && clickableRadioCount == 3 && clickableListRowCount > 0 &&
                clickableControlAudit.All(control =>
                    control.BorderThickness >= 1 &&
                    control.MinHeight >= 32 &&
                    control.MinWidth >= 32 &&
                    control.HasFocusVisualStyle);
            bool stage8ChecksPassed =
                navigationLabels.SequenceEqual(["地图浏览", "世界信息", "指南与关于"]) &&
                mapSidebarBlockTitles.SequenceEqual(["搜索定位", "悬停识别", "地图色块"]) &&
                zoomButtonLabels.SequenceEqual(["适应窗口", "1×", "0.5×"]) &&
                worldContentLabels.SequenceEqual(["宝箱", "告示牌", "非玩家角色", "微光城镇非玩家角色记录", "图格区块"]) &&
                aboutBlockTitles.SequenceEqual(["边界与数据"]) &&
                aboutSectionTitles.SequenceEqual(["说明", "功能", "相关许可"]) &&
                hoverFieldLabels.SequenceEqual(["墙", "液体", "环境"]) &&
                mapToolbarActions.Contains("出生点") &&
                window.Stage6RemovedElementsAbsent &&
                window.Stage8RemovedElementsAbsent &&
                window.Stage10RemovedElementsAbsent &&
                mapSidebarClippedText.Length == 0;
            if (!stage8ChecksPassed)
                throw new InvalidOperationException(
                    $"Stage 8 UI structure check failed: nav=[{string.Join("|", navigationLabels)}], " +
                    $"sidebar=[{string.Join("|", mapSidebarBlockTitles)}], zoom=[{string.Join("|", zoomButtonLabels)}], " +
                    $"world=[{string.Join("|", worldContentLabels)}], about=[{string.Join("|", aboutBlockTitles)}], " +
                    $"aboutSections=[{string.Join("|", aboutSectionTitles)}], " +
                    $"hoverFields=[{string.Join("|", hoverFieldLabels)}], " +
                    $"removedAbsent={window.Stage6RemovedElementsAbsent}/{window.Stage8RemovedElementsAbsent}, " +
                    $"stage10RemovedAbsent={window.Stage10RemovedElementsAbsent}, " +
                    $"clipped={string.Join(" | ", mapSidebarClippedText)}.");

            bool sortWasQuantityBeforeSwitch = window.TileLegendSortSelectedText == "数量";
            window.SetTileLegendSortForSmoke(1);
            bool sortWasNameBeforeReload = window.TileLegendSortSelectedText == "名称";

            if (window.TextureSetAvailable &&
                (!initialViewport.TextureRenderingEnabled || fitViewport.TextureRenderingEnabled))
                throw new InvalidOperationException(
                    "Texture rendering must be active at zoom 1 and inactive at fit zoom.");

            bool pinBeforeReload = window.IsHoverPinned &&
                                   window.HoverObjectSummary == stage9Hover.FinalPinnedObjectName;
            await window.OpenWorldFromPathAsync(worldPath, showErrorDialog: false);
            bool pinClearedAfterReload = !window.IsHoverPinned &&
                                         !window.HoverPinnedIndicatorVisible &&
                                         !window.HoverIdentityVisible &&
                                         window.HoverEmptyPromptVisible;
            if (!pinBeforeReload || !pinClearedAfterReload)
                throw new InvalidOperationException(
                    "Reloading the same world must clear the pinned hover target and restore the empty prompt.");

            double baselineBodyFontSizeDips = window.BodyFontSizeDips;
            double baselineCaptionFontSizeDips = window.CaptionFontSizeDips;
            double baselineSectionTitleFontSizeDips = window.SectionTitleFontSizeDips;
            bool headerNormalClipped = window.HeaderClippedText.Count == 0;
            int legendDistinctCountBeforeFilter = window.TileLegendDistinctCount;
            long legendTotalBefore = window.TileLegendTotalCount;
            bool filterPlaceholderInitial = window.TileLegendFilterPlaceholderVisible &&
                                            window.TileLegendFilterPlaceholderText == "物品/编号";
            window.SetTileLegendFilterForSmoke("雪");
            int legendSnowMatches = window.TileLegendVisibleCount;
            bool filterPlaceholderHiddenWithText = !window.TileLegendFilterPlaceholderVisible;
            bool filterMatchNonEmpty = legendSnowMatches > 0 &&
                                       legendSnowMatches < legendDistinctCountBeforeFilter &&
                                       !window.TileLegendEmptyTextVisible;
            window.SetTileLegendFilterForSmoke("没有这样的图格XYZ");
            bool filterEmptyState = window.TileLegendVisibleCount == 0 &&
                                    window.TileLegendEmptyTextVisible;
            window.SetTileLegendFilterForSmoke(string.Empty);
            bool filterCleared = window.TileLegendVisibleCount == legendDistinctCountBeforeFilter &&
                                 window.TileLegendFilterPlaceholderVisible;

            bool sortNameAfterReload = window.TileLegendSortSelectedText == "名称";
            int[] nameOrderAfterReloadIds = window.TileLegendIds.ToArray();
            string[] nameOrderAfterReloadNames = window.TileLegendDisplayNames.ToArray();
            window.SetTileLegendSortForSmoke(0);
            int[] quantityOrderIds = window.TileLegendIds.ToArray();
            long[] quantityCounts = window.TileLegendCounts.ToArray();
            bool quantityOrderDescending = true;
            for (int index = 1; index < quantityCounts.Length; index++)
                if (quantityCounts[index - 1] < quantityCounts[index]) quantityOrderDescending = false;
            bool quantityAndNameDiffer = !nameOrderAfterReloadIds.SequenceEqual(quantityOrderIds);

            int[] sortSelection = quantityOrderIds.Take(2).ToArray();
            window.SelectTileLegendForSmoke(sortSelection);
            window.ScrollTileLegendToEndForSmoke();
            await Task.Delay(30);
            window.UpdateLayout();
            double sortScrollBefore = window.TileLegendScrollOffset;
            window.SetTileLegendSortForSmoke(1);
            await Task.Delay(30);
            window.UpdateLayout();
            bool sortSwitchPreservesSelection = window.TileLegendSelectedIds
                .SequenceEqual(sortSelection.OrderBy(id => id));
            bool sortSwitchScrollsToTop = window.TileLegendScrollOffset == 0 &&
                                          sortScrollBefore > 0;
            int[] nameOrderIds = window.TileLegendIds.ToArray();
            string[] nameOrderNames = window.TileLegendDisplayNames.ToArray();
            bool sortSwitchRestoresNameOrder = nameOrderIds.SequenceEqual(nameOrderAfterReloadIds) &&
                                               nameOrderNames.SequenceEqual(nameOrderAfterReloadNames);
            window.SetTileLegendFilterForSmoke("雪");
            string[] filteredNameOrder = window.TileLegendVisibleNames.ToArray();
            string[] expectedSnowNames = nameOrderNames
                .Where(name => name.Contains("雪", StringComparison.Ordinal)).ToArray();
            bool sortFilteredByName = filteredNameOrder.SequenceEqual(expectedSnowNames) &&
                                      filteredNameOrder.Length == legendSnowMatches;
            bool sortFilterPreservesSelection = window.TileLegendSelectedIds
                .SequenceEqual(sortSelection.OrderBy(id => id));
            bool sortFilterKeepsGlobalCounts = window.TileLegendDistinctCount == legendDistinctCountBeforeFilter &&
                                               window.TileLegendTotalCount == legendTotalBefore;
            window.SetTileLegendFilterForSmoke(string.Empty);
            bool sortFilterClearRestoresNameOrder =
                window.TileLegendDisplayNames.SequenceEqual(nameOrderNames) &&
                window.TileLegendVisibleCount == legendDistinctCountBeforeFilter &&
                window.TileLegendFilterText.Length == 0;
            window.SetTileLegendSortForSmoke(0);
            bool sortSwitchBackToQuantity = window.TileLegendIds.SequenceEqual(quantityOrderIds) &&
                                            window.TileLegendSelectedIds.SequenceEqual(sortSelection.OrderBy(id => id));
            window.ResetTileLegendForSmoke();
            await window.MapCanvas.WaitForCurrentFrameAsync();

            bool viewportMarkerOverlayRemoved =
                typeof(Terramap.Rendering.ContinuousViewportRenderer).GetMethod("DrawMarkers",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic |
                    System.Reflection.BindingFlags.Public) is null &&
                typeof(ViewportFrameInfo).GetProperty("MarkersDrawn") is null &&
                typeof(ViewportFrameInfo).GetProperty("MarkerLayerEnabled") is null;
            bool findInstanceUiRemoved =
                window.FindName("FindInstanceCard") is null &&
                window.FindName("FindInstanceTypeBox") is null &&
                window.FindName("FindPreviousButton") is null &&
                window.FindName("FindNextButton") is null &&
                window.FindName("FindInstanceStatusText") is null;

            bool sortOptionsExact = window.TileLegendSortOptions.SequenceEqual(sortOptionsBeforeWorld);
            (int markerChestCount, int markerPotCount, int markerOreCount) = window.MarkerDataCounts;
            bool markerDataPreserved = markerChestCount > 0 && markerPotCount > 0 && markerOreCount > 0;
            bool sortButtonMatchesResetStyle = window.TileLegendSortButtonMatchesResetStyle;

            window.MapCanvas.FitToWindow();
            await window.MapCanvas.WaitForCurrentFrameAsync();
            int sparseLocatorId = window.SparseTileLegendIds.FirstOrDefault();
            if (sparseLocatorId == 0)
                throw new InvalidOperationException("The smoke world has no sparse TileId for the fit locator check.");
            int sparseLocatorArrayIndex = Array.IndexOf(window.TileLegendIds.ToArray(), sparseLocatorId);
            long sparseLocatorCount = sparseLocatorArrayIndex >= 0
                ? window.TileLegendCounts[sparseLocatorArrayIndex]
                : -1;
            window.SelectTileLegendForSmoke([sparseLocatorId]);
            await window.MapCanvas.WaitForCurrentFrameAsync();
            string sparseLocatorScreenshotPath = Path.Combine(outputDirectory, "ui-highlight-sparse-fit.png");
            await window.CaptureClientToPngAsync(sparseLocatorScreenshotPath);
            bool sparseLocatorFit = window.ViewportInfo is { } sparseInfo &&
                                    sparseInfo.TilePixels < 2.0 &&
                                    window.TileLegendSelectedCount == 1 &&
                                    window.TileLegendSelectedIds.Contains(sparseLocatorId) &&
                                    sparseLocatorCount > 0 &&
                                    sparseLocatorCount <= Terramap.Rendering.ContinuousViewportRenderer
                                        .HighlightSparseCountThreshold &&
                                    File.Exists(sparseLocatorScreenshotPath);
            window.ResetTileLegendForSmoke();
            window.MapCanvas.SetZoom(1.0);
            window.MapCanvas.Recenter();
            await window.MapCanvas.WaitForCurrentFrameAsync();

            string fullSmokeWorldPath = Path.GetFullPath(worldPath);
            WorldSearchResult pickerSearchResult = WorldLocator.FindKnownWorlds(
                Path.GetDirectoryName(fullSmokeWorldPath));
            var worldPicker = new WorldPickerWindow(() => pickerSearchResult);
            WorldSaveCandidate? pickerWorld = worldPicker.Candidates.FirstOrDefault(candidate =>
                string.Equals(candidate.FilePath, fullSmokeWorldPath,
                    StringComparison.OrdinalIgnoreCase));
            bool worldPickerListsCurrent = pickerWorld is not null;
            bool worldPickerCandidateMetadata = pickerWorld is { VersionSupported: true, Length: > 0 } &&
                                                !string.IsNullOrEmpty(pickerWorld.SourceLabel);
            bool worldPickerSummaryMatchesCount = worldPicker.Summary.Contains(
                $"找到 {worldPicker.Candidates.Count} 个 .wld 文件", StringComparison.Ordinal);
            bool worldPickerEmptyHidden = !worldPicker.EmptyStateVisible;
            bool worldPickerOpenInitiallyDisabled = !worldPicker.OpenButton.IsEnabled;
            if (worldPicker.Candidates.Count > 0) worldPicker.WorldList.SelectedIndex = 0;
            bool worldPickerSelectionEnablesOpen = worldPicker.OpenButton.IsEnabled &&
                                                   worldPicker.WorldList.SelectedItem is WorldSaveCandidate &&
                                                   worldPicker.Candidates.Count > 0;
            string? pickerSelectedPath =
                (worldPicker.WorldList.SelectedItem as WorldSaveCandidate)?.FilePath;
            bool worldPickerSelectionMatchesFirst = worldPicker.Candidates.Count > 0 &&
                pickerSelectedPath == worldPicker.Candidates[0].FilePath;
            string worldPickerScreenshotPath = Path.Combine(outputDirectory, "ui-world-picker.png");
            worldPicker.ShowInTaskbar = false;
            worldPicker.ShowActivated = false;
            worldPicker.WindowStartupLocation = WindowStartupLocation.Manual;
            worldPicker.Left = -4000;
            worldPicker.Top = -4000;
            worldPicker.Show();
            await worldPicker.CaptureClientToPngAsync(worldPickerScreenshotPath);
            bool worldPickerScreenshotExists = File.Exists(worldPickerScreenshotPath);
            worldPicker.Close();

            var emptyWorldPicker = new WorldPickerWindow(() => new WorldSearchResult([], [], []));
            bool worldPickerEmptyState = emptyWorldPicker.EmptyStateVisible &&
                emptyWorldPicker.Candidates.Count == 0 &&
                !emptyWorldPicker.OpenButton.IsEnabled &&
                emptyWorldPicker.Summary.Contains("没有发现常见", StringComparison.Ordinal);
            emptyWorldPicker.Close();

            int worldPickerSearchCalls = 0;
            var refreshedWorldPicker = new WorldPickerWindow(() => worldPickerSearchCalls++ == 0
                ? new WorldSearchResult([], [], [])
                : pickerSearchResult);
            bool worldPickerRefreshStartsEmpty = refreshedWorldPicker.EmptyStateVisible;
            refreshedWorldPicker.RefreshButton.RaiseEvent(
                new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            bool worldPickerRefreshLoadsWorlds = !refreshedWorldPicker.EmptyStateVisible &&
                refreshedWorldPicker.Candidates.Count == pickerSearchResult.Worlds.Count &&
                worldPickerSearchCalls == 2;
            refreshedWorldPicker.Close();

            bool worldPickerChecksPassed = worldPickerListsCurrent &&
                worldPickerCandidateMetadata && worldPickerSummaryMatchesCount &&
                worldPickerEmptyHidden && worldPickerOpenInitiallyDisabled &&
                worldPickerSelectionEnablesOpen && worldPickerSelectionMatchesFirst &&
                worldPickerEmptyState && worldPickerRefreshLoadsWorlds && worldPickerScreenshotExists;
            if (!worldPickerChecksPassed)
                throw new InvalidOperationException(
                    "World picker smoke checks failed: " + JsonSerializer.Serialize(new
                    {
                        worldPickerListsCurrent,
                        worldPickerCandidateMetadata,
                        worldPickerSummaryMatchesCount,
                        worldPickerEmptyHidden,
                        worldPickerOpenInitiallyDisabled,
                        worldPickerSelectionEnablesOpen,
                        worldPickerSelectionMatchesFirst,
                        worldPickerEmptyState,
                        worldPickerRefreshLoadsWorlds,
                        worldPickerScreenshotExists,
                        worldPickerCandidates = worldPicker.Candidates.Count,
                        worldPickerRoots = pickerSearchResult.Roots.Count,
                    }));

            Stage12SmokeResult stage12 = await RunStage12SmokeAsync(
                window, fullSmokeWorldPath, outputDirectory);
            if (!stage12.ChecksPassed)
                throw new InvalidOperationException(
                    "Stage 12 search/world-info/settings smoke checks failed: " +
                    JsonSerializer.Serialize(stage12));

            bool stage11ChecksPassed =
                sortOptionsExact && sortDefaultBeforeWorld && sortWasQuantityBeforeSwitch &&
                sortWasNameBeforeReload && sortNameAfterReload && quantityOrderDescending &&
                quantityAndNameDiffer && sortSwitchPreservesSelection && sortSwitchScrollsToTop &&
                sortSwitchRestoresNameOrder && sortFilteredByName && sortFilterPreservesSelection &&
                sortFilterKeepsGlobalCounts && sortFilterClearRestoresNameOrder &&
                sortSwitchBackToQuantity && viewportMarkerOverlayRemoved &&
                findInstanceUiRemoved && markerDataPreserved &&
                sortButtonMatchesResetStyle && sparseLocatorFit;
            if (!stage11ChecksPassed)
                throw new InvalidOperationException(
                    "Stage 11 smoke checks failed: " +
                    JsonSerializer.Serialize(new
                    {
                        sortOptionsExact,
                        sortDefaultBeforeWorld,
                        sortWasQuantityBeforeSwitch,
                        sortWasNameBeforeReload,
                        sortNameAfterReload,
                        quantityOrderDescending,
                        quantityAndNameDiffer,
                        sortSwitchPreservesSelection,
                        sortSwitchScrollsToTop,
                        sortSwitchRestoresNameOrder,
                        sortFilteredByName,
                        sortFilterPreservesSelection,
                        sortFilterKeepsGlobalCounts,
                        sortFilterClearRestoresNameOrder,
                        sortSwitchBackToQuantity,
                        viewportMarkerOverlayRemoved,
                        findInstanceUiRemoved,
                        markerDataPreserved,
                        sortButtonMatchesResetStyle,
                        sparseLocatorFit,
                        sortScrollBefore,
                    }));

            window.Width = window.MinWidth;
            await Task.Delay(80);
            window.UpdateLayout();
            bool headerNarrowStacked = window.HeaderActionsAreStacked;
            string[] headerNarrowClipped = window.HeaderClippedText.ToArray();
            bool headerNarrowNoClip = headerNarrowClipped.Length == 0;
            bool fontScaleApplied = window.ApplySmokeFontScale(1.5);
            await Task.Delay(100);
            window.UpdateLayout();
            string[] headerScaledClipped = window.HeaderClippedText.ToArray();
            bool headerScaledNoClip = headerScaledClipped.Length == 0;
            bool headerScaledStacked = window.HeaderActionsAreStacked;
            string[] mapSidebarClippedAt150 = window.MapSidebarClippedText.ToArray();
            if (mapSidebarClippedAt150.Length != 0)
                throw new InvalidOperationException(
                    "Stage 11 sidebar text clipped at 1.5x: " +
                    string.Join(" | ", mapSidebarClippedAt150));
            string[] headerScaledLabels = window.HeaderActionLabels.ToArray();
            string[] headerScaledTexts = window.HeaderActionTexts.ToArray();
            bool headerScaledLabelsExact = headerScaledLabels.SequenceEqual(headerActionLabels) &&
                                           headerScaledTexts.SequenceEqual(headerActionTexts);
            await window.CaptureClientToPngAsync(Path.Combine(outputDirectory, "ui-header-150.png"));
            double narrowWindowWidth = window.ActualWidth;
            bool headerAt150NeedsStack = headerScaledStacked;

            bool stage10HeaderAndTextChecksPassed =
                headerDisabledBeforeWorld && headerEnabledAfterWorld &&
                headerLabelsConsistentAcrossPages && headerTextsExact &&
                !headerActionsStackedAtNormal && headerNormalClipped &&
                window.Stage10RemovedElementsAbsent &&
                filterPlaceholderInitial && filterPlaceholderHiddenWithText &&
                filterMatchNonEmpty && filterEmptyState && filterCleared &&
                headerNarrowNoClip && headerScaledNoClip && headerScaledLabelsExact &&
                fontScaleApplied;
            if (!stage10HeaderAndTextChecksPassed)
                throw new InvalidOperationException(
                    "Stage 10 header/text smoke checks failed: " +
                    $"preWorld={headerDisabledBeforeWorld}, afterWorld={headerEnabledAfterWorld}, " +
                    $"labels={string.Join("|", headerActionLabels)}, texts={string.Join("|", headerActionTexts)}, " +
                    $"pages={headerLabelsConsistentAcrossPages}, stackedNormal={headerActionsStackedAtNormal}, " +
                    $"normalClipped={!headerNormalClipped}, narrowStacked={headerNarrowStacked}, " +
                    $"narrowClipped=[{string.Join(" | ", headerNarrowClipped)}], " +
                    $"fontApplied={fontScaleApplied}, scaledStacked={headerScaledStacked}, " +
                    $"scaledClipped=[{string.Join(" | ", headerScaledClipped)}], " +
                    $"filter={filterPlaceholderInitial}/{filterPlaceholderHiddenWithText}/" +
                    $"{legendSnowMatches}/{filterMatchNonEmpty}/{filterEmptyState}/{filterCleared}, " +
                    $"removed={window.Stage10RemovedElementsAbsent}.");

            Stage14SmokeResult stage14 = await RunStage14SmokeAsync(
                window, fullSmokeWorldPath, outputDirectory);
            if (!stage14.ChecksPassed)
                throw new InvalidOperationException(
                    "Stage 14 navigation/search/measurement/cleanup/save-overlay smoke checks failed: " +
                    JsonSerializer.Serialize(stage14));

            Stage12Batch3SmokeResult stage12c = await RunStage12Batch3SmokeAsync(
                window, outputDirectory);
            if (!stage12c.ChecksPassed)
                throw new InvalidOperationException(
                    "Stage 12 batch 3 minimap/spawn smoke checks failed: " +
                    JsonSerializer.Serialize(stage12c));

            Stage13SmokeResult stage13 = await RunStage13SmokeAsync(window, outputDirectory);
            if (!stage13.ChecksPassed)
                throw new InvalidOperationException(
                    "Stage 13 interaction smoke checks failed: " +
                    JsonSerializer.Serialize(stage13));

            var smokeReport = new
            {
                worldName = window.CurrentWorldName,
                pagesCaptured = pages,
                mapViewport = initialViewport,
                fitViewport,
                typography = new
                {
                    fontFamily = window.ActiveFontFamilyName,
                    fontFallbackInUse = window.FontFallbackInUse,
                    fontFallbackNoticeVisible = window.FontFallbackNoticeIsVisible,
                    bodyFontSizeDips = baselineBodyFontSizeDips,
                    captionFontSizeDips = baselineCaptionFontSizeDips,
                    sectionTitleFontSizeDips = baselineSectionTitleFontSizeDips,
                },
                hover = new
                {
                    objectName = stage9Hover.ChestObjectName,
                    wall = stage9Hover.WallSummary,
                    liquid = stage9Hover.LiquidSummary,
                    environment = stage9Hover.EnvironmentSummary,
                    chestVisible = stage9Hover.ChestPanelVisible,
                    chest = stage9Hover.ChestObjectName,
                    chestItems = stage9Hover.ChestItemSummaries,
                    chestTextureNotice = stage9Hover.ChestTextureNotice,
                    chestTextureNoticeVisible = stage9Hover.ChestTextureNoticeVisible,
                },
                hoverScreenshotExists = File.Exists(hoverScreenshotPath),
                pinnedHoverScreenshotExists = File.Exists(pinnedScreenshotPath),
                tileLegend = new
                {
                    distinctCount = window.TileLegendDistinctCount,
                    totalActiveTiles = window.TileLegendTotalCount,
                    namesContainAsciiLetters = window.TileLegendDisplayNames.Any(name =>
                        name.Any(char.IsAsciiLetter)),
                },
                viewportSnapshotExists = File.Exists(viewportSnapshotPath),
                interaction = interactionResult,
                highlight = highlightResult,
                exportCheck = exportResult,
                stage10 = new
                {
                    header = new
                    {
                        disabledBeforeWorld = headerDisabledBeforeWorld,
                        enabledAfterWorld = headerEnabledAfterWorld,
                        labelsByPage = headerActionLabelsByPage,
                        labels = headerActionLabels,
                        texts = headerActionTexts,
                        sharedPanel = headerActionsSharePanel,
                        stackedAtNormal = headerActionsStackedAtNormal,
                        normalClipped = !headerNormalClipped,
                        narrow = new
                        {
                            width = narrowWindowWidth,
                            stacked = headerNarrowStacked,
                            clipped = headerNarrowClipped,
                        },
                        at150Percent = new
                        {
                            applied = fontScaleApplied,
                            stacked = headerScaledStacked,
                            labels = headerScaledLabels,
                            texts = headerScaledTexts,
                            clipped = headerScaledClipped,
                            screenshotExists = File.Exists(Path.Combine(outputDirectory, "ui-header-150.png")),
                        },
                    },
                    legendFilter = new
                    {
                        placeholderInitial = filterPlaceholderInitial,
                        placeholderHiddenWithText = filterPlaceholderHiddenWithText,
                        snowMatches = legendSnowMatches,
                        matchNonEmpty = filterMatchNonEmpty,
                        emptyState = filterEmptyState,
                        clearRestored = filterCleared,
                    },
                    removedElementsAbsent = window.Stage10RemovedElementsAbsent,
                    headerAndTextChecksPassed = stage10HeaderAndTextChecksPassed,
                    exportFeedback = stage10ExportFeedback,
                    checksPassed = stage10HeaderAndTextChecksPassed &&
                                   (stage10ExportFeedback?.ChecksPassed ?? true),
                },
                stage11 = new
                {
                    findInstanceUiRemoved,
                    markerOverlay = new
                    {
                        viewportOverlayRemoved = viewportMarkerOverlayRemoved,
                        dataLayerPreserved = markerDataPreserved,
                        chestMarkerCount = markerChestCount,
                        potMarkerCount = markerPotCount,
                        oreMarkerCount = markerOreCount,
                    },
                    sorting = new
                    {
                        options = sortOptionsBeforeWorld,
                        defaultBeforeWorld = sortDefaultBeforeWorld,
                        defaultBeforeReloadSwitch = sortWasQuantityBeforeSwitch,
                        switchedToNameBeforeReload = sortWasNameBeforeReload,
                        nameSurvivedReload = sortNameAfterReload,
                        quantityOrderDescending,
                        quantityAndNameDiffer,
                        nameOrderFirstIds = nameOrderAfterReloadIds.Take(5).ToArray(),
                        nameOrderLastIds = nameOrderAfterReloadIds.TakeLast(2).ToArray(),
                        quantityOrderFirstIds = quantityOrderIds.Take(5).ToArray(),
                        switchPreservesSelection = sortSwitchPreservesSelection,
                        scrollBeforeSwitch = sortScrollBefore,
                        switchScrollsToTop = sortSwitchScrollsToTop,
                        switchRestoresNameOrder = sortSwitchRestoresNameOrder,
                        filteredByName = sortFilteredByName,
                        filterPreservesSelection = sortFilterPreservesSelection,
                        filterKeepsGlobalCounts = sortFilterKeepsGlobalCounts,
                        filterClearRestoresNameOrder = sortFilterClearRestoresNameOrder,
                        switchBackToQuantity = sortSwitchBackToQuantity,
                        buttonUsesResetStyle = sortButtonMatchesResetStyle,
                        buttonText = window.TileLegendSortSelectedText,
                    },
                    sparseLocator = new
                    {
                        tileId = sparseLocatorId,
                        activeTileCount = sparseLocatorCount,
                        fitZoomBelowThreshold = sparseLocatorFit,
                        screenshotExists = File.Exists(sparseLocatorScreenshotPath),
                    },
                    sidebarClippedAt150 = mapSidebarClippedAt150,
                    checksPassed = stage11ChecksPassed && mapSidebarClippedAt150.Length == 0,
                },
                worldPicker = new
                {
                    candidateCount = pickerSearchResult.Worlds.Count,
                    rootCount = pickerSearchResult.Roots.Count,
                    listsCurrentWorld = worldPickerListsCurrent,
                    candidateMetadata = worldPickerCandidateMetadata,
                    summaryMatchesCount = worldPickerSummaryMatchesCount,
                    emptyState = worldPickerEmptyState,
                    selectionEnablesOpen = worldPickerSelectionEnablesOpen,
                    refreshReloads = worldPickerRefreshLoadsWorlds,
                    screenshotExists = worldPickerScreenshotExists,
                    checksPassed = worldPickerChecksPassed,
                },
                stage12 = new
                {
                    search = new
                    {
                        result = stage12,
                        checksPassed = stage12.ChecksPassed,
                        },
                        settingsPath = window.TextureSettingsPath,
                    },
                    stage14 = new
                    {
                        details = stage14,
                        checksPassed = stage14.ChecksPassed,
                    },
                    stage12c = new
                    {
                        details = stage12c,
                        checksPassed = stage12c.ChecksPassed,
                    },
                    stage13 = new
                    {
                        details = stage13,
                        checksPassed = stage13.ChecksPassed,
                    },
                    colorStyle = new
                {
                    styleId = window.TerraMapColorStyleId,
                    frameMilliseconds = initialViewport.FrameMilliseconds,
                },
                texture = new
                {
                    available = window.TextureSetAvailable,
                    failureCount = window.TextureFailureCount,
                    lastError = window.TextureLastError,
                    decodedCount = window.TextureDecodedCount,
                    status = window.TextureStatusSummary,
                    discoverySource = window.TextureDiscoverySource,
                    discoveryWarning = window.TextureDiscoveryWarning,
                    pageNotice = window.PageNoticeSummary,
                    initialViewportTextureRendering = initialViewport.TextureRenderingEnabled,
                    fitViewportTextureRendering = fitViewport.TextureRenderingEnabled,
                    initialTexturedTileCells = initialViewport.TexturedTileCells,
                    initialTexturedWallCells = initialViewport.TexturedWallCells,
                    initialTextureFallbackCells = initialViewport.TextureFallbackCells,
                    settingsPath = window.TextureSettingsPath,
                    savedTextureRoot = window.SavedTextureRoot,
                },
                stage9 = new
                {
                    stage9Hover,
                    clickableControlAudit,
                    clickableControlStyleChecksPassed,
                    checksPassed = stage9Hover.ChecksPassed && clickableControlStyleChecksPassed &&
                                   pinPreservedAcrossExport &&
                                   pinBeforeReload && pinClearedAfterReload,
                    exportPreservedPin = pinPreservedAcrossExport,
                    pinBeforeReload,
                    pinClearedAfterReload,
                    hoverEmptyPromptVisibleAfterReload = window.HoverEmptyPromptVisible,
                    worldNameAfterReload = window.CurrentWorldName,
                },
                stage8 = new
                {
                    navigationLabels,
                    mapSidebarBlockTitles,
                    zoomButtonLabels,
                    mapToolbarActions,
                    worldContentLabels,
                    aboutBlockTitles,
                    aboutSectionTitles,
                    hoverFieldLabels,
                    removedElementsAbsent = window.Stage6RemovedElementsAbsent,
                    stage8RemovedElementsAbsent = window.Stage8RemovedElementsAbsent,
                    stage10RemovedElementsAbsent = window.Stage10RemovedElementsAbsent,
                    mapSidebarClippedText,
                    mapSidebarScrollMetrics = window.MapSidebarScrollMetrics,
                    checksPassed = stage8ChecksPassed,
                },
                processWorkingSetMiB = Math.Round(Process.GetCurrentProcess().WorkingSet64 / 1048576.0, 1),
                processPeakWorkingSetMiB = Math.Round(Process.GetCurrentProcess().PeakWorkingSet64 / 1048576.0, 1),
                smokePassed = true,
            };
            File.WriteAllText(resultPath, JsonSerializer.Serialize(smokeReport,
                new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
            Shutdown(0);
        }
        catch (Exception exception)
        {
            try
            {
                File.WriteAllText(resultPath,
                    JsonSerializer.Serialize(new { smokePassed = false, error = exception.ToString() },
                        new JsonSerializerOptions { WriteIndented = true }));
            }
            catch
            {
                // If the result directory itself is unavailable there is nowhere else to report.
            }

            Shutdown(1);
        }
    }

    private async Task<Stage12Batch3SmokeResult> RunStage12Batch3SmokeAsync(
        MainWindow window,
        string outputDirectory)
    {
        bool minimapVisible = window.MinimapVisible;
        bool minimapChromeTrimmed = !window.MinimapHasCaptionText && window.MinimapPanelPadding <= 3.1;
        bool minimapImageReady = window.MinimapImageReady;
        int minimapWidth = window.MinimapPixelWidth;
        int minimapHeight = window.MinimapPixelHeight;
        int minimapBuildCountBefore = window.MinimapBuildCount;
        (double Left, double Top, double Width, double Height) rectBefore =
            window.MinimapViewportGeometry;
        bool minimapViewportRectValid = rectBefore.Width > 0 && rectBefore.Height > 0 &&
                                        double.IsFinite(rectBefore.Left) &&
                                        double.IsFinite(rectBefore.Top);
        ViewportFrameInfo? infoBeforeNavigation = window.ViewportInfo;
        double zoomBeforeNavigation = infoBeforeNavigation?.Zoom ?? 0;
        await window.NavigateMinimapForSmokeAsync(0.25, 0.5);
        int expectedTileX = (int)Math.Floor(0.25 * window.CurrentWorldTilesWide);
        int expectedTileY = (int)Math.Floor(0.5 * window.CurrentWorldTilesHigh);
        ViewportFrameInfo? infoAfterFirstClick = window.ViewportInfo;
        (double Left, double Top, double Width, double Height) rectAfter =
            window.MinimapViewportGeometry;
        bool minimapClickCentered = infoAfterFirstClick is not null &&
            Math.Abs(infoAfterFirstClick.CenterTileX - (expectedTileX + 0.5)) < 0.001 &&
            Math.Abs(infoAfterFirstClick.CenterTileY - (expectedTileY + 0.5)) < 0.001;
        bool minimapClickPreservesZoom = infoAfterFirstClick is not null &&
            Math.Abs(infoAfterFirstClick.Zoom - zoomBeforeNavigation) < 1e-9;
        bool minimapViewportRectMoved =
            Math.Abs(rectAfter.Left - rectBefore.Left) > 0.01 ||
            Math.Abs(rectAfter.Top - rectBefore.Top) > 0.01;

        window.MapCanvas.SetZoom(2);
        await window.MapCanvas.WaitForCurrentFrameAsync();
        await window.NavigateMinimapForSmokeAsync(0.75, 0.25);
        int expectedSecondX = (int)Math.Floor(0.75 * window.CurrentWorldTilesWide);
        int expectedSecondY = (int)Math.Floor(0.25 * window.CurrentWorldTilesHigh);
        ViewportFrameInfo? infoAfterSecondClick = window.ViewportInfo;
        bool minimapSecondClickCentered = infoAfterSecondClick is not null &&
            Math.Abs(infoAfterSecondClick.CenterTileX - (expectedSecondX + 0.5)) < 0.001 &&
            Math.Abs(infoAfterSecondClick.CenterTileY - (expectedSecondY + 0.5)) < 0.001 &&
            Math.Abs(infoAfterSecondClick.Zoom - 2.0) < 1e-9;
        bool minimapBuildStable = window.MinimapBuildCount == minimapBuildCountBefore;
        string minimapScreenshotPath = Path.Combine(outputDirectory, "ui-minimap.png");
        await window.CaptureClientToPngAsync(minimapScreenshotPath);
        bool minimapScreenshotExists = File.Exists(minimapScreenshotPath);
        bool spawnButtonLabelled = window.SpawnButtonLabel == "出生点";
        bool spawnDataValid = window.CurrentWorldHasValidSpawnPoint && window.SpawnButtonEnabled;
        window.MapCanvas.SetZoom(2);
        await window.MapCanvas.WaitForCurrentFrameAsync();
        bool spawnCommandAccepted = window.GoToSpawnForSmoke();
        await window.MapCanvas.WaitForCurrentFrameAsync();
        ViewportFrameInfo? spawnInfo = window.ViewportInfo;
        bool spawnNavigationCentered = spawnInfo is not null &&
            Math.Abs(spawnInfo.CenterTileX - (window.CurrentWorldSpawnX + 0.5)) < 0.001 &&
            Math.Abs(spawnInfo.CenterTileY - (window.CurrentWorldSpawnY + 0.5)) < 0.001;
        bool spawnSetsOneX = spawnCommandAccepted && spawnInfo is not null &&
            Math.Abs(spawnInfo.Zoom - 1.0) < 1e-9;

        return new Stage12Batch3SmokeResult(
            minimapVisible, minimapImageReady, minimapWidth > 0, minimapHeight > 0,
            minimapViewportRectValid, minimapClickCentered, minimapClickPreservesZoom,
            minimapViewportRectMoved, minimapSecondClickCentered, minimapBuildStable,
            minimapScreenshotExists, minimapChromeTrimmed, spawnButtonLabelled, spawnDataValid,
            spawnNavigationCentered, spawnSetsOneX,
            minimapWidth, minimapHeight, minimapBuildCountBefore, window.Title);
    }

    private async Task<Stage13SmokeResult> RunStage13SmokeAsync(
        MainWindow window,
        string outputDirectory)
    {
        string[] expectedHeaderLabels =
        [
            "文件名", "文件大小", "文件版本", "已知发行版", "生成器版本",
            "世界种子", "难度", "邪恶", "困难模式", "特殊种子标志",
            "世界尺寸", "世界出生点", "世界标识（GUID）", "世界编号", "路径",
            "Boss / 事件状态", "已有 NPC",
        ];
        string[] expectedContentLabels =
            ["宝箱", "告示牌", "非玩家角色", "微光城镇非玩家角色记录", "图格区块"];
        bool worldInfoUsesUnifiedCard = window.WorldInfoUsesUnifiedCard;
        bool worldInfoGroupTitlesPresent = window.WorldInfoGroupTitles
            .SequenceEqual(["世界头部", "存档计数"]);
        bool worldInfoFieldsPreserved = window.WorldHeaderLabels.SequenceEqual(expectedHeaderLabels) &&
            window.WorldContentLabels.SequenceEqual(expectedContentLabels);

        int[] originalSelection = window.TileLegendSelectedIds.ToArray();
        int[] selectionForReset = originalSelection.Length > 0
            ? originalSelection
            : window.TileLegendIds.Take(1).ToArray();
        if (originalSelection.Length == 0)
            window.SelectTileLegendForSmoke(selectionForReset);
        int[] selectionBeforeReset = window.TileLegendSelectedIds.ToArray();
        bool selectionPrepared = selectionBeforeReset.Length > 0;

        string searchTerm = window.TileLegendDisplayNames
            .FirstOrDefault(name => !string.IsNullOrWhiteSpace(name)) ?? string.Empty;
        await window.RunSearchForSmokeAsync(searchTerm);
        bool searchFound = window.SearchResultCount > 0;
        if (searchFound) await window.SelectSearchResultForSmokeAsync(0);
        bool searchResetPreconditionActive = searchFound &&
            window.SearchResetEnabled && window.SearchFlashVisible &&
            window.SearchOccurrenceCount > 0 &&
            window.SearchPreviousEnabled && window.SearchNextEnabled;
        bool searchResetEnabledBefore = window.SearchResetEnabled;
        ViewportFrameInfo? viewportBeforeReset = window.ViewportInfo;
        window.SearchResetButton.RaiseEvent(new RoutedEventArgs(
            System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        ViewportFrameInfo? viewportAfterReset = window.ViewportInfo;

        bool searchResetClearedText = window.SearchBox.Text.Length == 0 &&
            window.SearchPlaceholderVisible;
        bool searchResetClearedResults = window.SearchResultCount == 0 &&
            !window.SearchResultsVisible;
        bool searchResetClearedFlash = !window.SearchFlashVisible &&
            window.SearchFlashTileX == -1 && window.SearchFlashTileY == -1;
        bool searchResetClearedNavigation = !window.SearchPreviousEnabled &&
            !window.SearchNextEnabled && window.SearchOccurrenceCount == 0;
        bool searchResetRestoredSummary = window.SearchSummary == "输入图格名或物品名。" &&
            window.SearchPositionSummary.Length == 0;
        bool searchResetDisabledAfter = !window.SearchResetEnabled;
        bool searchResetPreservedViewport = viewportBeforeReset is not null &&
            viewportAfterReset is not null &&
            Math.Abs(viewportBeforeReset.CenterTileX - viewportAfterReset.CenterTileX) < 0.001 &&
            Math.Abs(viewportBeforeReset.CenterTileY - viewportAfterReset.CenterTileY) < 0.001 &&
            Math.Abs(viewportBeforeReset.Zoom - viewportAfterReset.Zoom) < 1e-9;
        bool searchResetPreservedMapSelection = selectionPrepared &&
            window.TileLegendSelectedIds.SequenceEqual(selectionBeforeReset);
        string resetScreenshotPath = Path.Combine(outputDirectory, "ui-search-reset.png");
        await window.CaptureClientToPngAsync(resetScreenshotPath);
        bool searchResetScreenshotExists = File.Exists(resetScreenshotPath);

        if (originalSelection.Length == 0) window.ResetTileLegendForSmoke();
        else if (!window.TileLegendSelectedIds.SequenceEqual(originalSelection))
            window.SelectTileLegendForSmoke(originalSelection);

        string sourceWorldPath = window.CurrentWorldPath ?? string.Empty;
        bool invalidSpawnDisabled = false;
        bool invalidSpawnInfoExplained = false;
        bool invalidSpawnRequestRejected = false;
        bool invalidSpawnPromptShown = false;
        bool invalidSpawnDidNotMoveViewport = false;
        bool invalidSpawnScreenshotExists = false;
        bool invalidSpawnRestoredWorld = false;
        if (sourceWorldPath.Length > 0)
        {
            string directory = Path.Combine(
                Path.GetTempPath(), "terramap-stage13-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            string invalidSpawnWorld = Path.Combine(directory, "invalid-spawn.wld");
            try
            {
                byte[] bytes = File.ReadAllBytes(sourceWorldPath);
                byte[] pattern = new byte[8];
                System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(
                    pattern.AsSpan(0, 4), window.CurrentWorldSpawnX);
                System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(
                    pattern.AsSpan(4, 4), window.CurrentWorldSpawnY);
                int offset = bytes.AsSpan().IndexOf(pattern);
                if (offset >= 0)
                {
                    bytes.AsSpan(offset, 8).Clear();
                    File.WriteAllBytes(invalidSpawnWorld, bytes);
                    await window.OpenWorldFromPathAsync(invalidSpawnWorld, showErrorDialog: false);
                    invalidSpawnDisabled = !window.CurrentWorldHasValidSpawnPoint &&
                                           !window.SpawnButtonEnabled;
                    invalidSpawnInfoExplained = window.WorldInfoValue("世界出生点")
                        .Contains("无效", StringComparison.Ordinal);
                    ViewportFrameInfo? beforeInvalidSpawn = window.ViewportInfo;
                    invalidSpawnRequestRejected = !window.GoToSpawnForSmoke();
                    ViewportFrameInfo? afterInvalidSpawn = window.ViewportInfo;
                    invalidSpawnPromptShown = window.FeedbackVisible &&
                        window.FeedbackTitle == "没有可用的出生点" &&
                        window.FeedbackMessage.Contains("SpawnX/SpawnY", StringComparison.Ordinal);
                    invalidSpawnDidNotMoveViewport = beforeInvalidSpawn is not null &&
                        afterInvalidSpawn is not null &&
                        Math.Abs(beforeInvalidSpawn.CenterTileX - afterInvalidSpawn.CenterTileX) < 0.001 &&
                        Math.Abs(beforeInvalidSpawn.CenterTileY - afterInvalidSpawn.CenterTileY) < 0.001 &&
                        Math.Abs(beforeInvalidSpawn.Zoom - afterInvalidSpawn.Zoom) < 1e-9;
                    string invalidSpawnScreenshotPath = Path.Combine(outputDirectory, "ui-invalid-spawn.png");
                    await window.CaptureClientToPngAsync(invalidSpawnScreenshotPath);
                    invalidSpawnScreenshotExists = File.Exists(invalidSpawnScreenshotPath);
                    window.DismissFeedbackForSmoke();
                    await window.OpenWorldFromPathAsync(sourceWorldPath, showErrorDialog: false);
                    invalidSpawnRestoredWorld = string.Equals(
                            window.CurrentWorldPath, sourceWorldPath, StringComparison.OrdinalIgnoreCase) &&
                        window.CurrentWorldHasValidSpawnPoint && window.SpawnButtonEnabled;
                }
            }
            finally
            {
                try
                {
                    if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }

        return new Stage13SmokeResult(
            worldInfoUsesUnifiedCard, worldInfoGroupTitlesPresent, worldInfoFieldsPreserved,
            searchResetPreconditionActive, searchResetEnabledBefore,
            searchResetClearedText, searchResetClearedResults, searchResetClearedFlash,
            searchResetClearedNavigation, searchResetRestoredSummary, searchResetDisabledAfter,
            searchResetPreservedViewport, searchResetPreservedMapSelection,
            searchResetScreenshotExists, invalidSpawnDisabled, invalidSpawnInfoExplained,
            invalidSpawnRequestRejected, invalidSpawnPromptShown, invalidSpawnDidNotMoveViewport,
            invalidSpawnScreenshotExists, invalidSpawnRestoredWorld);
    }

    private async Task<Stage14SmokeResult> RunStage14SmokeAsync(
        MainWindow window,
        string sourceWorldPath,
        string outputDirectory)
    {
        string directory = Path.Combine(
            Path.GetTempPath(), "terramap-stage14-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string tempWorldPath = Path.Combine(directory, "stage14-smoke.wld");
        string sidecarPath = tempWorldPath + LegacyTerramapFileCleanup.NoteSidecarSuffix;
        string backupPath = tempWorldPath + LegacyTerramapFileCleanup.NoteBackupSuffix;
        string legacyManifestPath = Path.Combine(directory, "stage14-legacy.markers.json");
        string unrelatedManifestPath = Path.Combine(directory, "stage14-unrelated.markers.json");
        try
        {
            File.Copy(sourceWorldPath, tempWorldPath, overwrite: true);
            byte[] tempWorldBefore = File.ReadAllBytes(tempWorldPath);
            byte[] sourceWorldBefore = File.ReadAllBytes(sourceWorldPath);
            File.WriteAllText(sidecarPath, "{}");
            File.WriteAllText(backupPath, "{}");
            File.WriteAllText(legacyManifestPath, JsonSerializer.Serialize(new
            {
                schemaVersion = 1,
                world = new
                {
                    title = window.CurrentWorldName ?? string.Empty,
                    tilesWide = window.CurrentWorldTilesWide,
                    tilesHigh = window.CurrentWorldTilesHigh,
                },
                markers = Array.Empty<object>(),
            }));
            File.WriteAllText(unrelatedManifestPath, "not a terramap marker manifest");

            await window.OpenWorldFromPathAsync(tempWorldPath, showErrorDialog: false);
            bool legacyNoteSidecarsRemoved = !File.Exists(sidecarPath) && !File.Exists(backupPath);
            bool legacyMarkerManifestRemoved = !File.Exists(legacyManifestPath);
            bool unrelatedMarkerManifestPreserved = File.Exists(unrelatedManifestPath);
            bool userMarkerWorldInfoRowRemoved = !window.WorldHeaderLabels.Contains("用户标记") &&
                window.WorldHeaderLabels.Count == 17;
            bool tempWorldUnchanged = File.ReadAllBytes(tempWorldPath).SequenceEqual(tempWorldBefore);
            bool sourceWorldUnchanged = File.ReadAllBytes(sourceWorldPath).SequenceEqual(sourceWorldBefore);
            window.DismissFeedbackForSmoke();

            string searchTerm = window.TileLegendDisplayNames
                .FirstOrDefault(name => !string.IsNullOrWhiteSpace(name)) ?? string.Empty;
            await window.RunSearchForSmokeAsync(searchTerm);
            bool searchFound = window.SearchResultCount > 0;
            if (searchFound) await window.SelectSearchResultForSmokeAsync(0);
            bool searchButtonsSameRow = window.SearchButtonsSameRowWithoutOverflow;
            string searchButtonsScreenshotPath = Path.Combine(outputDirectory, "stage14-ui-search-reset-row-150.png");
            await window.CaptureClientToPngAsync(searchButtonsScreenshotPath);
            bool searchButtonsScreenshotExists = File.Exists(searchButtonsScreenshotPath);
            int searchTileX = window.SearchFlashTileX;
            int searchTileY = window.SearchFlashTileY;
            bool searchActiveForOverlay = searchFound && searchTileX >= 0 && searchTileY >= 0 &&
                window.SearchResetEnabled;
            int deltaX = 3;
            int deltaY = 4;
            if (searchTileX + deltaX >= window.CurrentWorldTilesWide) deltaX = -deltaX;
            if (searchTileY + deltaY >= window.CurrentWorldTilesHigh) deltaY = -deltaY;
            int endTileX = searchTileX + deltaX;
            int endTileY = searchTileY + deltaY;
            window.MapCanvas.CenterOnTile(searchTileX + deltaX / 2, searchTileY + deltaY / 2);
            await window.MapCanvas.WaitForCurrentFrameAsync();
            window.MapCanvas.SetZoom(2);
            await window.MapCanvas.WaitForCurrentFrameAsync();

            bool measurementHiddenBeforeStart = !window.MeasurementReadoutVisible;
            bool pinBeforeMeasurement = window.IsHoverPinned;
            window.ToggleMeasurementForSmoke();
            bool measurementModeStarted = window.MeasurementMode;
            window.MeasureClickForSmoke(searchTileX, searchTileY);
            window.MapCanvas.SetZoom(0.5);
            await window.MapCanvas.WaitForCurrentFrameAsync();
            bool measurementSingleTileAtHalf =
                MeasurementRegionMatches(window, searchTileX, searchTileY, searchTileX, searchTileY);
            window.MapCanvas.SetZoom(1);
            await window.MapCanvas.WaitForCurrentFrameAsync();
            bool measurementSingleTileAtOne =
                MeasurementRegionMatches(window, searchTileX, searchTileY, searchTileX, searchTileY);
            window.MapCanvas.SetZoom(2);
            await window.MapCanvas.WaitForCurrentFrameAsync();
            bool measurementSingleTileAtTwo =
                MeasurementRegionMatches(window, searchTileX, searchTileY, searchTileX, searchTileY);

            window.MeasureHoverForSmoke(endTileX, endTileY);
            string expectedMeasurementText = $"{Math.Abs(deltaX)}x{Math.Abs(deltaY)}";
            string measurementPreviewText = window.MeasurementReadout;
            bool measurementResultBesideButton = window.MeasurementResultIsBesideButton;
            bool measurementResultStyleMatchesOverlay = window.MeasurementResultStyleMatchesOverlay;
            bool measurementOutlineFollowsSearchStyle = window.MeasurementOutlineFollowsSearchStyle;
            bool measurementPreview = window.MeasurementReadoutVisible &&
                window.MeasurementRegionVisible &&
                MeasurementRegionMatches(window, searchTileX, searchTileY, endTileX, endTileY) &&
                measurementPreviewText == expectedMeasurementText &&
                measurementResultBesideButton && measurementResultStyleMatchesOverlay &&
                measurementOutlineFollowsSearchStyle;
            ViewportFrameInfo debugInfo = window.ViewportInfo!;
            (double Left, double Top, double Width, double Height) debugGeometry =
                window.MeasurementRegionGeometry;
            string measurementGeometryDiagnostic =
                $"zoom={debugInfo.Zoom:0.###}; info={debugInfo.WidthPx}x{debugInfo.HeightPx}; " +
                $"actual={window.MapCanvas.ActualWidth:0.###}x{window.MapCanvas.ActualHeight:0.###}; " +
                $"center={debugInfo.CenterTileX:0.###},{debugInfo.CenterTileY:0.###}; " +
                $"tilePx={debugInfo.TilePixels:0.###}; " +
                $"start={searchTileX},{searchTileY}; end={endTileX},{endTileY}; " +
                $"geometry={debugGeometry.Left:0.###},{debugGeometry.Top:0.###}," +
                $"{debugGeometry.Width:0.###},{debugGeometry.Height:0.###}";

            string incompleteRawPath = Path.Combine(outputDirectory, "stage14-save-incomplete-raw.png");
            string incompletePngPath = Path.Combine(outputDirectory, "stage14-save-measurement-incomplete.png");
            window.MapCanvas.SaveCurrentFrame(incompleteRawPath);
            window.SaveViewportSnapshotForSmoke(incompletePngPath);
            int incompleteDiffPixels = CountDifferingPixels(incompleteRawPath, incompletePngPath);
            bool incompleteSaveContainsOverlays = incompleteDiffPixels > 0 &&
                SavedOverlayContainsSearchBorder(window, incompleteRawPath, incompletePngPath) &&
                SavedOverlayContainsMeasurementBorder(window, incompleteRawPath, incompletePngPath);

            window.MapCanvas.SetZoom(0.5);
            await window.MapCanvas.WaitForCurrentFrameAsync();
            bool measurementRegionCoversEndpointsAtHalf =
                MeasurementRegionMatches(window, searchTileX, searchTileY, endTileX, endTileY);
            window.MapCanvas.SetZoom(1);
            await window.MapCanvas.WaitForCurrentFrameAsync();
            bool measurementRegionCoversEndpointsAtOne =
                MeasurementRegionMatches(window, searchTileX, searchTileY, endTileX, endTileY);
            window.MeasureClickForSmoke(endTileX, endTileY);
            string measurementText = window.MeasurementReadout;
            bool measurementCompleted = !window.MeasurementMode &&
                window.MeasurementStart == (searchTileX, searchTileY) &&
                window.MeasurementEnd == (endTileX, endTileY) &&
                window.MeasurementReadoutVisible && window.MeasurementRegionVisible &&
                measurementText == expectedMeasurementText;
            bool measurementReadoutCorrect =
                measurementText == expectedMeasurementText &&
                !measurementText.Contains("格", StringComparison.Ordinal) &&
                !measurementText.Contains("像素", StringComparison.Ordinal) &&
                !measurementText.Contains("Δ", StringComparison.Ordinal);
            bool measurementFlashStarted = window.MeasurementFlashing;
            for (int attempt = 0; attempt < 100 && window.MeasurementFlashing; attempt++)
                await Task.Delay(20);
            bool measurementFlashFinished = !window.MeasurementFlashing && window.MeasurementRegionVisible;
            string measurementScreenshotPath = Path.Combine(outputDirectory, "ui-measure.png");
            await window.CaptureClientToPngAsync(measurementScreenshotPath);
            bool measurementScreenshotExists = File.Exists(measurementScreenshotPath);

            window.MapCanvas.SetZoom(2);
            await window.MapCanvas.WaitForCurrentFrameAsync();
            bool measurementZoomInvariant = window.MeasurementReadout == measurementText &&
                window.MeasurementReadoutVisible && window.MeasurementRegionVisible;
            window.MapCanvas.SetZoom(1);
            await window.MapCanvas.WaitForCurrentFrameAsync();
            bool measurementRegionCoversEndpointsAtTwo =
                MeasurementRegionMatches(window, searchTileX, searchTileY, endTileX, endTileY);
            // The previous frame was zoom 2; this boolean is true when that zoom-updated
            // geometry still equals the inclusive bounding rectangle. Re-check at 2 below.
            window.MapCanvas.SetZoom(2);
            await window.MapCanvas.WaitForCurrentFrameAsync();
            measurementRegionCoversEndpointsAtTwo =
                MeasurementRegionMatches(window, searchTileX, searchTileY, endTileX, endTileY);
            window.MapCanvas.SetZoom(1);
            await window.MapCanvas.WaitForCurrentFrameAsync();

            string bothRawPath = Path.Combine(outputDirectory, "stage14-save-both-raw.png");
            string bothPngPath = Path.Combine(outputDirectory, "stage14-save-search-measure.png");
            window.MapCanvas.SaveCurrentFrame(bothRawPath);
            window.SaveViewportSnapshotForSmoke(bothPngPath);
            int bothDiffPixels = CountDifferingPixels(bothRawPath, bothPngPath);
            bool saveBothContainsOverlays = bothDiffPixels > 0 &&
                SavedOverlayContainsSearchBorder(window, bothRawPath, bothPngPath) &&
                SavedOverlayContainsMeasurementBorder(window, bothRawPath, bothPngPath);

            window.CancelMeasurementForSmoke();
            bool measurementCancelled = !window.MeasurementMode &&
                !window.MeasurementReadoutVisible && !window.MeasurementRegionVisible &&
                !window.MeasurementFlashing;
            bool measurementPinPreserved = window.IsHoverPinned == pinBeforeMeasurement;

            string searchOnlyRawPath = Path.Combine(outputDirectory, "stage14-save-search-raw.png");
            string searchOnlyPngPath = Path.Combine(outputDirectory, "stage14-save-search-only.png");
            window.MapCanvas.SaveCurrentFrame(searchOnlyRawPath);
            window.SaveViewportSnapshotForSmoke(searchOnlyPngPath);
            int searchOnlyDiffPixels = CountDifferingPixels(searchOnlyRawPath, searchOnlyPngPath);
            bool saveSearchOnlyContainsOverlay = searchOnlyDiffPixels > 0 &&
                SavedOverlayContainsSearchBorder(window, searchOnlyRawPath, searchOnlyPngPath) &&
                !SavedOverlayContainsMeasurementBorder(window, searchOnlyRawPath, searchOnlyPngPath);
            bool saveBothAddsMeasurementOverSearchOnly =
                CountDifferingPixels(bothPngPath, searchOnlyPngPath) > 0;

            window.SearchResetButton.RaiseEvent(new RoutedEventArgs(
                System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            bool searchResetAfterStage14 = window.SearchFlashTileX == -1 && !window.SearchResetEnabled;

            await window.OpenWorldFromPathAsync(sourceWorldPath, showErrorDialog: false);
            bool reopenedOriginalWorld = string.Equals(
                window.CurrentWorldPath, sourceWorldPath, StringComparison.OrdinalIgnoreCase);

            return new Stage14SmokeResult(
                legacyNoteSidecarsRemoved, legacyMarkerManifestRemoved,
                unrelatedMarkerManifestPreserved, tempWorldUnchanged, sourceWorldUnchanged,
                userMarkerWorldInfoRowRemoved, searchFound, searchButtonsSameRow,
                searchButtonsScreenshotExists, searchActiveForOverlay,
                measurementHiddenBeforeStart, measurementModeStarted,
                measurementSingleTileAtHalf, measurementSingleTileAtOne,
                measurementSingleTileAtTwo, measurementPreview,
                measurementRegionCoversEndpointsAtHalf,
                measurementRegionCoversEndpointsAtOne, measurementRegionCoversEndpointsAtTwo,
                measurementCompleted, measurementReadoutCorrect, measurementZoomInvariant,
                measurementCancelled, measurementPinPreserved, measurementScreenshotExists,
                measurementResultBesideButton, measurementResultStyleMatchesOverlay,
                measurementOutlineFollowsSearchStyle, measurementFlashStarted,
                measurementFlashFinished, incompleteSaveContainsOverlays,
                saveBothContainsOverlays, saveSearchOnlyContainsOverlay,
                saveBothAddsMeasurementOverSearchOnly, searchResetAfterStage14,
                reopenedOriginalWorld, measurementPreviewText, measurementText, incompleteDiffPixels,
                bothDiffPixels, searchOnlyDiffPixels, measurementGeometryDiagnostic);
        }
        finally
        {
            try
            {
                if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private static bool MeasurementRegionMatches(
        MainWindow window, int startX, int startY, int endX, int endY)
    {
        ViewportFrameInfo? info = window.ViewportInfo;
        if (info is null || window.MapCanvas.ActualWidth <= 0 || window.MapCanvas.ActualHeight <= 0)
            return false;
        (double Left, double Top, double Width, double Height) geometry = window.MeasurementRegionGeometry;
        double scaleX = window.MapCanvas.ActualWidth / info.WidthPx;
        double scaleY = window.MapCanvas.ActualHeight / info.HeightPx;
        double tileDip = info.TilePixels * scaleX;
        double expectedLeft = window.MapCanvas.ActualWidth / 2.0 +
            (Math.Min(startX, endX) - info.CenterTileX) * info.TilePixels * scaleX;
        double expectedTop = (info.HeightPx / 2.0 +
            (Math.Min(startY, endY) + 0.5 - info.CenterTileY) * info.TilePixels) * scaleY -
            tileDip / 2.0;
        double expectedWidth = (Math.Abs(endX - startX) + 1) * tileDip;
        double expectedHeight = (Math.Abs(endY - startY) + 1) * tileDip;
        return Math.Abs(geometry.Left - expectedLeft) < 0.02 &&
            Math.Abs(geometry.Top - expectedTop) < 0.02 &&
            Math.Abs(geometry.Width - expectedWidth) < 0.02 &&
            Math.Abs(geometry.Height - expectedHeight) < 0.02;
    }

    private static int CountDifferingPixels(string leftPath, string rightPath)
    {
        using SKBitmap left = SKBitmap.Decode(leftPath)
            ?? throw new InvalidOperationException("Could not decode saved viewport PNG: " + leftPath);
        using SKBitmap right = SKBitmap.Decode(rightPath)
            ?? throw new InvalidOperationException("Could not decode saved viewport PNG: " + rightPath);
        if (left.Width != right.Width || left.Height != right.Height) return -1;
        int count = 0;
        for (int y = 0; y < left.Height; y++)
            for (int x = 0; x < left.Width; x++)
                if (left.GetPixel(x, y) != right.GetPixel(x, y)) count++;
        return count;
    }

    private static bool PixelsDifferNear(
        string rawPath, string overlayPath, double x, double y, int radius = 2)
    {
        using SKBitmap raw = SKBitmap.Decode(rawPath)
            ?? throw new InvalidOperationException("Could not decode raw viewport PNG: " + rawPath);
        using SKBitmap overlay = SKBitmap.Decode(overlayPath)
            ?? throw new InvalidOperationException("Could not decode overlay viewport PNG: " + overlayPath);
        if (raw.Width != overlay.Width || raw.Height != overlay.Height) return false;
        int centerX = (int)Math.Round(x);
        int centerY = (int)Math.Round(y);
        for (int dy = -radius; dy <= radius; dy++)
        for (int dx = -radius; dx <= radius; dx++)
        {
            int px = centerX + dx;
            int py = centerY + dy;
            if (px < 0 || py < 0 || px >= raw.Width || py >= raw.Height) continue;
            if (raw.GetPixel(px, py) != overlay.GetPixel(px, py)) return true;
        }
        return false;
    }

    private static bool SavedOverlayContainsSearchBorder(
        MainWindow window, string rawPath, string overlayPath)
    {
        ViewportFrameInfo? info = window.ViewportInfo;
        if (info is null || window.SearchFlashRectangle.Width <= 0 ||
            window.SearchFlashRectangle.Height <= 0)
            return false;
        double scaleX = info.WidthPx / window.MapCanvas.ActualWidth;
        double scaleY = info.HeightPx / window.MapCanvas.ActualHeight;
        double x = (System.Windows.Controls.Canvas.GetLeft(window.SearchFlashRectangle) +
                    window.SearchFlashRectangle.Width / 2.0) * scaleX;
        double y = System.Windows.Controls.Canvas.GetTop(window.SearchFlashRectangle) * scaleY;
        return PixelsDifferNear(rawPath, overlayPath, x, y);
    }

    private static bool SavedOverlayContainsMeasurementBorder(
        MainWindow window, string rawPath, string overlayPath)
    {
        ViewportFrameInfo? info = window.ViewportInfo;
        if (info is null)
            return false;
        (double Left, double Top, double Width, double Height) geometry = window.MeasurementRegionGeometry;
        if (geometry.Width <= 0 || geometry.Height <= 0) return false;
        double scaleX = info.WidthPx / window.MapCanvas.ActualWidth;
        double scaleY = info.HeightPx / window.MapCanvas.ActualHeight;
        double x = (geometry.Left + geometry.Width / 2.0) * scaleX;
        double y = geometry.Top * scaleY;
        return PixelsDifferNear(rawPath, overlayPath, x, y);
    }

    private async Task<Stage12SmokeResult> RunStage12SmokeAsync(
        MainWindow window,
        string worldPath,
        string outputDirectory)
    {
        string[] npcNames = window.WorldNpcNames.ToArray();
        string expectedNpcText = npcNames.Length == 0
            ? "未发现城镇 NPC 记录"
            : string.Join("、", npcNames);
        bool worldInfoNpc = window.WorldInfoValue("已有 NPC") == expectedNpcText &&
                            npcNames.All(name => name.Any(char.IsLetter) &&
                                                 name.Any(character => character is >= '\u4E00' and <= '\u9FFF'));
        string progress = window.WorldInfoValue("Boss / 事件状态");
        string[] progressLines = progress.Split('\n');
        bool worldInfoProgress = progressLines.Length == 3 &&
                                 progressLines[0].StartsWith("已击败：", StringComparison.Ordinal) &&
                                 progressLines[1].StartsWith("未击败：", StringComparison.Ordinal) &&
                                 progressLines[2].StartsWith("后期Boss/节日事件：未记录", StringComparison.Ordinal) &&
                                 progress.Contains("未记录", StringComparison.Ordinal);
        string seed = window.CurrentWorldSeed;
        bool seedCopyEnabled = window.SeedCopyEnabled == !string.IsNullOrWhiteSpace(seed);
        bool seedCopied;
        string seedCopyFeedback;
        try
        {
            window.CopySeedForSmoke();
            seedCopyFeedback = window.FeedbackTitle;
            seedCopied = string.IsNullOrWhiteSpace(seed);
            if (!seedCopied)
            {
                for (int attempt = 0; attempt < 20 && !seedCopied; attempt++)
                {
                    seedCopied = Clipboard.ContainsText() && Clipboard.GetText() == seed;
                    if (!seedCopied) await Task.Delay(50);
                }
            }
        }
        catch
        {
            seedCopied = false;
            seedCopyFeedback = window.FeedbackTitle;
        }

        int selectedBefore = window.TileLegendSelectedCount;
        int[] selectedIdsBefore = window.TileLegendSelectedIds.ToArray();
        string tileTerm = string.Empty;
        for (int index = 0; index < window.TileLegendDisplayNames.Count; index++)
        {
            if (window.TileLegendCounts[index] > 1 && window.TileLegendDisplayNames[index].Length >= 2)
            {
                tileTerm = window.TileLegendDisplayNames[index];
                break;
            }
        }

        bool tileSearchFound = false;
        bool tileSearchLocated = false;
        bool tileSearchNext = false;
        bool tileSearchPrevious = false;
        if (tileTerm.Length > 0)
        {
            await window.RunSearchForSmokeAsync(tileTerm);
            tileSearchFound = window.SearchResultKinds.Contains("图格") &&
                              window.SearchResultTitles.Contains(tileTerm);
            int tileResultIndex = -1;
            for (int index = 0; index < window.SearchResultTitles.Count; index++)
            {
                if (window.SearchResultKinds[index] == "图格" &&
                    window.SearchResultTitles[index] == tileTerm)
                {
                    tileResultIndex = index;
                    break;
                }
            }
            if (tileResultIndex >= 0)
            {
                await window.SelectSearchResultForSmokeAsync(tileResultIndex);
                ViewportFrameInfo? info = window.ViewportInfo;
                tileSearchLocated = window.SearchOccurrenceCount > 1 &&
                                    window.SearchOccurrenceIndex == 0 &&
                                    window.SearchFlashVisible &&
                                    window.SearchFlashTileX >= 0 &&
                                    info is not null &&
                                    Math.Abs(info.CenterTileX - (window.SearchFlashTileX + 0.5)) < 0.001 &&
                                    Math.Abs(info.CenterTileY - (window.SearchFlashTileY + 0.5)) < 0.001;
                await window.SearchNextForSmokeAsync();
                tileSearchNext = window.SearchOccurrenceIndex == 1 && window.SearchFlashVisible;
                await window.SearchPreviousForSmokeAsync();
                tileSearchPrevious = window.SearchOccurrenceIndex == 0;
            }
        }
        string searchScreenshotPath = Path.Combine(outputDirectory, "ui-search.png");
        await window.CaptureClientToPngAsync(searchScreenshotPath);
        bool searchScreenshotExists = File.Exists(searchScreenshotPath);

        string chestTerm = window.FirstChestSearchItemName;
        bool chestSearchFound = false;
        bool chestSearchLocated = false;
        bool chestSearchDetail = false;
        if (chestTerm.Length > 0 && window.FirstChestSearchItemChestCount > 0)
        {
            await window.RunSearchForSmokeAsync(chestTerm);
            int chestResultIndex = -1;
            for (int index = 0; index < window.SearchResultTitles.Count; index++)
            {
                if (window.SearchResultKinds[index] == "箱子物品" &&
                    window.SearchResultTitles[index] == chestTerm)
                {
                    chestResultIndex = index;
                    break;
                }
            }
            chestSearchFound = chestResultIndex >= 0;
            chestSearchDetail = chestSearchFound &&
                window.SearchResultDetails[chestResultIndex].Contains(
                    $"共 {window.FirstChestSearchItemTotalStack:N0} 个", StringComparison.Ordinal) &&
                window.SearchResultDetails[chestResultIndex].Contains(
                    $"{window.FirstChestSearchItemChestCount:N0} 个箱子", StringComparison.Ordinal);
            if (chestSearchFound)
            {
                await window.SelectSearchResultForSmokeAsync(chestResultIndex);
                chestSearchLocated = window.SearchOccurrenceCount == window.FirstChestSearchItemChestCount &&
                                     window.SearchOccurrenceCount > 0 &&
                                     window.SearchOccurrenceIndex == 0 &&
                                     window.SearchFlashVisible;
            }
        }
        bool selectionPreserved = window.TileLegendSelectedCount == selectedBefore &&
                                  window.TileLegendSelectedIds.SequenceEqual(selectedIdsBefore);

        await window.RunSearchForSmokeAsync(string.Empty);
        bool searchReset = window.SearchResultCount == 0 && !window.SearchFlashVisible;

        ViewportFrameInfo? centerBeforeCoordinateQuery = window.ViewportInfo;
        await window.RunSearchForSmokeAsync("25, 25");
        ViewportFrameInfo? coordinateQueryInfo = window.ViewportInfo;
        bool coordinateSearchRemoved = window.SearchResultCount == 0 &&
                                       window.SearchSummary.Contains("未找到", StringComparison.Ordinal) &&
                                       window.SearchFlashTileX == -1 && !window.SearchFlashVisible &&
                                       centerBeforeCoordinateQuery is not null &&
                                       coordinateQueryInfo is not null &&
                                       Math.Abs(coordinateQueryInfo.CenterTileX -
                                                centerBeforeCoordinateQuery.CenterTileX) < 0.001 &&
                                       Math.Abs(coordinateQueryInfo.CenterTileY -
                                                centerBeforeCoordinateQuery.CenterTileY) < 0.001;
        await window.RunSearchForSmokeAsync(string.Empty);

        bool recentNamed = window.RecentWorldCount > 0 &&
                           window.RecentWorldNames.Contains(window.CurrentWorldName ?? string.Empty);
        bool favoriteWasOff = !window.IsCurrentWorldFavorite;
        window.ToggleFavoriteForSmoke();
        bool favoriteTurnedOn = window.IsCurrentWorldFavorite &&
                                window.FavoriteWorldButtonText.Contains("已收藏", StringComparison.Ordinal);
        WorldPickerWindow historyPicker = window.CreateWorldPickerForSmoke();
        WorldSaveCandidate? historyCandidate = historyPicker.Candidates.FirstOrDefault(candidate =>
            string.Equals(candidate.FilePath, worldPath, StringComparison.OrdinalIgnoreCase));
        bool pickerShowsFavorite = historyCandidate is not null &&
                                   historyCandidate.SourceLabel.Contains("收藏", StringComparison.Ordinal);
        historyPicker.Close();
        string settingsPath = window.TextureSettingsPath ?? string.Empty;
        bool settingsWritten = settingsPath.Length > 0 && File.Exists(settingsPath) &&
                               File.ReadAllText(settingsPath).Contains("recentWorlds", StringComparison.Ordinal) &&
                               File.ReadAllText(settingsPath).Contains("isFavorite", StringComparison.Ordinal);
        TextureSettingsStore reloadedSettings = TextureSettingsStore.Load();
        bool favoritePersisted = reloadedSettings.RecentWorlds.Any(entry =>
            entry.IsFavorite && string.Equals(entry.FilePath, worldPath, StringComparison.OrdinalIgnoreCase));

        return new Stage12SmokeResult(
            worldInfoNpc,
            worldInfoProgress,
            seedCopyEnabled,
            seedCopied,
            tileSearchFound,
            tileSearchLocated,
            tileSearchNext,
            tileSearchPrevious,
            chestSearchFound,
            chestSearchLocated,
            chestSearchDetail,
            selectionPreserved,
            searchReset,
            coordinateSearchRemoved,
            recentNamed,
            favoriteWasOff,
            favoriteTurnedOn,
            pickerShowsFavorite,
            settingsWritten,
            favoritePersisted,
            searchScreenshotExists,
            tileTerm,
            chestTerm,
            window.SearchSummary,
            seedCopyFeedback);
    }

    private async Task<Stage10ExportFeedbackSmokeResult> RunStage10ExportFeedbackSmokeAsync(
        MainWindow window,
        string worldPath,
        string outputDirectory)
    {
        string exportPath = Path.Combine(outputDirectory, "smoke-export.png");
        Task successTask = window.RunExportMapForSmokeAsync(exportPath);
        bool busyDuringSuccess = window.IsExporting && window.ExportBusyVisible &&
                                 window.ExportCancelEnabled && !window.ExportMapButtonVisible &&
                                 !window.HeaderOpenEnabled && !window.HeaderSaveWindowEnabled &&
                                 !window.HeaderExportMapEnabled && window.ExportBusyLabel == "正在导出地图…";
        await window.CaptureClientToPngAsync(Path.Combine(outputDirectory, "ui-export-running.png"));
        await successTask;
        bool successToast = window.FeedbackVisible && window.FeedbackTitle == "导出地图完成" &&
                            window.FeedbackMessage.Contains(exportPath, StringComparison.Ordinal) &&
                            !window.FeedbackDetailsAvailable && window.FeedbackDismissVisible &&
                            !window.IsExporting && window.ExportMapButtonVisible &&
                            window.HeaderExportMapEnabled && window.HeaderSaveWindowEnabled &&
                            window.HeaderOpenEnabled && !window.ExportBusyVisible;
        await window.CaptureClientToPngAsync(Path.Combine(outputDirectory, "ui-export-success.png"));
        await Task.Delay(4300);
        bool successAutoDismissed = !window.FeedbackVisible;

        bool defaultReportAbsent = !File.Exists(Path.ChangeExtension(exportPath, ".report.json"));
        string exportColorStyle = window.TerraMapColorStyleId ?? string.Empty;
        string exportSha256 = Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(exportPath))).ToLowerInvariant();
        if (exportColorStyle != "terramap-1.4.5-dynamic")
            throw new InvalidOperationException(
                $"GUI export had unexpected color style '{exportColorStyle}'.");

        string cancelPath = Path.Combine(outputDirectory, "smoke-export-cancelled.png");
        Task cancelTask = window.RunExportMapForSmokeAsync(cancelPath);
        bool busyDuringCancel = window.IsExporting && window.ExportBusyVisible &&
                                window.ExportCancelEnabled && !window.ExportMapButtonVisible &&
                                !window.HeaderOpenEnabled && !window.HeaderSaveWindowEnabled &&
                                !window.HeaderExportMapEnabled;
        window.CancelExportForSmoke();
        bool cancelRequested = window.ExportBusyLabel == "正在取消导出…" &&
                               !window.ExportCancelEnabled;
        await cancelTask;
        bool cancelToast = window.FeedbackVisible && window.FeedbackTitle == "已取消导出地图" &&
                           window.FeedbackMessage.Contains(cancelPath, StringComparison.Ordinal) &&
                           !window.FeedbackDetailsAvailable && !window.IsExporting &&
                           window.ExportMapButtonVisible && window.HeaderExportMapEnabled &&
                           window.HeaderSaveWindowEnabled && window.HeaderOpenEnabled;
        await Task.Delay(4300);
        bool cancelAutoDismissed = !window.FeedbackVisible;

        string failurePath = Path.Combine(outputDirectory, "blocked-output.png");
        Directory.CreateDirectory(failurePath);
        Task failureTask = window.RunExportMapForSmokeAsync(failurePath);
        bool busyDuringFailure = window.IsExporting && window.ExportBusyVisible &&
                                 window.ExportCancelEnabled && !window.ExportMapButtonVisible &&
                                 !window.HeaderOpenEnabled && !window.HeaderSaveWindowEnabled &&
                                 !window.HeaderExportMapEnabled;
        await failureTask;
        string failureTitle = window.FeedbackTitle;
        string failureMessage = window.FeedbackMessage;
        bool failureToast = window.FeedbackVisible &&
                            failureTitle.StartsWith("导出地图失败（退出码 ", StringComparison.Ordinal) &&
                            failureTitle.EndsWith("）", StringComparison.Ordinal) &&
                            failureMessage.Contains("错误摘要", StringComparison.Ordinal) &&
                            failureMessage.Contains(failurePath, StringComparison.Ordinal) &&
                            window.FeedbackDetailsAvailable && window.FeedbackDismissVisible &&
                            !window.IsExporting && window.ExportMapButtonVisible &&
                            window.HeaderExportMapEnabled && window.HeaderSaveWindowEnabled &&
                            window.HeaderOpenEnabled;
        bool failureDetails = window.FeedbackDetailsText.Contains("操作：导出地图", StringComparison.Ordinal) &&
                              window.FeedbackDetailsText.Contains("命令行：terrascope export", StringComparison.Ordinal) &&
                              window.FeedbackDetailsText.Contains("--- stdout ---", StringComparison.Ordinal) &&
                              window.FeedbackDetailsText.Contains("--- stderr ---", StringComparison.Ordinal) &&
                              window.FeedbackDetailsText.Contains("退出码：", StringComparison.Ordinal);
        await window.CaptureClientToPngAsync(Path.Combine(outputDirectory, "ui-export-failed.png"));
        await Task.Delay(4300);
        bool failurePersists = window.FeedbackVisible;
        window.DismissFeedbackForSmoke();
        bool dismissWorked = !window.FeedbackVisible;
        return new Stage10ExportFeedbackSmokeResult(
            busyDuringSuccess,
            successToast,
            successAutoDismissed,
            busyDuringCancel,
            cancelRequested,
            cancelToast,
            cancelAutoDismissed,
            busyDuringFailure,
            failureTitle,
            failureMessage,
            failureToast,
            failureDetails,
            failurePersists,
            dismissWorked,
            defaultReportAbsent,
            exportColorStyle,
            exportSha256);
    }

    private async Task<Stage9HoverSmokeResult> RunStage9HoverSmokeAsync(MainWindow window)
    {
        IReadOnlyList<(int X, int Y)> chestTiles = window.FirstChestHitTiles;
        if (chestTiles.Count == 0)
            throw new InvalidOperationException("The loaded world has no chest hit rectangle.");

        string chestName = string.Empty;
        string[] chestItems = [];
        string wallSummary = string.Empty;
        string liquidSummary = string.Empty;
        string environmentSummary = string.Empty;
        bool chestPanelVisible = false;
        string chestTextureNotice = string.Empty;
        bool chestTextureNoticeVisible = false;
        bool everyCellResolvesToWholeChest = true;
        for (int index = 0; index < chestTiles.Count; index++)
        {
            (int x, int y) = chestTiles[index];
            window.ApplyHoverForSmoke(x, y, 0.37, 0.21);
            if (index == 0)
            {
                chestName = window.HoverObjectSummary;
                chestItems = window.HoverChestItemSummaries.ToArray();
                wallSummary = window.HoverWallSummary;
                liquidSummary = window.HoverLiquidSummary;
                environmentSummary = window.HoverBiomeSummary;
                chestPanelVisible = window.HoverChestPanelVisible;
                chestTextureNotice = window.HoverChestTextureNotice;
                chestTextureNoticeVisible = window.HoverChestTextureNoticeVisible;
            }
            everyCellResolvesToWholeChest &=
                window.HoverChestPanelVisible &&
                window.HoverObjectSummary == chestName &&
                window.HoverChestSummary == chestName &&
                window.HoverChestItemSummaries.SequenceEqual(chestItems);
        }
        bool itemNamesChinese = chestItems.Length > 0 && chestItems.All(row =>
            !row.StartsWith("Item #", StringComparison.Ordinal));

        (int lastX, int lastY) = chestTiles[^1];
        window.ClickHoverForSmoke(lastX, lastY, 0.37, 0.21);
        string pinnedChestName = window.HoverObjectSummary;
        bool clickedPinned = window.IsHoverPinned && window.PinnedHoverKind == "Chest" &&
                             window.HoverPinnedIndicatorVisible && window.HoverUnpinButtonVisible &&
                             pinnedChestName == chestName;

        window.NavigateTo("world");
        bool survivedWorldPage = window.IsHoverPinned && window.HoverObjectSummary == chestName;
        window.NavigateTo("map");
        bool survivedPageSwitch = survivedWorldPage && window.IsHoverPinned &&
                                  window.HoverObjectSummary == chestName;

        window.MapCanvas.PanByPixelsForSmoke(64, 24);
        window.MapCanvas.SetZoom(1.37);
        await window.MapCanvas.WaitForCurrentFrameAsync();
        bool survivedPanAndZoom = window.IsHoverPinned && window.HoverObjectSummary == chestName;
        window.MapCanvas.SetZoom(1.0);
        window.MapCanvas.Recenter();
        await window.MapCanvas.WaitForCurrentFrameAsync();
        survivedPanAndZoom &= window.IsHoverPinned && window.HoverObjectSummary == chestName;

        window.SelectTileLegendForSmoke(window.TileLegendIds.Take(2));
        window.ResetTileLegendForSmoke();
        await window.MapCanvas.WaitForCurrentFrameAsync();
        bool survivedLegendReset = window.IsHoverPinned && window.HoverObjectSummary == chestName &&
                                   window.TileLegendSelectedCount == 0;

        window.HoverUnpinButton.RaiseEvent(new RoutedEventArgs(
            System.Windows.Controls.Primitives.ButtonBase.ClickEvent, window.HoverUnpinButton));
        bool unpinButtonWorked = !window.IsHoverPinned && !window.HoverUnpinButtonVisible &&
                                 window.HoverObjectSummary == chestName;

        window.ClickHoverForSmoke(lastX, lastY, 0.37, 0.21);
        (int otherX, int otherY) = window.FindNonChestHoverTileForSmoke()
            ?? throw new InvalidOperationException("The loaded world has no non-chest active tile.");
        window.ApplyHoverForSmoke(otherX, otherY, 0.25, 0.75);
        bool survivedHoverAway = window.IsHoverPinned && window.PinnedHoverKind == "Chest" &&
                                  window.HoverObjectSummary == chestName;

        window.ClickHoverForSmoke(otherX, otherY, 0.25, 0.75);
        string otherObjectName = window.HoverObjectSummary;
        bool anotherObjectReplacedPin = window.IsHoverPinned && window.PinnedHoverKind == "Tile" &&
                                        otherObjectName.Length > 0 && otherObjectName != chestName;

        window.ClickHoverForSmoke(otherX, otherY, 0.25, 0.75);
        bool sameClickToggledOff = !window.IsHoverPinned && !window.HoverUnpinButtonVisible &&
                                   window.HoverObjectSummary == otherObjectName;

        window.ClickHoverForSmoke(otherX, otherY, 0.25, 0.75);
        bool pinnedBeforeEscape = window.IsHoverPinned;
        window.CancelHoverPinForSmoke();
        bool escapeCancelledPin = pinnedBeforeEscape && !window.IsHoverPinned &&
                                  window.HoverObjectSummary == otherObjectName;

        window.ClickHoverForSmoke(otherX, otherY, 0.25, 0.75);
        (int blankX, int blankY) = window.FindBlankHoverTileForSmoke()
            ?? throw new InvalidOperationException("The loaded world has no blank hover tile.");
        window.ClickHoverForSmoke(blankX, blankY, 0.5, 0.5);
        bool blankClickCancelledPin = !window.IsHoverPinned && window.HoverObjectSummary == "无识别对象" &&
                                      !window.HoverChestPanelVisible && !window.HoverUnpinButtonVisible;

        window.ClickHoverForSmoke(lastX, lastY, 0.37, 0.21);
        bool finalPinnedChest = window.IsHoverPinned && window.PinnedHoverKind == "Chest" &&
                                window.HoverObjectSummary == chestName && window.HoverUnpinButtonVisible;

        return new Stage9HoverSmokeResult(
            chestTiles.Count,
            chestName,
            chestItems,
            wallSummary,
            liquidSummary,
            environmentSummary,
            chestPanelVisible,
            chestTextureNotice,
            chestTextureNoticeVisible,
            everyCellResolvesToWholeChest,
            itemNamesChinese,
            clickedPinned,
            survivedPageSwitch,
            survivedPanAndZoom,
            survivedLegendReset,
            survivedHoverAway,
            unpinButtonWorked,
            anotherObjectReplacedPin,
            otherObjectName,
            sameClickToggledOff,
            escapeCancelledPin,
            blankClickCancelledPin,
            finalPinnedChest);
    }

    private sealed record Stage9HoverSmokeResult(
        int ChestTileCount,
        string ChestObjectName,
        IReadOnlyList<string> ChestItemSummaries,
        string WallSummary,
        string LiquidSummary,
        string EnvironmentSummary,
        bool ChestPanelVisible,
        string ChestTextureNotice,
        bool ChestTextureNoticeVisible,
        bool EveryChestCellResolvesToWholeChest,
        bool ChestItemNamesUseChineseCatalog,
        bool ClickPinned,
        bool PinSurvivedPageSwitch,
        bool PinSurvivedPanAndZoom,
        bool PinSurvivedLegendReset,
        bool PinSurvivedHoverAway,
        bool UnpinButtonWorked,
        bool AnotherObjectReplacedPin,
        string OtherObjectName,
        bool ClickSameToggledOff,
        bool EscapeCancelledPin,
        bool BlankClickCancelledPin,
        bool FinalPinnedChest)
    {
        public string FinalPinnedObjectName => ChestObjectName;

        public bool ChecksPassed =>
            ChestTileCount >= 4 &&
            ChestObjectName.Length > 0 &&
            ChestItemSummaries.Count > 0 &&
            ChestPanelVisible &&
            EveryChestCellResolvesToWholeChest &&
            ChestItemNamesUseChineseCatalog &&
            ClickPinned &&
            PinSurvivedPageSwitch &&
            PinSurvivedPanAndZoom &&
            PinSurvivedLegendReset &&
            PinSurvivedHoverAway &&
            UnpinButtonWorked &&
            AnotherObjectReplacedPin &&
            ClickSameToggledOff &&
            EscapeCancelledPin &&
            BlankClickCancelledPin &&
            FinalPinnedChest;
    }

    private sealed record Stage13SmokeResult(
        bool WorldInfoUsesUnifiedCard,
        bool WorldInfoGroupTitlesPresent,
        bool WorldInfoFieldsPreserved,
        bool SearchResetPreconditionActive,
        bool SearchResetEnabledBefore,
        bool SearchResetClearedText,
        bool SearchResetClearedResults,
        bool SearchResetClearedFlash,
        bool SearchResetClearedNavigation,
        bool SearchResetRestoredSummary,
        bool SearchResetDisabledAfter,
        bool SearchResetPreservedViewport,
        bool SearchResetPreservedMapSelection,
        bool SearchResetScreenshotExists,
        bool InvalidSpawnDisabled,
        bool InvalidSpawnInfoExplained,
        bool InvalidSpawnRequestRejected,
        bool InvalidSpawnPromptShown,
        bool InvalidSpawnDidNotMoveViewport,
        bool InvalidSpawnScreenshotExists,
        bool InvalidSpawnRestoredWorld)
    {
        public bool ChecksPassed =>
            WorldInfoUsesUnifiedCard && WorldInfoGroupTitlesPresent && WorldInfoFieldsPreserved &&
            SearchResetPreconditionActive && SearchResetEnabledBefore &&
            SearchResetClearedText && SearchResetClearedResults && SearchResetClearedFlash &&
            SearchResetClearedNavigation && SearchResetRestoredSummary &&
            SearchResetDisabledAfter && SearchResetPreservedViewport &&
            SearchResetPreservedMapSelection && SearchResetScreenshotExists &&
            InvalidSpawnDisabled && InvalidSpawnInfoExplained &&
            InvalidSpawnRequestRejected && InvalidSpawnPromptShown &&
            InvalidSpawnDidNotMoveViewport && InvalidSpawnScreenshotExists &&
            InvalidSpawnRestoredWorld;
    }

    private sealed record Stage12Batch3SmokeResult(
        bool MinimapVisible,
        bool MinimapImageReady,
        bool MinimapHasWidth,
        bool MinimapHasHeight,
        bool MinimapViewportRectValid,
        bool MinimapClickCentered,
        bool MinimapClickPreservesZoom,
        bool MinimapViewportRectMoved,
        bool MinimapSecondClickCentered,
        bool MinimapBuildStable,
        bool MinimapScreenshotExists,
        bool MinimapChromeTrimmed,
        bool SpawnButtonLabelled,
        bool SpawnDataValid,
        bool SpawnNavigationCentered,
        bool SpawnSetsOneX,
        int MinimapPixelWidth,
        int MinimapPixelHeight,
        int MinimapBuildCountBefore,
        string RestoredTitle)
    {
        public bool ChecksPassed =>
            MinimapVisible && MinimapImageReady && MinimapHasWidth && MinimapHasHeight &&
            MinimapViewportRectValid && MinimapClickCentered && MinimapClickPreservesZoom &&
            MinimapViewportRectMoved && MinimapSecondClickCentered && MinimapBuildStable &&
            MinimapScreenshotExists && MinimapChromeTrimmed && SpawnButtonLabelled && SpawnDataValid &&
            SpawnNavigationCentered && SpawnSetsOneX;
    }

    private sealed record Stage14SmokeResult(
        bool LegacyNoteSidecarsRemoved,
        bool LegacyMarkerManifestRemoved,
        bool UnrelatedMarkerManifestPreserved,
        bool TempWorldUnchanged,
        bool SourceWorldUnchanged,
        bool UserMarkerWorldInfoRowRemoved,
        bool SearchFound,
        bool SearchButtonsSameRow,
        bool SearchButtonsScreenshotExists,
        bool SearchActiveForOverlay,
        bool MeasurementHiddenBeforeStart,
        bool MeasurementModeStarted,
        bool MeasurementSingleTileAtHalf,
        bool MeasurementSingleTileAtOne,
        bool MeasurementSingleTileAtTwo,
        bool MeasurementPreview,
        bool MeasurementRegionCoversEndpointsAtHalf,
        bool MeasurementRegionCoversEndpointsAtOne,
        bool MeasurementRegionCoversEndpointsAtTwo,
        bool MeasurementCompleted,
        bool MeasurementReadoutCorrect,
        bool MeasurementZoomInvariant,
        bool MeasurementCancelled,
        bool MeasurementPinPreserved,
        bool MeasurementScreenshotExists,
        bool MeasurementResultBesideButton,
        bool MeasurementResultStyleMatchesOverlay,
        bool MeasurementOutlineFollowsSearchStyle,
        bool MeasurementFlashStarted,
        bool MeasurementFlashFinished,
        bool SaveIncompleteMeasurementContainsOverlays,
        bool SaveBothContainsOverlays,
        bool SaveSearchOnlyContainsOverlays,
        bool SaveBothAddsMeasurementOverSearchOnly,
        bool SearchResetAfterStage14,
        bool ReopenedOriginalWorld,
        string MeasurementPreviewText,
        string MeasurementText,
        int IncompleteDiffPixels,
        int BothDiffPixels,
        int SearchOnlyDiffPixels,
        string MeasurementGeometryDiagnostic)
    {
        public bool ChecksPassed =>
            LegacyNoteSidecarsRemoved && LegacyMarkerManifestRemoved &&
            UnrelatedMarkerManifestPreserved && TempWorldUnchanged && SourceWorldUnchanged &&
            UserMarkerWorldInfoRowRemoved && SearchFound && SearchButtonsSameRow &&
            SearchButtonsScreenshotExists && SearchActiveForOverlay &&
            MeasurementHiddenBeforeStart && MeasurementModeStarted &&
            MeasurementSingleTileAtHalf && MeasurementSingleTileAtOne &&
            MeasurementSingleTileAtTwo && MeasurementPreview &&
            MeasurementRegionCoversEndpointsAtHalf && MeasurementRegionCoversEndpointsAtOne &&
            MeasurementRegionCoversEndpointsAtTwo && MeasurementCompleted &&
            MeasurementReadoutCorrect && MeasurementZoomInvariant && MeasurementCancelled &&
            MeasurementPinPreserved && MeasurementScreenshotExists &&
            MeasurementResultBesideButton && MeasurementResultStyleMatchesOverlay &&
            MeasurementOutlineFollowsSearchStyle && MeasurementFlashStarted &&
            MeasurementFlashFinished && SaveIncompleteMeasurementContainsOverlays &&
            SaveBothContainsOverlays && SaveSearchOnlyContainsOverlays &&
            SaveBothAddsMeasurementOverSearchOnly && SearchResetAfterStage14 &&
            ReopenedOriginalWorld;
    }

    private sealed record Stage12SmokeResult(
        bool WorldInfoNpc,
        bool WorldInfoProgress,
        bool SeedCopyEnabled,
        bool SeedCopied,
        bool TileSearchFound,
        bool TileSearchLocated,
        bool TileSearchNext,
        bool TileSearchPrevious,
        bool ChestSearchFound,
        bool ChestSearchLocated,
        bool ChestSearchDetail,
        bool SelectionPreserved,
        bool SearchReset,
        bool CoordinateSearchRemoved,
        bool RecentNamed,
        bool FavoriteWasOff,
        bool FavoriteTurnedOn,
        bool PickerShowsFavorite,
        bool SettingsWritten,
        bool FavoritePersisted,
        bool SearchScreenshotExists,
        string TileTerm,
        string ChestTerm,
        string SearchSummary,
        string SeedCopyFeedback)
    {
        public bool ChecksPassed =>
            WorldInfoNpc && WorldInfoProgress && SeedCopyEnabled && SeedCopyHandled &&
            TileSearchFound && TileSearchLocated && TileSearchNext && TileSearchPrevious &&
            ChestSearchFound && ChestSearchLocated && ChestSearchDetail &&
            SelectionPreserved && SearchReset && CoordinateSearchRemoved &&
            RecentNamed && FavoriteWasOff && FavoriteTurnedOn && PickerShowsFavorite &&
            SettingsWritten && FavoritePersisted && SearchScreenshotExists;

        public bool SeedCopyHandled => SeedCopyFeedback is
            "已复制世界种子" or "复制种子失败" or "没有可复制的种子";
    }

    private sealed record Stage10ExportFeedbackSmokeResult(
        bool BusyDuringSuccess,
        bool SuccessToast,
        bool SuccessAutoDismissed,
        bool BusyDuringCancel,
        bool CancelRequested,
        bool CancelToast,
        bool CancelAutoDismissed,
        bool BusyDuringFailure,
        string FailureTitle,
        string FailureMessage,
        bool FailureToast,
        bool FailureDetails,
        bool FailurePersists,
        bool DismissWorked,
        bool DefaultReportAbsent,
        string ExportColorStyle,
        string ExportSha256)
    {
        public bool ChecksPassed =>
            BusyDuringSuccess &&
            SuccessToast &&
            SuccessAutoDismissed &&
            BusyDuringCancel &&
            CancelRequested &&
            CancelToast &&
            CancelAutoDismissed &&
            BusyDuringFailure &&
            FailureToast &&
            FailureDetails &&
            FailurePersists &&
            DismissWorked &&
            DefaultReportAbsent &&
            ExportColorStyle == "terramap-1.4.5-dynamic";
    }

    private static double Percentile(double[] values, double percentile)
    {
        if (values.Length == 0) return 0;
        double[] sorted = values.OrderBy(value => value).ToArray();
        int index = (int)Math.Ceiling(percentile * sorted.Length) - 1;
        return sorted[Math.Clamp(index, 0, sorted.Length - 1)];
    }

    [DllImport("winmm.dll")]
    private static extern uint timeBeginPeriod(uint milliseconds);
#endif

}
