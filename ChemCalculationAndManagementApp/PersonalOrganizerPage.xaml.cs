using ChemCalculationAndManagementApp.Data;
using ChemCalculationAndManagementApp.Models;
using ChemCalculationAndManagementApp.ViewModels;
using CommunityToolkit.Maui.Views;

namespace ChemCalculationAndManagementApp;

public partial class PersonalOrganizerPage : ContentPage
{
    private readonly PlanNodeRepository _planNodeRepository;

    public PersonalOrganizerPage(PersonalOrganizerViewModel viewModel, PlanNodeRepository planNodeRepository)
    {
        InitializeComponent();
        BindingContext = viewModel;
        _planNodeRepository = planNodeRepository;
    }

    private PersonalOrganizerViewModel ViewModel => (PersonalOrganizerViewModel)BindingContext;

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is PersonalOrganizerViewModel viewModel && viewModel.Records.Count == 0)
        {
            viewModel.LoadRecordsCommand.Execute(null);
        }
    }

    private async void OnEditRecordClicked(object? sender, EventArgs e)
    {
        if (sender is not Button button || button.CommandParameter is not PersonalOrganizerRecord record)
        {
            return;
        }

        ViewModel.SelectedRecord = record;
        var popup = new RecordEditorPopup(ViewModel, record);
        var result = await this.ShowPopupAsync(popup);
        await HandleRecordPopupResult(result);
    }

    private async void OnIssuesClicked(object? sender, EventArgs e)
    {
        await OpenIssuePanelAsync(sender, focusSearch: false);
    }

    private async void OnSearchIssuesClicked(object? sender, EventArgs e)
    {
        await OpenIssuePanelAsync(sender, focusSearch: true);
    }

    private async Task OpenIssuePanelAsync(object? sender, bool focusSearch)
    {
        if (sender is not Button button || button.CommandParameter is not PersonalOrganizerRecord record)
        {
            return;
        }

        var popup = new IssuePanelPopup(ViewModel, record, focusSearch, _planNodeRepository);
        var result = await this.ShowPopupAsync(popup);
        if (result is IssueRecord issue)
        {
            ViewModel.SelectedIssue = issue;
            var editPopup = new RecordEditorPopup(ViewModel, issue);
            var editResult = await this.ShowPopupAsync(editPopup);
            await HandleIssuePopupResult(editResult, issue);
        }
    }

    private async Task HandleRecordPopupResult(object? result)
    {
        if (result is not RecordEditorPopup.PopupResult popupResult)
        {
            return;
        }

        switch (popupResult)
        {
            case RecordEditorPopup.PopupResult.Saved:
                await ViewModel.SaveSelectedCommand.ExecuteAsync(null);
                break;
            case RecordEditorPopup.PopupResult.Deleted:
                await ViewModel.DeleteSelectedCommand.ExecuteAsync(null);
                break;
        }
    }

    private async Task HandleIssuePopupResult(object? result, IssueRecord issue)
    {
        if (result is not RecordEditorPopup.PopupResult popupResult)
        {
            return;
        }

        ViewModel.SelectedIssue = issue;
        switch (popupResult)
        {
            case RecordEditorPopup.PopupResult.Saved:
                await ViewModel.SaveIssueCommand.ExecuteAsync(null);
                break;
            case RecordEditorPopup.PopupResult.Deleted:
                await ViewModel.DeleteIssueCommand.ExecuteAsync(null);
                break;
        }
    }
}
