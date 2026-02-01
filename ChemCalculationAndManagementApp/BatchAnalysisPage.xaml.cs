// BatchAnalysisPage.xaml.cs
using ChemCalculationAndManagementApp.ViewModels;

namespace ChemCalculationAndManagementApp
{
    public partial class BatchAnalysisPage : ContentPage
    {
        public BatchAnalysisPage(BatchAnalysisViewModel viewModel)
        {
            InitializeComponent();
            BindingContext = viewModel;
        }
    }
}