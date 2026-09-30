using ChemCalculationAndManagementApp.ViewModels;

namespace ChemCalculationAndManagementApp
{
    public partial class SettingsPage : ContentPage
    {
        private readonly SettingsViewModel _viewModel;

        public SettingsPage(SettingsViewModel viewModel)
        {
            InitializeComponent();
            _viewModel = viewModel;
            BindingContext = _viewModel;
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();
            await _viewModel.InitializeAsync();
        }

        private async void OnManageModelsClicked(object? sender, EventArgs e)
        {
            await Shell.Current.GoToAsync(nameof(ModelManagerPage));
        }
    }
}
