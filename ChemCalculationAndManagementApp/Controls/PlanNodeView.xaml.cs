using ChemCalculationAndManagementApp.Models;
using ChemCalculationAndManagementApp.ViewModels;

namespace ChemCalculationAndManagementApp.Controls;

public delegate void DragMovedEventHandler(object? sender, PlanNodeRecord node, double dx, double dy);

public partial class PlanNodeView
{
    public event EventHandler<PlanNodeRecord>? AddChildRequested;
    public event EventHandler<PlanNodeRecord>? DeleteRequested;
    public event EventHandler<PlanNodeRecord>? MoveUpRequested;
    public event EventHandler<PlanNodeRecord>? MoveDownRequested;
    public event EventHandler<PlanNodeRecord>? CollapseRequested;
    public event EventHandler<PlanNodeRecord>? ExpandRequested;
    public event EventHandler<PlanNodeRecord>? DragStarted;
    public event DragMovedEventHandler? DragMoved;
    public event EventHandler<PlanNodeRecord>? DragCompleted;

    private double _dragLastX;
    private double _dragLastY;
    private bool _isDragging;

    public PlanNodeView()
    {
        InitializeComponent();

        var pan = new PanGestureRecognizer();
        pan.PanUpdated += OnGripPanUpdated;
        GripHandle.GestureRecognizers.Add(pan);
    }

    private void OnGripPanUpdated(object? sender, PanUpdatedEventArgs e)
    {
        if (BindingContext is not PlanNodeRecord node)
        {
            return;
        }

        switch (e.StatusType)
        {
            case GestureStatus.Started:
                _isDragging = true;
                _dragLastX = 0;
                _dragLastY = 0;
                DragStarted?.Invoke(this, node);
                break;
            case GestureStatus.Running:
                if (_isDragging)
                {
                    var dx = e.TotalX - _dragLastX;
                    var dy = e.TotalY - _dragLastY;
                    _dragLastX = e.TotalX;
                    _dragLastY = e.TotalY;
                    DragMoved?.Invoke(this, node, dx, dy);
                }
                break;
            case GestureStatus.Completed:
            case GestureStatus.Canceled:
                if (_isDragging)
                {
                    _isDragging = false;
                    DragCompleted?.Invoke(this, node);
                }
                break;
        }
    }

    private void OnAddChildClicked(object? sender, EventArgs e)
    {
        if (BindingContext is PlanNodeRecord node)
        {
            AddChildRequested?.Invoke(this, node);
        }
    }

    private void OnDeleteClicked(object? sender, EventArgs e)
    {
        if (BindingContext is PlanNodeRecord node)
        {
            DeleteRequested?.Invoke(this, node);
        }
    }

    private void OnMoveUpClicked(object? sender, EventArgs e)
    {
        if (BindingContext is PlanNodeRecord node)
        {
            MoveUpRequested?.Invoke(this, node);
        }
    }

    private void OnMoveDownClicked(object? sender, EventArgs e)
    {
        if (BindingContext is PlanNodeRecord node)
        {
            MoveDownRequested?.Invoke(this, node);
        }
    }

    private void OnCollapseClicked(object? sender, EventArgs e)
    {
        if (BindingContext is PlanNodeRecord node)
        {
            CollapseRequested?.Invoke(this, node);
        }
    }

    private void OnExpandClicked(object? sender, EventArgs e)
    {
        if (BindingContext is PlanNodeRecord node)
        {
            ExpandRequested?.Invoke(this, node);
        }
    }
}
