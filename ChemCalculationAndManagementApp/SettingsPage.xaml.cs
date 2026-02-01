using ChemCalculationAndManagementApp.ViewModels;

namespace ChemCalculationAndManagementApp
{
    public partial class SettingsPage : ContentPage
    {
        public SettingsPage(SettingsViewModel viewModel)
        {
            InitializeComponent();
            BindingContext = viewModel;
        }
    }
}
