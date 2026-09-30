using ChemCalculationAndManagementApp.Services.Llm;
using ChemCalculationAndManagementApp.ViewModels;

namespace ChemCalculationAndManagementApp
{
    public partial class ModelManagerPage : ContentPage
    {
        private readonly ModelManagerViewModel _viewModel;

        public ModelManagerPage(ModelManagerViewModel viewModel)
        {
            InitializeComponent();
            _viewModel = viewModel;
            BindingContext = _viewModel;
        }

        protected override void OnAppearing()
        {
            base.OnAppearing();

            // The availability check runs here rather than in the constructor because it is only
            // meaningful once the user is looking at the page, and because it is the one piece of
            // information that stops someone downloading a model this build cannot load.
            var localService = Handler?.MauiContext?.Services.GetService<LocalLlamaService>();
            _viewModel.ReportBackendAvailability(localService?.UnavailabilityReason);

            _viewModel.RefreshCommand.Execute(null);
        }
    }
}
