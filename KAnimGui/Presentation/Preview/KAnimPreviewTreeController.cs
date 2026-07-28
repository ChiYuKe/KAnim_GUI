using System.Drawing;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using KanimLib;
using KAnimGui.Core.Kanim;
using MaterialDesignThemes.Wpf;

namespace KAnimGui.Presentation.Preview;

/// <summary>
/// Owns TreeView materialization and selection mapping for the previewer.
/// The window only supplies rendering/playback callbacks.
/// </summary>
public sealed class KAnimPreviewTreeController
{
    private readonly TreeView treeView;
    private readonly KAnimTreeModelBuilder modelBuilder;
    private readonly Func<KAnimPackage?> getData;
    private readonly Func<KAnimBank?> getCurrentBank;
    private readonly Action<KAnimBank> selectBank;
    private readonly Action<int, int, bool> selectFrameAndElement;
    private readonly Action startPlayback;
    private readonly Action stopPlayback;
    private readonly Action renderCurrentFrame;
    private readonly Action<BitmapImage?, Rectangle[]?, PointF[]?> updateTexture;
    private readonly Action<object> updateParameters;
    private readonly HashSet<TreeViewItem> multiSelectedTreeItems = new();
    private TreeViewItem? selectionAnchor;
    private bool suppressSelectionChanged;
    private string searchText = string.Empty;

    public KAnimPreviewTreeController(
        TreeView treeView,
        KAnimTreeModelBuilder modelBuilder,
        Func<KAnimPackage?> getData,
        Func<KAnimBank?> getCurrentBank,
        Action<KAnimBank> selectBank,
        Action<int, int, bool> selectFrameAndElement,
        Action startPlayback,
        Action stopPlayback,
        Action renderCurrentFrame,
        Action<BitmapImage?, Rectangle[]?, PointF[]?> updateTexture,
        Action<object> updateParameters)
    {
        this.treeView = treeView ?? throw new ArgumentNullException(nameof(treeView));
        this.modelBuilder = modelBuilder ?? throw new ArgumentNullException(nameof(modelBuilder));
        this.getData = getData ?? throw new ArgumentNullException(nameof(getData));
        this.getCurrentBank = getCurrentBank ?? throw new ArgumentNullException(nameof(getCurrentBank));
        this.selectBank = selectBank ?? throw new ArgumentNullException(nameof(selectBank));
        this.selectFrameAndElement = selectFrameAndElement ?? throw new ArgumentNullException(nameof(selectFrameAndElement));
        this.startPlayback = startPlayback ?? throw new ArgumentNullException(nameof(startPlayback));
        this.stopPlayback = stopPlayback ?? throw new ArgumentNullException(nameof(stopPlayback));
        this.renderCurrentFrame = renderCurrentFrame ?? throw new ArgumentNullException(nameof(renderCurrentFrame));
        this.updateTexture = updateTexture ?? throw new ArgumentNullException(nameof(updateTexture));
        this.updateParameters = updateParameters ?? throw new ArgumentNullException(nameof(updateParameters));
    }

    public void Refresh(KAnimPackage? data)
    {
        ClearMultiSelectionVisuals();
        selectionAnchor = null;
        treeView.Items.Clear();
        if (data is null)
        {
            return;
        }

        foreach (var node in modelBuilder.Build(data.Build, data.Anim, searchText))
        {
            var treeItem = CreateTreeNode(node);
            treeItem.IsExpanded = true;
            treeView.Items.Add(treeItem);
        }
    }

    public void SetSearchText(string? value)
    {
        searchText = value?.Trim() ?? string.Empty;
        Refresh(getData());
    }

    public object? GetSelectedValue()
    {
        return treeView.SelectedItem is TreeViewItem item ? GetTreeItemValue(item) : null;
    }

    public bool SelectValue(object value)
    {
        ArgumentNullException.ThrowIfNull(value);
        TreeViewItem? item = FindTreeItem(treeView, tag => ReferenceEquals(tag.Value, value));
        return item is not null && SelectTreeItem(item);
    }

    public bool SelectAnimationElement(KAnimBank bank, int frameIndex, int elementIndex)
    {
        ArgumentNullException.ThrowIfNull(bank);
        TreeViewItem? bankItem = FindTreeItem(
            treeView,
            tag => ReferenceEquals(tag.Value, bank));
        if (bankItem is null)
        {
            return false;
        }

        if (bankItem.Tag is TreeNodeTag &&
            bankItem.Items.Count == 1 &&
            bankItem.Items[0] is TreeViewItem { Tag: null })
        {
            HandleBankExpanded(bankItem);
        }

        bankItem.IsExpanded = true;
        TreeViewItem? elementItem = FindTreeItem(
            bankItem,
            tag => ReferenceEquals(tag.Bank, bank) &&
                tag.FrameIndex == frameIndex &&
                tag.ElementIndex == elementIndex);
        return elementItem is not null && SelectTreeItem(elementItem);
    }

    public bool SelectAnimationElements(
        KAnimBank bank,
        int frameIndex,
        IReadOnlyCollection<int> elementIndices)
    {
        ArgumentNullException.ThrowIfNull(bank);
        ArgumentNullException.ThrowIfNull(elementIndices);
        if (elementIndices.Count == 0)
        {
            return false;
        }

        TreeViewItem? bankItem = FindTreeItem(treeView, tag => ReferenceEquals(tag.Value, bank));
        if (bankItem is null)
        {
            return false;
        }

        if (bankItem.Items.Count == 1 && bankItem.Items[0] is TreeViewItem { Tag: null })
        {
            HandleBankExpanded(bankItem);
        }

        bankItem.IsExpanded = true;
        var elementItems = elementIndices
            .Where(index => index >= 0)
            .Select(index => FindTreeItem(
                bankItem,
                tag => ReferenceEquals(tag.Bank, bank) &&
                    tag.FrameIndex == frameIndex &&
                    tag.ElementIndex == index))
            .Where(item => item is not null)
            .Cast<TreeViewItem>()
            .ToList();
        if (elementItems.Count == 0)
        {
            return false;
        }

        ClearMultiSelectionVisuals();
        selectionAnchor = elementItems[0];
        foreach (TreeViewItem elementItem in elementItems)
        {
            multiSelectedTreeItems.Add(elementItem);
            SetMultiSelectionVisual(elementItem, true);
        }

        suppressSelectionChanged = true;
        try
        {
            elementItems[0].IsSelected = true;
        }
        finally
        {
            suppressSelectionChanged = false;
        }

        HandleSelectedItemChanged(toggleElement: false, selectedRange: elementItems);
        elementItems[0].BringIntoView();
        return true;
    }

    public bool HandleTreeItemPointerSelection(TreeViewItem item, ModifierKeys modifiers)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Tag is not TreeNodeTag tag || !IsRangeSelectable(tag))
        {
            ClearMultiSelectionVisuals();
            selectionAnchor = null;
            return false;
        }

        if (modifiers.HasFlag(ModifierKeys.Shift))
        {
            TreeViewItem? anchor = selectionAnchor ?? treeView.SelectedItem as TreeViewItem;
            List<TreeViewItem>? range = null;
            if (anchor?.Tag is TreeNodeTag anchorTag &&
                IsRangeSelectable(anchorTag) &&
                anchorTag.Type == tag.Type)
            {
                range = tag.Type == nameof(KAnimTreeNodeKind.Element)
                    ? TryGetElementRange(anchor, item, anchorTag, tag)
                    : TryGetFrameRange(anchor, item, anchorTag, tag);
            }

            if (range is { Count: > 0 })
            {
                ClearMultiSelectionVisuals();
                foreach (TreeViewItem rangeItem in range)
                {
                    multiSelectedTreeItems.Add(rangeItem);
                    SetMultiSelectionVisual(rangeItem, true);
                }

                suppressSelectionChanged = true;
                try
                {
                    item.IsSelected = true;
                }
                finally
                {
                    suppressSelectionChanged = false;
                }

                HandleSelectedItemChanged(toggleElement: false, selectedRange: range);
                return true;
            }

            // A range can only span compatible siblings in the same tree group.
            ClearMultiSelectionVisuals();
            selectionAnchor = item;
            return SelectPointerItem(item);
        }

        if (modifiers.HasFlag(ModifierKeys.Control) is false)
        {
            ClearMultiSelectionVisuals();
            selectionAnchor = item;
            return SelectPointerItem(item);
        }

        if (multiSelectedTreeItems.Count == 0 &&
            treeView.SelectedItem is TreeViewItem current &&
            current.Tag is TreeNodeTag currentTag &&
            IsRangeSelectable(currentTag))
        {
            multiSelectedTreeItems.Add(current);
            SetMultiSelectionVisual(current, true);
        }

        bool isSelected = multiSelectedTreeItems.Remove(item);
        if (!isSelected)
        {
            multiSelectedTreeItems.Add(item);
        }

        SetMultiSelectionVisual(item, !isSelected);
        suppressSelectionChanged = true;
        try
        {
            item.IsSelected = true;
        }
        finally
        {
            suppressSelectionChanged = false;
        }

        HandleSelectedItemChanged(toggleElement: true);
        return true;
    }

    public void HandleSelectedItemChanged()
        => HandleSelectedItemChanged(toggleElement: false, selectedRange: null);

    private void HandleSelectedItemChanged(bool toggleElement, IReadOnlyList<TreeViewItem>? selectedRange = null)
    {
        if (suppressSelectionChanged)
        {
            return;
        }

        if (treeView.SelectedItem is not TreeViewItem selectedItem || getData() is not { } data)
        {
            return;
        }

        if (!toggleElement && selectedRange is null)
        {
            ClearMultiSelectionVisuals();
            selectionAnchor = selectedItem.Tag is TreeNodeTag selectedTag && IsRangeSelectable(selectedTag)
                ? selectedItem
                : null;
        }

        if (selectedItem.Tag is TreeNodeTag nodeTag)
        {
            SyncAnimationSelectionFromTree(nodeTag, toggleElement, selectedRange);
        }

        var selectedObject = GetTreeItemValue(selectedItem);
        var frames = new List<Rectangle>();
        var pivots = new List<PointF>();
        bool showTextureView = true;

        switch (selectedObject)
        {
            case KBuild:
            case KAnim:
                break;
            case KAnimBank:
                showTextureView = false;
                break;
            case KSymbol symbol when data.Texture is not null:
                foreach (var frame in symbol.Frames)
                {
                    frames.Add(frame.GetTextureRectangle(data.Texture.PixelWidth, data.Texture.PixelHeight));
                    pivots.Add(frame.GetPivotPoint(data.Texture.PixelWidth, data.Texture.PixelHeight));
                }
                break;
            case KFrame frame when data.Texture is not null:
                frames.Add(frame.GetTextureRectangle(data.Texture.PixelWidth, data.Texture.PixelHeight));
                pivots.Add(frame.GetPivotPoint(data.Texture.PixelWidth, data.Texture.PixelHeight));
                break;
            case KAnimFrame animFrame when data.Texture is not null && data.Build is not null:
                showTextureView = false;
                AddAnimationFrameRegions(animFrame, data, frames, pivots);
                break;
            case KAnimElement element when data.Texture is not null && data.Build is not null:
                showTextureView = false;
                var resolved = KAnimBuildResolver.ResolveFrame(data.Build, element);
                if (resolved is not null)
                {
                    frames.Add(resolved.GetTextureRectangle(data.Texture.PixelWidth, data.Texture.PixelHeight));
                    pivots.Add(resolved.GetPivotPoint(data.Texture.PixelWidth, data.Texture.PixelHeight));
                }
                break;
        }

        if (data.Texture is not null && showTextureView)
        {
            // A texture/symbol selection must stay in texture inspection mode.
            // Stop the active animation timer first; otherwise its next tick
            // renders an animation frame over the texture view again.
            stopPlayback();
            updateTexture(data.Texture, frames.ToArray(), pivots.ToArray());
        }

        updateParameters(selectedObject);
    }

    public void HandleBankExpanded(object sender)
    {
        if (sender is not TreeViewItem bankNode ||
            bankNode.Tag is not TreeNodeTag { Value: KAnimBank bank })
        {
            return;
        }

        bankNode.Expanded -= BankNode_Expanded;
        bankNode.Items.Clear();
        var data = getData();
        if (data?.Build is null && searchText.Length > 0)
        {
            return;
        }

        foreach (var child in modelBuilder.BuildExpandedBank(bank, data?.Build, searchText))
        {
            bankNode.Items.Add(CreateTreeNode(child));
        }
    }

    private void SyncAnimationSelectionFromTree(
        TreeNodeTag nodeTag,
        bool toggleElement,
        IReadOnlyList<TreeViewItem>? selectedRange = null)
    {
        if (nodeTag.Bank is null)
        {
            return;
        }

        if (!ReferenceEquals(getCurrentBank(), nodeTag.Bank))
        {
            selectBank(nodeTag.Bank);
            if (nodeTag.FrameIndex < 0 && Properties.Default.PreviewAutoPlayAnimation)
            {
                startPlayback();
            }
        }

        if (nodeTag.FrameIndex >= 0)
        {
            if (selectedRange is { Count: > 0 })
            {
                if (nodeTag.ElementIndex >= 0)
                {
                    SelectAnimationRange(nodeTag.FrameIndex, selectedRange);
                }
                else
                {
                    // A range of animation-frame nodes is represented by the
                    // tree visuals; the clicked frame remains the active
                    // render frame and does not imply element selection.
                    selectFrameAndElement(nodeTag.FrameIndex, -1, false);
                }
            }
            else
            {
                selectFrameAndElement(nodeTag.FrameIndex, nodeTag.ElementIndex, toggleElement);
            }

            stopPlayback();
            renderCurrentFrame();
        }
    }

    private void SelectAnimationRange(int frameIndex, IReadOnlyList<TreeViewItem> range)
    {
        bool selectedFirst = false;
        foreach (TreeViewItem item in range)
        {
            if (item.Tag is not TreeNodeTag { ElementIndex: >= 0 } tag)
            {
                continue;
            }

            selectFrameAndElement(
                frameIndex,
                tag.ElementIndex,
                selectedFirst);
            selectedFirst = true;
        }
    }

    private void AddAnimationFrameRegions(
        KAnimFrame animationFrame,
        KAnimPackage data,
        List<Rectangle> frames,
        List<PointF> pivots)
    {
        foreach (var element in animationFrame.Elements)
        {
            var frame = KAnimBuildResolver.ResolveFrame(data.Build!, element);
            if (frame is not null)
            {
                frames.Add(frame.GetTextureRectangle(data.Texture!.PixelWidth, data.Texture.PixelHeight));
                pivots.Add(frame.GetPivotPoint(data.Texture.PixelWidth, data.Texture.PixelHeight));
            }
        }
    }

    private TreeViewItem CreateTreeNode(KAnimTreeNode node)
    {
        var treeItem = CreateTreeItem(
            node.Title,
            new TreeNodeTag(node.Value, node.Kind.ToString(), node.Bank, node.FrameIndex, node.ElementIndex),
            GetTreeIcon(node.Kind));

        if (node.IsDeferred)
        {
            treeItem.Items.Add(new TreeViewItem { Header = "展开加载帧..." });
            treeItem.Expanded += BankNode_Expanded;
            treeItem.IsExpanded = searchText.Length > 0;
        }
        else
        {
            foreach (var child in node.Children)
            {
                treeItem.Items.Add(CreateTreeNode(child));
            }
        }

        return treeItem;
    }

    private static TreeViewItem? FindTreeItem(
        ItemsControl parent,
        Func<TreeNodeTag, bool> predicate)
    {
        foreach (object child in parent.Items)
        {
            if (child is not TreeViewItem item)
            {
                continue;
            }

            if (item.Tag is TreeNodeTag tag && predicate(tag))
            {
                return item;
            }

            TreeViewItem? descendant = FindTreeItem(item, predicate);
            if (descendant is not null)
            {
                return descendant;
            }
        }

        return null;
    }

    private List<TreeViewItem>? TryGetElementRange(
        TreeViewItem anchor,
        TreeViewItem target,
        TreeNodeTag anchorTag,
        TreeNodeTag targetTag)
    {
        if (!ReferenceEquals(anchorTag.Bank, targetTag.Bank) ||
            anchorTag.FrameIndex != targetTag.FrameIndex)
        {
            return null;
        }

        var elements = new List<TreeViewItem>();
        CollectTreeItems(
            treeView,
            item => item.Tag is TreeNodeTag tag &&
                ReferenceEquals(tag.Bank, anchorTag.Bank) &&
                tag.FrameIndex == anchorTag.FrameIndex &&
                tag.ElementIndex >= 0,
            elements);

        elements.Sort((left, right) =>
        {
            int leftIndex = ((TreeNodeTag)left.Tag!).ElementIndex;
            int rightIndex = ((TreeNodeTag)right.Tag!).ElementIndex;
            return leftIndex.CompareTo(rightIndex);
        });

        int anchorIndex = elements.IndexOf(anchor);
        int targetIndex = elements.IndexOf(target);
        if (anchorIndex < 0 || targetIndex < 0)
        {
            return null;
        }

        int start = Math.Min(anchorIndex, targetIndex);
        int count = Math.Abs(anchorIndex - targetIndex) + 1;
        return elements.GetRange(start, count);
    }

    private static List<TreeViewItem>? TryGetFrameRange(
        TreeViewItem anchor,
        TreeViewItem target,
        TreeNodeTag anchorTag,
        TreeNodeTag targetTag)
    {
        if (anchorTag.Type != targetTag.Type ||
            (anchorTag.Type == nameof(KAnimTreeNodeKind.AnimFrame) &&
                !ReferenceEquals(anchorTag.Bank, targetTag.Bank)))
        {
            return null;
        }

        ItemsControl? anchorParent = ItemsControl.ItemsControlFromItemContainer(anchor);
        ItemsControl? targetParent = ItemsControl.ItemsControlFromItemContainer(target);
        if (anchorParent is null || !ReferenceEquals(anchorParent, targetParent))
        {
            return null;
        }

        var frames = new List<TreeViewItem>();
        foreach (object child in anchorParent.Items)
        {
            if (child is TreeViewItem item &&
                item.Tag is TreeNodeTag tag &&
                tag.Type == anchorTag.Type)
            {
                frames.Add(item);
            }
        }

        int anchorIndex = frames.IndexOf(anchor);
        int targetIndex = frames.IndexOf(target);
        if (anchorIndex < 0 || targetIndex < 0)
        {
            return null;
        }

        int start = Math.Min(anchorIndex, targetIndex);
        int count = Math.Abs(anchorIndex - targetIndex) + 1;
        return frames.GetRange(start, count);
    }

    private static bool IsRangeSelectable(TreeNodeTag tag) =>
        tag.Type is nameof(KAnimTreeNodeKind.Frame) or
            nameof(KAnimTreeNodeKind.AnimFrame) or
            nameof(KAnimTreeNodeKind.Element);

    private static void CollectTreeItems(
        ItemsControl parent,
        Func<TreeViewItem, bool> predicate,
        List<TreeViewItem> result)
    {
        foreach (object child in parent.Items)
        {
            if (child is not TreeViewItem item)
            {
                continue;
            }

            if (predicate(item))
            {
                result.Add(item);
            }

            CollectTreeItems(item, predicate, result);
        }
    }

    private bool SelectTreeItem(TreeViewItem item)
    {
        ClearMultiSelectionVisuals();
        selectionAnchor = item.Tag is TreeNodeTag tag && IsRangeSelectable(tag) ? item : null;
        ItemsControl? parent = ItemsControl.ItemsControlFromItemContainer(item);
        while (parent is TreeViewItem parentItem)
        {
            parentItem.IsExpanded = true;
            parent = ItemsControl.ItemsControlFromItemContainer(parentItem);
        }

        item.IsSelected = true;
        item.BringIntoView();
        return true;
    }

    private bool SelectPointerItem(TreeViewItem item)
    {
        suppressSelectionChanged = true;
        try
        {
            item.IsSelected = true;
        }
        finally
        {
            suppressSelectionChanged = false;
        }

        HandleSelectedItemChanged(toggleElement: false);
        return true;
    }

    private void ClearMultiSelectionVisuals()
    {
        foreach (TreeViewItem item in multiSelectedTreeItems)
        {
            SetMultiSelectionVisual(item, false);
        }

        multiSelectedTreeItems.Clear();
    }

    private static void SetMultiSelectionVisual(TreeViewItem item, bool isSelected)
    {
        if (isSelected)
        {
            item.SetResourceReference(Control.BackgroundProperty, "SelectedBrush");
        }
        else
        {
            item.ClearValue(Control.BackgroundProperty);
        }
    }

    private static PackIconKind GetTreeIcon(KAnimTreeNodeKind kind) => kind switch
    {
        KAnimTreeNodeKind.Build => PackIconKind.ImageMultipleOutline,
        KAnimTreeNodeKind.Symbol => PackIconKind.ShapeOutline,
        KAnimTreeNodeKind.Frame => PackIconKind.CropFree,
        KAnimTreeNodeKind.Anim => PackIconKind.AnimationPlayOutline,
        KAnimTreeNodeKind.Bank => PackIconKind.MovieOpenPlayOutline,
        KAnimTreeNodeKind.AnimFrame => PackIconKind.LayersOutline,
        KAnimTreeNodeKind.Element => PackIconKind.VectorSquare,
        _ => PackIconKind.FileOutline
    };

    private static object GetTreeItemValue(TreeViewItem item) =>
        item.Tag is TreeNodeTag nodeTag ? nodeTag.Value : item.Tag!;

    private static TreeViewItem CreateTreeItem(string title, TreeNodeTag tag, PackIconKind icon)
    {
        var text = new TextBlock
        {
            Text = title,
            TextTrimming = System.Windows.TextTrimming.CharacterEllipsis,
            VerticalAlignment = System.Windows.VerticalAlignment.Center
        };
        var header = new DockPanel { LastChildFill = true };
        header.Children.Add(new PackIcon
        {
            Kind = icon,
            Width = 16,
            Height = 16,
            Margin = new System.Windows.Thickness(0, 0, 6, 0),
            VerticalAlignment = System.Windows.VerticalAlignment.Center
        });
        header.Children.Add(text);
        return new TreeViewItem { Header = header, Tag = tag };
    }

    private void BankNode_Expanded(object sender, System.Windows.RoutedEventArgs e) => HandleBankExpanded(sender);

    private sealed record TreeNodeTag(
        object Value,
        string Type,
        KAnimBank? Bank = null,
        int FrameIndex = -1,
        int ElementIndex = -1);
}
