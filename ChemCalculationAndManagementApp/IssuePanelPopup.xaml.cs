using ChemCalculationAndManagementApp.Data;
using ChemCalculationAndManagementApp.Models;
using ChemCalculationAndManagementApp.ViewModels;
using CommunityToolkit.Maui.Views;

namespace ChemCalculationAndManagementApp;

public partial class IssuePanelPopup : Popup
{
    private readonly PersonalOrganizerViewModel _viewModel;
    private readonly PersonalOrganizerRecord _project;
    private readonly PlanNodeRepository _planNodeRepository;

    public IssuePanelPopup(PersonalOrganizerViewModel viewModel, PersonalOrganizerRecord project, bool focusSearch, PlanNodeRepository planNodeRepository)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _project = project;
        _planNodeRepository = planNodeRepository;
        BindingContext = _viewModel;
        HeaderLabel.Text = $"Issues - {project.Title}";

        _viewModel.SelectedProject = project;
        _ = _viewModel.LoadIssuesCommand.ExecuteAsync(null);

        if (focusSearch)
        {
            SearchEntry.Loaded += (_, _) => SearchEntry.Focus();
        }
    }

    private async void OnAddIssueClicked(object? sender, EventArgs e)
    {
        IssueRecord issue;
        try
        {
            issue = _viewModel.CreateNewIssue();
        }
        catch (Exception ex)
        {
            _viewModel.StatusText = ex.Message;
            return;
        }

        await CloseAsync(issue);
    }

    private async void OnEditIssueClicked(object? sender, EventArgs e)
    {
        if (sender is not Button button || button.CommandParameter is not IssueRecord issue)
        {
            return;
        }

        _viewModel.SelectedIssue = issue;
        await CloseAsync(issue);
    }

    private async void OnPlanIssueClicked(object? sender, EventArgs e)
    {
        if (sender is not Button button || button.CommandParameter is not IssueRecord issue)
        {
            return;
        }

        var planViewModel = new PlanViewModel(_planNodeRepository, issue);
        var planPopup = new PlanPopup(planViewModel);
        await Application.Current?.Windows[0]?.Page?.ShowPopupAsync(planPopup);
    }

    private async void OnCloseClicked(object? sender, EventArgs e)
    {
        await CloseAsync(null);
    }
}
