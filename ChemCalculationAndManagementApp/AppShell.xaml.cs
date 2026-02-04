namespace ChemCalculationAndManagementApp
{
    public partial class AppShell : Shell
    {
        public AppShell()
        {
            InitializeComponent();

            // Register the routes for navigation
            Routing.RegisterRoute(nameof(AnalysisSelectionPage), typeof(AnalysisSelectionPage));
            Routing.RegisterRoute(nameof(BatchAnalysisPage), typeof(BatchAnalysisPage));
            Routing.RegisterRoute(nameof(SettingsPage), typeof(SettingsPage));
            Routing.RegisterRoute(nameof(ChatPage), typeof(ChatPage));
            Routing.RegisterRoute(nameof(ConversationListPage), typeof(ConversationListPage));
        }
    }
}
