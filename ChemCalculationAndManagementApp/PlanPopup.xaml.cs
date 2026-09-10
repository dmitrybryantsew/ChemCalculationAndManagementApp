using ChemCalculationAndManagementApp.Controls;
using ChemCalculationAndManagementApp.Models;
using ChemCalculationAndManagementApp.ViewModels;
using CommunityToolkit.Maui.Views;
using Microsoft.Maui.Layouts;

namespace ChemCalculationAndManagementApp;

public partial class PlanPopup : Popup
{
    private const double NodeWidth = 220;
    private const double NodeMinHeight = 90;
    private const double RowGap = 60;
    private const double ColGap = 30;
    private const double CanvasMargin = 20;

    private readonly PlanViewModel _viewModel;
    private PlanConnectorLayer _connectorLayer = null!;
    private bool _isFirstRender = true;
    private double _contentWidth;
    private double _contentHeight;
    private readonly Dictionary<PlanNodeRecord, Rect> _positions = [];
    private readonly Dictionary<PlanNodeRecord, PlanNodeView> _nodeViews = [];

    public PlanPopup(PlanViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;
        HeaderLabel.Text = $"Plan - {_viewModel.Issue.Title}";

        Viewport.SizeChanged += OnViewportSizeChanged;

        _ = LoadAndRenderAsync();
    }

    private void OnViewportSizeChanged(object? sender, EventArgs e)
    {
        if (_isFirstRender && Viewport.Width > 0 && Viewport.Height > 0 && _contentWidth > 0 && _contentHeight > 0)
        {
            _isFirstRender = false;
            Viewport.FitToContent(_contentWidth, _contentHeight);
        }
    }

    private async Task LoadAndRenderAsync()
    {
        await _viewModel.LoadCommand.ExecuteAsync(null);
        LayoutTree();
    }

    private void LayoutTree()
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            Viewport.Content.Children.Clear();
            _positions.Clear();
            _nodeViews.Clear();

            _connectorLayer = new PlanConnectorLayer
            {
                InputTransparent = true
            };
            AbsoluteLayout.SetLayoutFlags(_connectorLayer, AbsoluteLayoutFlags.None);
            Viewport.Content.Children.Add(_connectorLayer);

            var allVisible = new List<PlanNodeRecord>();

            var rootX = 0.0;
            foreach (var root in _viewModel.RootNodes)
            {
                rootX += LayoutSubtree(root, rootX, 0, _positions, allVisible);
                rootX += ColGap;
            }

            var maxX = _positions.Values.Count > 0 ? _positions.Values.Max(r => r.Right) : 0;
            var maxY = _positions.Values.Count > 0 ? _positions.Values.Max(r => r.Bottom) : 0;
            _contentWidth = maxX + CanvasMargin;
            _contentHeight = maxY + CanvasMargin;

            Viewport.SetContentSize(_contentWidth, _contentHeight);

            AbsoluteLayout.SetLayoutBounds(_connectorLayer, new Rect(0, 0, _contentWidth, _contentHeight));

            foreach (var kvp in _positions)
            {
                CreateNodeView(kvp.Key, kvp.Value);
            }

            UpdateConnectors(allVisible);

            if (_isFirstRender && Viewport.Width > 0 && Viewport.Height > 0)
            {
                _isFirstRender = false;
                Viewport.FitToContent(_contentWidth, _contentHeight);
            }
        });
    }

    private void UpdateConnectors(List<PlanNodeRecord> allVisible)
    {
        var connectors = new List<ConnectorInfo>();
        foreach (var node in allVisible)
        {
            if (node.IsRoot || !_positions.TryGetValue(node, out var childRect))
            {
                continue;
            }

            var parent = FindParentByStableId(_viewModel.RootNodes, node.ParentStableId);
            if (parent == null || !_positions.TryGetValue(parent, out var parentRect))
            {
                continue;
            }

            connectors.Add(new ConnectorInfo
            {
                From = new Point(parentRect.X + parentRect.Width / 2, parentRect.Bottom),
                To = new Point(childRect.X + childRect.Width / 2, childRect.Top)
            });
        }

        _connectorLayer.UpdateConnectors(connectors);
    }

    private void EnsureCanvasFits(Rect bounds)
    {
        var requiredW = bounds.Right + CanvasMargin;
        var requiredH = bounds.Bottom + CanvasMargin;

        if (requiredW <= _contentWidth && requiredH <= _contentHeight)
        {
            return;
        }

        _contentWidth = Math.Max(_contentWidth, requiredW);
        _contentHeight = Math.Max(_contentHeight, requiredH);
        Viewport.SetContentSize(_contentWidth, _contentHeight);
        AbsoluteLayout.SetLayoutBounds(_connectorLayer, new Rect(0, 0, _contentWidth, _contentHeight));
    }

    private double LayoutSubtree(PlanNodeRecord node, double x, double y, Dictionary<PlanNodeRecord, Rect> positions, List<PlanNodeRecord> allVisible)
    {
        allVisible.Add(node);

        var height = EstimateNodeHeight(node);
        var width = NodeWidth;

        var visibleChildren = node.IsCollapsed
            ? new List<PlanNodeRecord>()
            : node.Children.ToList();

        var childrenWidths = new List<double>();
        double subtreeWidth;
        if (visibleChildren.Count == 0)
        {
            subtreeWidth = width;
        }
        else
        {
            foreach (var child in visibleChildren)
            {
                childrenWidths.Add(MeasureSubtreeWidth(child));
            }
            var totalChildrenWidth = childrenWidths.Sum() + ColGap * (visibleChildren.Count - 1);
            subtreeWidth = Math.Max(width, totalChildrenWidth);
        }

        var nodeX = x + (subtreeWidth - width) / 2.0;
        if (node.ManualX.HasValue)
        {
            nodeX = node.ManualX.Value;
        }
        var nodeY = node.ManualY.HasValue ? node.ManualY.Value : y;
        positions[node] = new Rect(nodeX, nodeY, width, height);

        if (visibleChildren.Count > 0 && (!node.ManualX.HasValue || !node.ManualY.HasValue))
        {
            var childY = nodeY + height + RowGap;
            var totalChildrenWidth = childrenWidths.Sum() + ColGap * (visibleChildren.Count - 1);
            var childX = x;
            if (subtreeWidth > totalChildrenWidth)
            {
                childX = x + (subtreeWidth - totalChildrenWidth) / 2.0;
            }

            for (var i = 0; i < visibleChildren.Count; i++)
            {
                var child = visibleChildren[i];
                var childW = childrenWidths[i];
                LayoutSubtree(child, childX, childY, positions, allVisible);
                childX += childW + ColGap;
            }
        }
        else if (visibleChildren.Count > 0)
        {
            foreach (var child in visibleChildren)
            {
                LayoutSubtree(child, 0, 0, positions, allVisible);
            }
        }

        return subtreeWidth;
    }

    private double MeasureSubtreeWidth(PlanNodeRecord node)
    {
        var visibleChildren = node.IsCollapsed
            ? new List<PlanNodeRecord>()
            : node.Children.ToList();

        if (visibleChildren.Count == 0)
        {
            return NodeWidth;
        }

        var childrenWidth = 0.0;
        for (var i = 0; i < visibleChildren.Count; i++)
        {
            childrenWidth += MeasureSubtreeWidth(visibleChildren[i]);
            if (i < visibleChildren.Count - 1)
            {
                childrenWidth += ColGap;
            }
        }

        return Math.Max(NodeWidth, childrenWidth);
    }

    private static double EstimateNodeHeight(PlanNodeRecord node)
    {
        var baseHeight = NodeMinHeight;
        if (string.IsNullOrEmpty(node.Text))
        {
            return baseHeight;
        }

        var lines = (int)Math.Ceiling((double)node.Text.Length / 24);
        lines = Math.Max(1, lines);
        return baseHeight + 18 * (lines - 1) + (node.IsRoot ? 30 : 0);
    }

    private void CreateNodeView(PlanNodeRecord node, Rect bounds)
    {
        var nodeView = new PlanNodeView { BindingContext = node };
        nodeView.AddChildRequested += (_, n) => OnAddChild(n);
        nodeView.DeleteRequested += (_, n) => OnDeleteNode(n);
        nodeView.MoveUpRequested += (_, n) => OnMoveUp(n);
        nodeView.MoveDownRequested += (_, n) => OnMoveDown(n);
        nodeView.CollapseRequested += (_, n) => OnCollapse(n);
        nodeView.ExpandRequested += (_, n) => OnExpand(n);
        nodeView.DragStarted += (_, n) => OnNodeDragStarted(n);
        nodeView.DragMoved += (_, n, dx, dy) => OnNodeDragMoved(n, dx, dy);
        nodeView.DragCompleted += (_, n) => OnNodeDragCompleted(n);

        nodeView.WidthRequest = bounds.Width;
        nodeView.HeightRequest = bounds.Height;

        AbsoluteLayout.SetLayoutFlags(nodeView, AbsoluteLayoutFlags.None);
        AbsoluteLayout.SetLayoutBounds(nodeView, bounds);
        Viewport.Content.Children.Add(nodeView);
        _nodeViews[node] = nodeView;
    }

    private static PlanNodeRecord? FindParentByStableId(IEnumerable<PlanNodeRecord> nodes, string parentStableId)
    {
        foreach (var node in nodes)
        {
            if (node.StableId == parentStableId)
            {
                return node;
            }

            var found = FindParentByStableId(node.Children, parentStableId);
            if (found != null)
            {
                return found;
            }
        }
        return null;
    }

    private async void OnAddChild(PlanNodeRecord node)
    {
        await _viewModel.AddChildCommand.ExecuteAsync(node);
        LayoutTree();
    }

    private async void OnDeleteNode(PlanNodeRecord node)
    {
        await _viewModel.DeleteNodeCommand.ExecuteAsync(node);
        LayoutTree();
    }

    private void OnMoveUp(PlanNodeRecord node)
    {
        _viewModel.MoveUpCommand.Execute(node);
        LayoutTree();
    }

    private void OnMoveDown(PlanNodeRecord node)
    {
        _viewModel.MoveDownCommand.Execute(node);
        LayoutTree();
    }

    private async void OnCollapse(PlanNodeRecord node)
    {
        await _viewModel.ToggleCollapseCommand.ExecuteAsync(node);
        LayoutTree();
    }

    private async void OnExpand(PlanNodeRecord node)
    {
        await _viewModel.ToggleCollapseCommand.ExecuteAsync(node);
        LayoutTree();
    }

    private void OnNodeDragStarted(PlanNodeRecord node)
    {
    }

    private void OnNodeDragMoved(PlanNodeRecord node, double dx, double dy)
    {
        if (!_positions.TryGetValue(node, out var rect) || !_nodeViews.TryGetValue(node, out var view))
        {
            return;
        }

        var scaledDx = dx / Viewport.Zoom;
        var scaledDy = dy / Viewport.Zoom;
        var newRect = new Rect(rect.X + scaledDx, rect.Y + scaledDy, rect.Width, rect.Height);
        _positions[node] = newRect;
        AbsoluteLayout.SetLayoutBounds(view, newRect);
        EnsureCanvasFits(newRect);

        var allVisible = new List<PlanNodeRecord>();
        CollectVisible(_viewModel.RootNodes, allVisible);
        UpdateConnectors(allVisible);
    }

    private async void OnNodeDragCompleted(PlanNodeRecord node)
    {
        if (_positions.TryGetValue(node, out var rect))
        {
            node.ManualX = rect.X;
            node.ManualY = rect.Y;
            await _viewModel.SaveNodeCommand.ExecuteAsync(node);
        }
    }

    private static void CollectVisible(IEnumerable<PlanNodeRecord> nodes, List<PlanNodeRecord> result)
    {
        foreach (var node in nodes)
        {
            result.Add(node);
            if (!node.IsCollapsed)
            {
                CollectVisible(node.Children, result);
            }
        }
    }

    private async void OnSaveAllClicked(object? sender, EventArgs e)
    {
        await _viewModel.SaveAllCommand.ExecuteAsync(null);
    }

    private void OnZoomInClicked(object? sender, EventArgs e)
    {
        var center = new Point(Viewport.Width / 2, Viewport.Height / 2);
        Viewport.ZoomAt(center, 1.2);
    }

    private void OnZoomOutClicked(object? sender, EventArgs e)
    {
        var center = new Point(Viewport.Width / 2, Viewport.Height / 2);
        Viewport.ZoomAt(center, 1.0 / 1.2);
    }

    private void OnFitClicked(object? sender, EventArgs e)
    {
        Viewport.FitToContent(_contentWidth, _contentHeight);
    }

    private void OnResetViewClicked(object? sender, EventArgs e)
    {
        Viewport.ResetView();
    }

    private async void OnCloseClicked(object? sender, EventArgs e)
    {
        await _viewModel.SaveAllCommand.ExecuteAsync(null);
        await CloseAsync(null);
    }
}
