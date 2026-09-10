using ChemCalculationAndManagementApp.Data;
using ChemCalculationAndManagementApp.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;

namespace ChemCalculationAndManagementApp.ViewModels;

public partial class PlanViewModel : ObservableObject
{
    private readonly PlanNodeRepository _repository;
    private readonly IssueRecord _issue;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotBusy))]
    private bool isBusy;

    [ObservableProperty]
    private string statusText = string.Empty;

    public bool IsNotBusy => !IsBusy;

    public IssueRecord Issue => _issue;

    public ObservableCollection<PlanNodeRecord> RootNodes { get; } = [];

    public PlanViewModel(PlanNodeRepository repository, IssueRecord issue)
    {
        _repository = repository;
        _issue = issue;
    }

    [RelayCommand]
    private async Task LoadAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var nodes = await _repository.GetByIssueAsync(_issue.StableId);

            RootNodes.Clear();
            var lookup = nodes.ToLookup(n => n.ParentStableId ?? string.Empty);
            var roots = lookup[string.Empty].OrderBy(n => n.SortOrder).ToList();

            foreach (var root in roots)
            {
                BuildTree(root, lookup);
                RootNodes.Add(root);
            }

            if (RootNodes.Count == 0)
            {
                var core = new PlanNodeRecord
                {
                    IssueStableId = _issue.StableId,
                    ParentStableId = string.Empty,
                    Text = _issue.Title,
                    SortOrder = 0
                };
                await _repository.SaveAsync(core);
                RootNodes.Add(core);
            }

            StatusText = $"Loaded {nodes.Count} node(s).";
        }
        catch (Exception ex)
        {
            StatusText = $"Load failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static void BuildTree(PlanNodeRecord node, ILookup<string, PlanNodeRecord> lookup)
    {
        node.Children.Clear();
        var children = lookup[node.StableId].OrderBy(n => n.SortOrder).ToList();
        foreach (var child in children)
        {
            BuildTree(child, lookup);
            node.Children.Add(child);
        }
    }

    [RelayCommand]
    private async Task AddChildAsync(PlanNodeRecord? parent)
    {
        if (parent == null)
        {
            return;
        }

        var child = new PlanNodeRecord
        {
            IssueStableId = _issue.StableId,
            ParentStableId = parent.StableId,
            Text = "New step",
            SortOrder = parent.Children.Count
        };

        await _repository.SaveAsync(child);
        parent.Children.Add(child);
        parent.IsCollapsed = false;
        StatusText = $"Added child to '{Truncate(parent.Text)}'.";
    }

    [RelayCommand]
    private async Task DeleteNodeAsync(PlanNodeRecord? node)
    {
        if (node == null || node.IsRoot)
        {
            return;
        }

        await _repository.DeleteSubtreeAsync(node.StableId, _issue.StableId);

        var parent = FindParent(RootNodes, node.StableId);
        if (parent != null)
        {
            parent.Children.Remove(node);
        }

        StatusText = $"Deleted '{Truncate(node.Text)}'.";
    }

    [RelayCommand]
    private async Task SaveNodeAsync(PlanNodeRecord? node)
    {
        if (node == null)
        {
            return;
        }

        await _repository.SaveAsync(node);
        StatusText = $"Saved '{Truncate(node.Text)}'.";
    }

    [RelayCommand]
    private async Task ToggleCollapseAsync(PlanNodeRecord? node)
    {
        if (node == null)
        {
            return;
        }

        node.IsCollapsed = !node.IsCollapsed;
        await _repository.SaveAsync(node);
        OnPropertyChanged(nameof(RootNodes));
    }

    [RelayCommand]
    private void MoveUp(PlanNodeRecord? node)
    {
        if (node == null)
        {
            return;
        }

        var siblings = GetSiblings(node);
        if (siblings == null)
        {
            return;
        }

        var index = siblings.IndexOf(node);
        if (index <= 0)
        {
            return;
        }

        siblings.RemoveAt(index);
        siblings.Insert(index - 1, node);
        ReorderSiblings(siblings);
    }

    [RelayCommand]
    private void MoveDown(PlanNodeRecord? node)
    {
        if (node == null)
        {
            return;
        }

        var siblings = GetSiblings(node);
        if (siblings == null)
        {
            return;
        }

        var index = siblings.IndexOf(node);
        if (index < 0 || index >= siblings.Count - 1)
        {
            return;
        }

        siblings.RemoveAt(index);
        siblings.Insert(index + 1, node);
        ReorderSiblings(siblings);
    }

    [RelayCommand]
    private async Task SaveAllAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var all = FlattenAll(RootNodes).ToList();
            await _repository.SaveManyAsync(all);
            StatusText = $"Saved {all.Count} node(s).";
        }
        catch (Exception ex)
        {
            StatusText = $"Save failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private ObservableCollection<PlanNodeRecord>? GetSiblings(PlanNodeRecord node)
    {
        if (node.IsRoot)
        {
            return RootNodes;
        }

        var parent = FindParent(RootNodes, node.StableId);
        return parent?.Children;
    }

    private static void ReorderSiblings(IList<PlanNodeRecord> siblings)
    {
        for (var i = 0; i < siblings.Count; i++)
        {
            siblings[i].SortOrder = i;
        }
    }

    private static PlanNodeRecord? FindParent(IEnumerable<PlanNodeRecord> nodes, string childStableId)
    {
        foreach (var node in nodes)
        {
            foreach (var child in node.Children)
            {
                if (child.StableId == childStableId)
                {
                    return node;
                }

                var found = FindParent(node.Children, childStableId);
                if (found != null)
                {
                    return found;
                }
            }
        }
        return null;
    }

    private static IEnumerable<PlanNodeRecord> FlattenAll(IEnumerable<PlanNodeRecord> nodes)
    {
        foreach (var node in nodes)
        {
            yield return node;
            foreach (var child in FlattenAll(node.Children))
            {
                yield return child;
            }
        }
    }

    private static string Truncate(string text, int max = 40)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }
        return text.Length <= max ? text : text[..max] + "...";
    }
}
