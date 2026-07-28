using System.Drawing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MaterialDesignThemes.Wpf;
using KanimLib;
using KAnimGui.Core.Kanim;
using KAnimGui.Core.Preview;

namespace KAnimGui.Presentation.Preview;

/// <summary>
/// Composes the preview controllers and binds them to the named WPF controls.
/// </summary>
public sealed class KAnimPreviewWindowComposition : IDisposable
{
    private readonly FrameworkElement root;
    private readonly Window owner;
    private readonly DispatcherTimer playbackTimer = new(DispatcherPriority.Render);
    private readonly KAnimPreviewTreeController treeController;
    private readonly KAnimPreviewPlaybackCoordinator playbackCoordinator;
    private readonly KAnimPreviewFileController fileController;
    private readonly KAnimPreviewCommandController commandController;
    private KAnimPreviewSessionController sessionController = null!;
    private KAnimGui.Windows.KAnimPreviewPaletteWindow? paletteWindow;
    private bool resumePlaybackWhenActive;
    private bool isWorkspaceActive = true;
    private PreviewColorAdjustment colorAdjustment = PreviewColorAdjustment.Disabled;
    private readonly PreviewColorAdjustmentStore colorAdjustments = new();
    private IReadOnlyDictionary<KAnimElement, PreviewColorAdjustment>? allAnimationColorAdjustmentsCache;
    private IReadOnlyList<PreviewAnimationSequenceColorEntry>? animationPaletteClipboard;
    private string? animationPaletteClipboardSource;

    public KAnimPreviewWindowComposition(
        Window owner,
        FrameworkElement root,
        KAnimPreviewLoadService loadService,
        KAnimPreviewRenderService renderService,
        KAnimPreviewImageService imageService,
        KAnimPreviewExportService exportService,
        KAnimPreviewGifExportService gifExportService,
        Action? close = null)
    {
        this.owner = owner ?? throw new ArgumentNullException(nameof(owner));
        this.root = root ?? throw new ArgumentNullException(nameof(root));
        fileController = new KAnimPreviewFileController(
            Find<StackPanel>("ContentPanel"), Find<PackIcon>("UploadIcon"), Find<TextBlock>("HintText"));
        playbackCoordinator = new KAnimPreviewPlaybackCoordinator(
            playbackTimer,
            Find<ComboBox>("AnimationComboBox"),
            Find<Button>("PlayPauseButton"),
            Find<Button>("PreviousFrameButton"),
            Find<Button>("NextFrameButton"),
            Find<Slider>("FrameSlider"),
            Find<Slider>("PlaybackSpeedSlider"),
            Find<ListBox>("FrameListBox"),
            Find<ListBox>("ElementListBox"),
            Find<TextBlock>("FrameStatusText"),
            Find<TextBlock>("PlaybackSpeedText"),
            () => sessionController.Data,
            RenderCurrentAnimationFrame,
            UpdateParameterInfo,
            clearCaches: renderService.ClearCaches);
        treeController = new KAnimPreviewTreeController(
            Find<TreeView>("BuildTreeView"),
            new KAnimTreeModelBuilder(),
            () => sessionController.Data,
            () => playbackCoordinator.CurrentBank,
            bank => Find<ComboBox>("AnimationComboBox").SelectedItem = bank,
            (frameIndex, elementIndex, toggle) =>
                playbackCoordinator.SelectFrameAndElement(frameIndex, elementIndex, toggle),
            StartPlayback,
            StopPlayback,
            RenderCurrentAnimationFrame,
            UpdateTextureView,
            UpdateParameterInfo);
        commandController = new KAnimPreviewCommandController(
            Find<TreeView>("BuildTreeView"),
            Find<DataGrid>("ParameterDataGrid"),
            Find<AnimationViewport>("PreviewViewport"),
            fileController,
            exportService,
            imageService,
            renderService,
            gifExportService,
            () => sessionController.Data,
            () => playbackCoordinator.CurrentBank,
            () => colorAdjustment,
            () => colorAdjustments.BuildAdjustments,
            GetAllAnimationColorAdjustments,
            () => playbackCoordinator.SelectedElementIndices.Count > 0
                ? playbackCoordinator.SelectedElementIndices.ToHashSet()
                : null,
            treeController.GetSelectedValue,
            StopPlayback,
            () => sessionController.CancelLoading(),
            ClearPreviewData,
            UpdateTextureView,
            RenderCurrentAnimationFrame,
            selection => OpenFiles(selection.TextureFile!, selection.BuildFile!, selection.AnimFile!));
        sessionController = new KAnimPreviewSessionController(
            loadService,
            renderService,
            fileController,
            new KAnimPreviewTexturePresenter(),
            Find<AnimationViewport>("PreviewViewport"),
            new PreviewParameterInspector(),
            Find<DataGrid>("ParameterDataGrid"),
            () => playbackCoordinator.CurrentBank,
            () => playbackCoordinator.CurrentFrameIndex,
            () => playbackCoordinator.SelectedElementIndex,
            () => new PreviewRenderOptions(
                Find<CheckBox>("ShowOriginCheckBox").IsChecked == true,
                Find<CheckBox>("ShowBoundsCheckBox").IsChecked == true,
                Find<CheckBox>("HighlightElementCheckBox").IsChecked == true,
                playbackCoordinator.SelectedElementIndex,
                colorAdjustment,
                playbackCoordinator.SelectedElementIndices.Count > 0
                    ? playbackCoordinator.SelectedElementIndices.ToHashSet()
                    : null,
                GetCurrentAnimationColorAdjustments()),
            () => colorAdjustments.BuildAdjustments,
            () => treeController.Refresh(sessionController.Data),
            playbackCoordinator.Initialize,
            playbackCoordinator.RenderedFrame,
            value => Find<TextBlock>("FrameStatusText").Text = value,
            () => owner.Activate());
        var dropController = new KAnimPreviewDropController(
            Find<Card>("DropCard"),
            Find<PackIcon>("UploadIcon"),
            Find<TextBlock>("HintText"),
            fileController,
            selection => OpenFiles(selection.TextureFile!, selection.BuildFile!, selection.AnimFile!),
            commandController.Reset,
            commandController.OpenFilesDialog);
        new KAnimPreviewWindowBinding(root).Attach(
            treeController,
            playbackCoordinator,
            commandController,
            dropController,
            () => SetPreviewBackground(true),
            () => SetPreviewBackground(false),
            OpenSettings,
            close ?? owner.Close,
            SelectViewportPoint,
            SelectViewportRegion,
            OpenPalette,
            RenderCurrentAnimationFrame,
            CopyAnimationPalette,
            PasteAnimationPalette,
            () => animationPaletteClipboard is not null);
        ApplySettings();
    }

    public void OpenFiles(string textureFile, string buildFile, string animFile)
    {
        colorAdjustments.Clear();
        animationPaletteClipboard = null;
        animationPaletteClipboardSource = null;
        allAnimationColorAdjustmentsCache = null;
        colorAdjustment = PreviewColorAdjustment.Disabled;
        sessionController.OpenFiles(textureFile, buildFile, animFile);
    }

    public bool HasLoadedFiles(string textureFile, string buildFile, string animFile) =>
        sessionController.HasLoadedFiles(textureFile, buildFile, animFile);

    public void OpenFilesAndPlay(string textureFile, string buildFile, string animFile) =>
        OpenFilesAndPlayCore(textureFile, buildFile, animFile);

    public Task OpenFilesAndPlayAsync(string textureFile, string buildFile, string animFile) =>
        OpenFilesAndPlayAsyncCore(textureFile, buildFile, animFile);

    public void SetWorkspaceActive(bool isActive)
    {
        isWorkspaceActive = isActive;
        if (isActive)
        {
            if (resumePlaybackWhenActive)
            {
                resumePlaybackWhenActive = false;
                StartPlayback();
            }

            return;
        }

        if (playbackCoordinator.IsPlaying)
        {
            resumePlaybackWhenActive = true;
            playbackCoordinator.Pause();
        }
    }

    public void Dispose()
    {
        paletteWindow?.Close();
        paletteWindow = null;
        sessionController.Dispose();
        StopPlayback();
        playbackCoordinator.Dispose();
    }

    private T Find<T>(string name) where T : class => (root.FindName(name) as T)
        ?? throw new InvalidOperationException($"Preview control '{name}' was not found.");

    private void SetPreviewBackground(bool dark) =>
        Find<AnimationViewport>("PreviewViewport").SetBackground(dark);

    private void OpenSettings()
    {
        var settings = new KAnimGui.Windows.KAnimPreviewSettingsWindow
        {
            Owner = owner
        };
        if (settings.ShowDialog() == true)
        {
            ApplySettings();
        }
    }

    private void OpenPalette()
    {
        if (paletteWindow is null)
        {
            paletteWindow = new KAnimGui.Windows.KAnimPreviewPaletteWindow
            {
                Owner = owner,
                WindowStartupLocation = WindowStartupLocation.CenterOwner
            };
            paletteWindow.AdjustmentChanged += SetColorAdjustment;
            paletteWindow.Closed += (_, _) => paletteWindow = null;
        }

        if (!paletteWindow.IsVisible)
        {
            paletteWindow.Show();
        }

        SyncPaletteAdjustmentForSelection();
        paletteWindow.Activate();
    }

    private void CopyAnimationPalette()
    {
        if (treeController.GetSelectedValue() is not KAnimBank bank)
        {
            SetPaletteStatus("请先选择一个动画序列，再复制序列调色");
            return;
        }

        IReadOnlyList<PreviewAnimationSequenceColorEntry> entries =
            colorAdjustments.GetAnimationSequenceAdjustments(bank);
        if (entries.Count == 0)
        {
            animationPaletteClipboard = null;
            animationPaletteClipboardSource = null;
            SetPaletteStatus($"动画序列“{bank.Name}”没有可复制的序列调色");
            return;
        }

        animationPaletteClipboard = entries;
        animationPaletteClipboardSource = bank.Name;
        SetPaletteStatus($"已复制“{bank.Name}”的 {entries.Count} 个序列调色，可粘贴到其他动画");
    }

    private void PasteAnimationPalette()
    {
        if (treeController.GetSelectedValue() is not KAnimBank targetBank)
        {
            SetPaletteStatus("请先选择要应用调色的动画序列");
            return;
        }

        if (animationPaletteClipboard is not { Count: > 0 } clipboard)
        {
            SetPaletteStatus("还没有复制的动画序列调色");
            return;
        }

        Dictionary<int, PreviewColorAdjustment> mapped = MapAnimationPaletteEntries(
            clipboard,
            targetBank);
        if (mapped.Count == 0)
        {
            SetPaletteStatus("当前动画没有匹配的元素，未粘贴调色");
            return;
        }

        colorAdjustments.ReplaceAnimationSequenceAdjustments(
            targetBank,
            mapped.Select(pair => (pair.Key, pair.Value)));
        allAnimationColorAdjustmentsCache = null;
        SyncPaletteAdjustmentForSelection();
        sessionController.RenderCurrentAnimationFrame();
        SetPaletteStatus($"已将“{animationPaletteClipboardSource}”的调色应用到“{targetBank.Name}” ({mapped.Count} 个元素)");
    }

    private static Dictionary<int, PreviewColorAdjustment> MapAnimationPaletteEntries(
        IReadOnlyList<PreviewAnimationSequenceColorEntry> sourceEntries,
        KAnimBank targetBank)
    {
        var targetIdentities = new Dictionary<int, (int SymbolHash, int FrameNumber, int FolderHash)>();
        foreach (KAnimFrame frame in targetBank.Frames)
        {
            foreach (var (element, index) in frame.Elements.Select((element, index) => (element, index)))
            {
                targetIdentities.TryAdd(index, (element.SymbolHash, element.FrameNumber, element.FolderHash));
            }
        }

        var result = new Dictionary<int, PreviewColorAdjustment>();
        var usedTargetIndices = new HashSet<int>();
        foreach (PreviewAnimationSequenceColorEntry source in sourceEntries)
        {
            int? matchedIndex = null;
            if (targetIdentities.TryGetValue(source.ElementIndex, out var sameIndex) &&
                sameIndex == (source.SymbolHash, source.FrameNumber, source.FolderHash))
            {
                matchedIndex = source.ElementIndex;
            }
            else
            {
                foreach (var pair in targetIdentities)
                {
                    if (!usedTargetIndices.Contains(pair.Key) &&
                        pair.Value == (source.SymbolHash, source.FrameNumber, source.FolderHash))
                    {
                        matchedIndex = pair.Key;
                        break;
                    }
                }
            }

            // Different exports can omit FolderHash or reorder metadata while
            // keeping the animation slot layout intact, so use the original
            // slot as a conservative fallback.
            if (matchedIndex is null &&
                targetIdentities.ContainsKey(source.ElementIndex) &&
                !usedTargetIndices.Contains(source.ElementIndex))
            {
                matchedIndex = source.ElementIndex;
            }

            if (matchedIndex is null || !usedTargetIndices.Add(matchedIndex.Value))
            {
                continue;
            }

            result[matchedIndex.Value] = source.Adjustment;
        }

        return result;
    }

    private void SetPaletteStatus(string message) => Find<TextBlock>("FrameStatusText").Text = message;

    private void ApplySettings()
    {
        Find<CheckBox>("ShowOriginCheckBox").IsChecked = Properties.Default.PreviewShowOrigin;
        Find<CheckBox>("ShowBoundsCheckBox").IsChecked = Properties.Default.PreviewShowBounds;
        Find<CheckBox>("HighlightElementCheckBox").IsChecked = Properties.Default.PreviewHighlightElement;
        SetPreviewBackground(Properties.Default.PreviewDarkBackground);
        if (!Properties.Default.PreviewAutoPlayAnimation)
        {
            StopPlayback();
        }

        RenderCurrentAnimationFrame();
    }

    private void StopPlayback() => playbackCoordinator.Stop();

    private void StartPlayback()
    {
        if (!isWorkspaceActive)
        {
            resumePlaybackWhenActive = true;
            return;
        }

        playbackCoordinator.Start();
    }

    private bool SelectViewportPoint(System.Windows.Point imagePoint, ModifierKeys modifiers)
    {
        PreviewViewportSelection? selection = sessionController.HitTestViewport(imagePoint);
        if (selection is null)
        {
            return false;
        }

        if (selection.Bank is { } bank)
        {
            if (modifiers.HasFlag(ModifierKeys.Control))
            {
                playbackCoordinator.SelectElementFromViewport(selection.ElementIndex, modifiers);
            }
            else if (!treeController.SelectAnimationElement(
                    bank,
                    selection.FrameIndex,
                    selection.ElementIndex))
            {
                playbackCoordinator.SelectElementFromViewport(selection.ElementIndex, modifiers);
            }

            return true;
        }

        return treeController.SelectValue(selection.Value);
    }

    private bool SelectViewportRegion(System.Windows.Rect imageRect, ModifierKeys modifiers)
    {
        if (playbackCoordinator.CurrentBank is not { } bank ||
            playbackCoordinator.CurrentFrameIndex < 0)
        {
            return false;
        }

        IReadOnlyList<int> hitIndices = sessionController.HitTestAnimationElements(imageRect);
        if (hitIndices.Count == 0)
        {
            return false;
        }

        var selectedIndices = hitIndices.ToHashSet();
        if (modifiers.HasFlag(ModifierKeys.Control))
        {
            selectedIndices.UnionWith(playbackCoordinator.SelectedElementIndices);
        }

        return treeController.SelectAnimationElements(
            bank,
            playbackCoordinator.CurrentFrameIndex,
            selectedIndices.OrderBy(index => index).ToArray());
    }

    private void RenderCurrentAnimationFrame()
    {
        SyncPaletteAdjustmentForSelection();
        sessionController.RenderCurrentAnimationFrame();
    }

    private void UpdateParameterInfo(object selectedObj) => sessionController.UpdateParameterInfo(selectedObj);

    private void SetColorAdjustment(PreviewColorAdjustment adjustment)
    {
        adjustment = adjustment.Normalize();
        if (adjustment.Scope == PreviewColorAdjustmentScope.Smart)
        {
            adjustment = ResolveSmartAdjustment(adjustment);
        }

        if (adjustment.Scope == PreviewColorAdjustmentScope.Global)
        {
            colorAdjustment = adjustment with
            {
                Target = PreviewColorAdjustmentTarget.AllElements,
                Scope = PreviewColorAdjustmentScope.Global
            };
        }
        else
        {
            colorAdjustment = PreviewColorAdjustment.Disabled;
            KFrame? buildFrame = treeController.GetSelectedValue() as KFrame;
            var selectedElements = GetSelectedAnimationElements();
            colorAdjustments.Apply(
                adjustment,
                buildFrame,
                playbackCoordinator.CurrentBank,
                selectedElements);
        }

        allAnimationColorAdjustmentsCache = null;
        sessionController.SetColorAdjustment(colorAdjustment);
    }

    private PreviewColorAdjustment ResolveSmartAdjustment(PreviewColorAdjustment adjustment)
    {
        if (treeController.GetSelectedValue() is KFrame)
        {
            return adjustment with
            {
                Scope = PreviewColorAdjustmentScope.BuildFrame,
                Target = PreviewColorAdjustmentTarget.SelectedElements
            };
        }

        if (playbackCoordinator.CurrentBank is not null &&
            playbackCoordinator.CurrentFrame is not null &&
            GetSelectedAnimationElements().Count > 0)
        {
            return adjustment with
            {
                Scope = PreviewColorAdjustmentScope.AnimationSequence,
                Target = PreviewColorAdjustmentTarget.SelectedElements
            };
        }

        return adjustment with
        {
            Scope = PreviewColorAdjustmentScope.Global,
            Target = PreviewColorAdjustmentTarget.AllElements
        };
    }

    private void SyncPaletteAdjustmentForSelection()
    {
        KAnimGui.Windows.KAnimPreviewPaletteWindow? window = paletteWindow;
        if (window is null || !window.IsVisible)
        {
            return;
        }

        object? selectedValue = treeController.GetSelectedValue();
        bool isBuildSelection = selectedValue is KFrame;
        bool isAnimationSelection = !isBuildSelection &&
            (selectedValue is KAnimElement ||
                (selectedValue is null && playbackCoordinator.SelectedElementIndices.Count > 0));
        PreviewColorAdjustmentScope scope = colorAdjustment.Scope;
        PreviewColorAdjustment adjustment = colorAdjustment;
        if (colorAdjustment.Scope == PreviewColorAdjustmentScope.Global && colorAdjustment.Enabled)
        {
            scope = PreviewColorAdjustmentScope.Global;
        }
        else if (isBuildSelection && selectedValue is KFrame buildFrame)
        {
            if (colorAdjustments.TryGetBuildAdjustment(buildFrame, out var buildAdjustment))
            {
                scope = PreviewColorAdjustmentScope.BuildFrame;
                adjustment = buildAdjustment with
                {
                    Scope = scope,
                    Target = PreviewColorAdjustmentTarget.SelectedElements
                };
            }
            else
            {
                scope = PreviewColorAdjustmentScope.Smart;
                adjustment = GetPaletteFallback(scope);
            }
        }
        else if (isAnimationSelection && playbackCoordinator.CurrentBank is { } bank &&
                 playbackCoordinator.CurrentFrame is { } frame)
        {
            int primaryIndex = playbackCoordinator.SelectedElementIndex;
            scope = GetAnimationPaletteScope(bank, primaryIndex);
            adjustment = primaryIndex >= 0 && primaryIndex < frame.Elements.Count &&
                TryGetAnimationPaletteAdjustment(
                    bank,
                    primaryIndex,
                    frame.Elements[primaryIndex],
                    out var animationAdjustment,
                    out scope)
                ? animationAdjustment with
                {
                    Scope = scope,
                    Target = PreviewColorAdjustmentTarget.SelectedElements
                }
                : GetPaletteFallback(scope);
        }
        else
        {
            scope = PreviewColorAdjustmentScope.Global;
            adjustment = window.LastUserAdjustment;
        }

        window.SetAdjustment(
            adjustment with { Scope = scope },
            isBuildSelection || isAnimationSelection,
            allowBuildScope: isBuildSelection,
            allowAnimationScope: isAnimationSelection);
    }

    private PreviewColorAdjustment GetPaletteFallback(PreviewColorAdjustmentScope scope)
    {
        PreviewColorAdjustment fallback = paletteWindow?.LastUserAdjustment ?? PreviewColorAdjustment.Disabled;
        return fallback with
        {
            Scope = scope,
            Target = scope == PreviewColorAdjustmentScope.Global
                ? PreviewColorAdjustmentTarget.AllElements
                : PreviewColorAdjustmentTarget.SelectedElements
        };
    }

    private IReadOnlyList<(int Index, KAnimElement Element)> GetSelectedAnimationElements()
    {
        if (playbackCoordinator.CurrentFrame is not { } frame)
        {
            return Array.Empty<(int, KAnimElement)>();
        }

        return playbackCoordinator.SelectedElementIndices
            .Where(index => index >= 0 && index < frame.Elements.Count)
            .Select(index => (index, frame.Elements[index]))
            .ToArray();
    }

    private IReadOnlyDictionary<KAnimElement, PreviewColorAdjustment> GetCurrentAnimationColorAdjustments()
    {
        return playbackCoordinator.CurrentBank is { } bank &&
            sessionController.Data?.Build is { } build
            ? colorAdjustments.GetAnimationAdjustments(
                bank,
                playbackCoordinator.CurrentFrameIndex,
                build)
            : new Dictionary<KAnimElement, PreviewColorAdjustment>();
    }

    private IReadOnlyDictionary<KAnimElement, PreviewColorAdjustment> GetAllAnimationColorAdjustments()
    {
        return allAnimationColorAdjustmentsCache ??= colorAdjustments.GetAllAnimationAdjustments(
            sessionController.Data?.Anim,
            sessionController.Data?.Build);
    }

    private PreviewColorAdjustmentScope GetAnimationPaletteScope(KAnimBank bank, int elementIndex)
    {
        if (playbackCoordinator.CurrentFrame is { } frame &&
            elementIndex >= 0 && elementIndex < frame.Elements.Count &&
            colorAdjustments.TryGetAnimationOverride(
                bank,
                elementIndex,
                frame.Elements[elementIndex],
                out var adjustment) &&
            adjustment.Scope == PreviewColorAdjustmentScope.AnimationSequence)
        {
            return PreviewColorAdjustmentScope.AnimationSequence;
        }

        return PreviewColorAdjustmentScope.Smart;
    }

    private bool TryGetAnimationPaletteAdjustment(
        KAnimBank bank,
        int elementIndex,
        KAnimElement element,
        out PreviewColorAdjustment adjustment,
        out PreviewColorAdjustmentScope scope)
    {
        if (colorAdjustments.TryGetAnimationOverride(bank, elementIndex, element, out adjustment))
        {
            scope = adjustment.Scope;
            return true;
        }

        if (sessionController.Data?.Build is { } build &&
            KAnimBuildResolver.ResolveFrame(build, element) is { } buildFrame &&
            colorAdjustments.TryGetBuildAdjustment(buildFrame, out adjustment))
        {
            // Display inherited Build color, but keep Smart scope so the next
            // edit creates an animation override instead of changing the source.
            scope = PreviewColorAdjustmentScope.Smart;
            adjustment = adjustment with
            {
                Scope = scope,
                Target = PreviewColorAdjustmentTarget.SelectedElements
            };
            return true;
        }

        adjustment = GetPaletteFallback(PreviewColorAdjustmentScope.Smart);
        scope = PreviewColorAdjustmentScope.Smart;
        return false;
    }

    private bool TryGetEffectiveAnimationAdjustment(
        KAnimBank bank,
        int elementIndex,
        KAnimElement element,
        out PreviewColorAdjustment adjustment)
    {
        if (colorAdjustments.TryGetAnimationAdjustment(bank, elementIndex, element, out adjustment))
        {
            return true;
        }

        if (sessionController.Data?.Build is { } build &&
            KAnimBuildResolver.ResolveFrame(build, element) is { } buildFrame &&
            colorAdjustments.TryGetBuildAdjustment(buildFrame, out adjustment))
        {
            return true;
        }

        adjustment = default;
        return false;
    }

    private void ClearPreviewData()
    {
        colorAdjustments.Clear();
        animationPaletteClipboard = null;
        animationPaletteClipboardSource = null;
        allAnimationColorAdjustmentsCache = null;
        colorAdjustment = PreviewColorAdjustment.Disabled;
        sessionController.Clear();
    }

    private void OpenFilesAndPlayCore(string textureFile, string buildFile, string animFile)
    {
        colorAdjustments.Clear();
        animationPaletteClipboard = null;
        animationPaletteClipboardSource = null;
        allAnimationColorAdjustmentsCache = null;
        colorAdjustment = PreviewColorAdjustment.Disabled;
        sessionController.OpenFilesAndPlay(textureFile, buildFile, animFile, StartPlayback);
    }

    private Task OpenFilesAndPlayAsyncCore(string textureFile, string buildFile, string animFile)
    {
        colorAdjustments.Clear();
        animationPaletteClipboard = null;
        animationPaletteClipboardSource = null;
        allAnimationColorAdjustmentsCache = null;
        colorAdjustment = PreviewColorAdjustment.Disabled;
        return sessionController.OpenFilesAndPlayAsync(textureFile, buildFile, animFile, StartPlayback);
    }

    private void UpdateTextureView(BitmapImage? image, Rectangle[]? frames = null, PointF[]? pivots = null)
    {
        SyncPaletteAdjustmentForSelection();
        sessionController.UpdateTextureView(image, frames, pivots);
    }
}
