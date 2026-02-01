using ChemCalculationAndManagementApp.ViewModels;

namespace ChemCalculationAndManagementApp;

public partial class AnalysisSelectionPage : ContentPage
{
    public AnalysisSelectionPage(AnalysisSelectionViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();

        // Safely cast the BindingContext and call the load method
        if (BindingContext is AnalysisSelectionViewModel viewModel)
        {
            viewModel.LoadWorkshops();
        }
    }
}