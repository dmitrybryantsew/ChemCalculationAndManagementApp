using ChemCalculationAndManagementApp.ViewModels;

namespace ChemCalculationAndManagementApp;

public partial class PersonalOrganizerPage : ContentPage
{
    public PersonalOrganizerPage(PersonalOrganizerViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (BindingContext is PersonalOrganizerViewModel viewModel && viewModel.Records.Count == 0)
        {
            viewModel.LoadRecordsCommand.Execute(null);
        }
    }
}
