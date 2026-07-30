using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using MaterialDesignThemes.Wpf;

namespace KAnimGui.Presentation.Preview;

/// <summary>
/// Keeps WPF event hookup out of the preview window's lifecycle code.
/// </summary>
public sealed class KAnimPreviewWindowBinding
{
    private readonly FrameworkElement root;

    public KAnimPreviewWindowBinding(FrameworkElement root)
    {
        this.root = root ?? throw new ArgumentNullException(nameof(root));
    }

    public void Attach(
        KAnimPreviewTreeController tree,
        KAnimPreviewPlaybackCoordinator playback,
        KAnimPreviewCommandController commands,
        KAnimPreviewDropController drop,
        Action setDarkBackground,
        Action setLightBackground,
        Action openSettings,
        Action close,
        Func<System.Windows.Point, ModifierKeys, bool> selectViewportPoint,
        Func<System.Windows.Rect, ModifierKeys, bool> selectViewportRegion,
        Action openPalette,
        Action renderCurrentFrame,
        Action? copyAnimationPalette = null,
        Action? pasteAnimationPalette = null,
        Func<bool>? canPasteAnimationPalette = null)
    {
        var search = Find<TextBox>("TreeSearchBox");
        var treeView = Find<TreeView>("BuildTreeView");
        var dropCard = Find<Card>("DropCard");
        var previewSurface = Find<Border>("PreviewSurface");
        var viewport = Find<AnimationViewport>("PreviewViewport");
        var frameList = Find<ListBox>("FrameListBox");
        var elementList = Find<ListBox>("ElementListBox");
        var animation = Find<ComboBox>("AnimationComboBox");
        var frameSlider = Find<Slider>("FrameSlider");
        var speedSlider = Find<Slider>("PlaybackSpeedSlider");
        var previous = Find<Button>("PreviousFrameButton");
        var playPause = Find<Button>("PlayPauseButton");
        var next = Find<Button>("NextFrameButton");
        var origin = Find<CheckBox>("ShowOriginCheckBox");
        var bounds = Find<CheckBox>("ShowBoundsCheckBox");
        var highlight = Find<CheckBox>("HighlightElementCheckBox");
        var resetViewport = Find<Button>("ResetViewportButton");
        var paletteButton = Find<Button>("OpenPaletteButton");

        search.TextChanged += (_, _) => tree.SetSearchText(search.Text);
        treeView.SelectedItemChanged += (_, _) => tree.HandleSelectedItemChanged();
        treeView.AddHandler(TreeViewItem.PreviewMouseLeftButtonDownEvent,
            new MouseButtonEventHandler((_, e) =>
            {
                if (e.OriginalSource is DependencyObject source &&
                    FindAncestorTreeItem(source) is { } item &&
                    !IsTreeExpanderClick(source) &&
                    tree.HandleTreeItemPointerSelection(item, Keyboard.Modifiers))
                {
                    e.Handled = true;
                }
            }));
        treeView.AddHandler(TreeViewItem.PreviewMouseRightButtonDownEvent,
            new MouseButtonEventHandler(SelectTreeItemOnRightClick));

        dropCard.DragEnter += (_, e) => drop.DragEnter(e);
        dropCard.DragLeave += (_, _) => drop.DragLeave();
        dropCard.Drop += (_, e) => drop.Drop(e);
        dropCard.MouseDown += (_, e) =>
        {
            if (e.ClickCount >= 2)
            {
                drop.DoubleClick();
            }
        };
        dropCard.MouseEnter += (_, _) => drop.MouseEnter();
        previewSurface.DragEnter += (_, e) => drop.DragEnter(e);
        previewSurface.DragLeave += (_, _) => drop.DragLeave();
        previewSurface.Drop += (_, e) => drop.Drop(e);
        viewport.ImageClicked += (_, e) => selectViewportPoint(e.ImagePoint, Keyboard.Modifiers);
        viewport.ImageRegionSelected += (_, e) => selectViewportRegion(e.ImageRect, Keyboard.Modifiers);
        bool viewportContextMenuTarget = false;
        viewport.ImageRightClicked += (_, e) =>
        {
            viewportContextMenuTarget = selectViewportPoint(e.ImagePoint, Keyboard.Modifiers);
        };
        viewport.ContextMenuOpening += (_, e) =>
        {
            if (!viewportContextMenuTarget)
            {
                e.Handled = true;
            }
        };

        frameList.SelectionChanged += (_, _) => playback.OnFrameListSelectionChanged(frameList.SelectedItem);
        elementList.SelectionChanged += (_, _) => playback.OnElementListSelectionChanged(elementList.SelectedItem);
        animation.SelectionChanged += (_, _) => playback.OnAnimationSelectionChanged();
        animation.PreviewMouseWheel += (_, e) =>
        {
            if (!KAnimGui.Properties.Default.PreviewWheelAnimationSwitch)
            {
                e.Handled = true;
                return;
            }

            playback.OnAnimationMouseWheel(e.Delta);
            e.Handled = true;
        };
        root.PreviewKeyDown += (_, e) =>
        {
            if (e.IsRepeat || IsTextInputFocused())
            {
                return;
            }

            PreviewShortcut resetViewShortcut = PreviewShortcut.Parse(
                Properties.Default.PreviewResetViewShortcut,
                new PreviewShortcut(Key.H, ModifierKeys.None));
            PreviewShortcut playPauseShortcut = PreviewShortcut.Parse(
                Properties.Default.PreviewPlayPauseShortcut,
                new PreviewShortcut(Key.Space, ModifierKeys.None));

            ModifierKeys paletteModifiers = e.KeyboardDevice.Modifiers;
            if (paletteModifiers == (ModifierKeys.Control | ModifierKeys.Shift) &&
                e.Key == Key.C &&
                copyAnimationPalette is not null)
            {
                copyAnimationPalette();
                e.Handled = true;
            }
            else if (paletteModifiers == (ModifierKeys.Control | ModifierKeys.Shift) &&
                e.Key == Key.V &&
                pasteAnimationPalette is not null)
            {
                pasteAnimationPalette();
                e.Handled = true;
            }
            else if (resetViewShortcut.Matches(e))
            {
                viewport.ResetTransform();
                viewport.Focus();
                e.Handled = true;
            }
            else if (playPauseShortcut.Matches(e))
            {
                playback.OnPlayPause();
                e.Handled = true;
            }
        };
        previous.Click += (_, _) => playback.OnPreviousFrame();
        playPause.Click += (_, _) => playback.OnPlayPause();
        next.Click += (_, _) => playback.OnNextFrame();
        frameSlider.ValueChanged += (_, e) => playback.OnFrameSliderChanged(e.NewValue);
        speedSlider.ValueChanged += (_, e) => playback.OnPlaybackSpeedChanged(e.NewValue);
        origin.Checked += (_, _) => renderCurrentFrame();
        origin.Unchecked += (_, _) => renderCurrentFrame();
        bounds.Checked += (_, _) => renderCurrentFrame();
        bounds.Unchecked += (_, _) => renderCurrentFrame();
        highlight.Checked += (_, _) => renderCurrentFrame();
        highlight.Unchecked += (_, _) => renderCurrentFrame();
        resetViewport.Click += (_, _) =>
        {
            viewport.ResetTransform();
            viewport.Focus();
        };
        paletteButton.Click += (_, _) => openPalette();

        Find<MenuItem>("MenuOpen").Click += (_, _) =>
        {
            if (commands.HasAnyFile)
            {
                commands.Reset();
            }
            else
            {
                commands.OpenFilesDialog();
            }
        };
        Find<MenuItem>("MenuSavePackage").Click += (_, _) => commands.SavePackage();
        Find<MenuItem>("MenuExportPng").Click += (_, _) => commands.ExportTexture();
        Find<MenuItem>("MenuExportGif").Click += async (_, _) => await commands.ExportAnimationGifAsync();
        Find<MenuItem>("MenuExportAllGif").Click += async (_, _) => await commands.ExportAllAnimationsGifAsync();
        Find<MenuItem>("MenuExit").Click += (_, _) => close();
        Find<MenuItem>("MenuBackgroundBlack").Click += (_, _) => setDarkBackground();
        Find<MenuItem>("MenuBackgroundWhite").Click += (_, _) => setLightBackground();
        Find<MenuItem>("MenuPlayPause").Click += (_, _) => playback.OnPlayPause();
        Find<MenuItem>("MenuPreviousFrame").Click += (_, _) => playback.OnPreviousFrame();
        Find<MenuItem>("MenuNextFrame").Click += (_, _) => playback.OnNextFrame();
        Find<MenuItem>("MenuDiagnosePackage").Click += (_, _) => commands.Diagnose();
        Find<MenuItem>("MenuSettings").Click += (_, _) => openSettings();
        if (treeView.Resources["TreeViewItemContextMenu"] is ContextMenu contextMenu)
        {
            viewport.ContextMenu = contextMenu;
            contextMenu.Opened += (_, e) =>
            {
                if (contextMenu.PlacementTarget is TreeViewItem item)
                {
                    item.IsSelected = true;
                }
                else if (ReferenceEquals(contextMenu.PlacementTarget, viewport) &&
                    !viewportContextMenuTarget)
                {
                    e.Handled = true;
                }

                viewportContextMenuTarget = false;
            };
            ((MenuItem)contextMenu.Items[0]).Click += (_, _) => commands.ExportSelectedImage();
            ((MenuItem)contextMenu.Items[1]).Click += (_, _) => commands.ReplaceSelectedImage();
            if (contextMenu.Items.Count > 4)
            {
                MenuItem copyPalette = (MenuItem)contextMenu.Items[3];
                MenuItem pastePalette = (MenuItem)contextMenu.Items[4];
                copyPalette.IsEnabled = false;
                pastePalette.IsEnabled = false;
                copyPalette.Click += (_, _) => copyAnimationPalette?.Invoke();
                pastePalette.Click += (_, _) => pasteAnimationPalette?.Invoke();
                contextMenu.Opened += (_, _) =>
                {
                    bool isAnimation = tree.GetSelectedValue() is KanimLib.KAnimBank;
                    copyPalette.IsEnabled = isAnimation;
                    pastePalette.IsEnabled = isAnimation && (canPasteAnimationPalette?.Invoke() ?? false);
                };
            }
        }
    }

    private T Find<T>(string name) where T : class => (root.FindName(name) as T)
        ?? throw new InvalidOperationException($"Preview control '{name}' was not found.");

    private static void SelectTreeItemOnRightClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is TreeView && e.OriginalSource is DependencyObject source)
        {
            TreeViewItem? item = FindAncestorTreeItem(source);
            if (item is not null)
            {
                item.IsSelected = true;
            }
        }
    }

    private static TreeViewItem? FindAncestorTreeItem(DependencyObject source)
    {
        DependencyObject? current = source;
        while (current is not null)
        {
            if (current is TreeViewItem item)
            {
                return item;
            }

            current = current is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }

        return null;
    }

    private static bool IsTreeExpanderClick(DependencyObject source)
    {
        DependencyObject? current = source;
        while (current is not null)
        {
            if (current is TreeViewItem)
            {
                return false;
            }

            // MaterialDesign's TreeViewItem template uses a ToggleButton for
            // the disclosure arrow. Let that click reach the default WPF
            // expand/collapse logic instead of treating it as a selection.
            if (current is ButtonBase)
            {
                return true;
            }

            current = current is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }

        return false;
    }

    private static bool IsTextInputFocused() =>
        Keyboard.FocusedElement is TextBoxBase or PasswordBox or RichTextBox;
}
