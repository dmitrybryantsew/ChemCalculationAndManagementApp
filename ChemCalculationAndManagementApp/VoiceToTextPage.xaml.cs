using ChemCalculationAndManagementApp.ViewModels;

namespace ChemCalculationAndManagementApp
{
    public partial class VoiceToTextPage : ContentPage
    {
        private readonly VoiceRecordingViewModel _viewModel;

        public VoiceToTextPage(VoiceRecordingViewModel viewModel)
        {
            InitializeComponent();
            _viewModel = viewModel;
            BindingContext = _viewModel;
        }

        private void OnRecordPressed(object? sender, EventArgs e)
        {
            _viewModel.StartRecordingCommand.Execute(null);
        }

        private void OnRecordReleased(object? sender, EventArgs e)
        {
            _viewModel.StopRecordingCommand.Execute(null);
        }
    }
}
