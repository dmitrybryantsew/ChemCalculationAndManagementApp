using ChemCalculationAndManagementApp.ViewModels;

namespace ChemCalculationAndManagementApp;

/// <summary>
/// The ASR comparison lab. Code-behind is intentionally empty — everything lives in the view
/// model so the harness can be exercised without a UI.
/// </summary>
public partial class AsrLabPage : ContentPage
{
    private readonly AsrLabViewModel _viewModel;

    public AsrLabPage(AsrLabViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = viewModel;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _ = _viewModel.RefreshCommand.ExecuteAsync(null);
    }
}
