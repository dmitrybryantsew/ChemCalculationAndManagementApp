namespace ChemCalculationAndManagementApp
{
    public partial class AppShell : Shell
    {
        public AppShell()
        {
            InitializeComponent();

            System.Diagnostics.Debug.WriteLine("[AppShell] ===== APPSHELL CONSTRUCTOR =====");
            System.Diagnostics.Debug.WriteLine("[AppShell] Registering navigation routes...");

            // Register the routes for navigation
            Routing.RegisterRoute(nameof(AnalysisSelectionPage), typeof(AnalysisSelectionPage));
            Routing.RegisterRoute(nameof(BatchAnalysisPage), typeof(BatchAnalysisPage));
            Routing.RegisterRoute(nameof(SettingsPage), typeof(SettingsPage));
            Routing.RegisterRoute(nameof(ChatPage), typeof(ChatPage));
            Routing.RegisterRoute(nameof(PersonalOrganizerPage), typeof(PersonalOrganizerPage));
            Routing.RegisterRoute(nameof(ConversationListPage), typeof(ConversationListPage));
            Routing.RegisterRoute(nameof(VoiceToTextPage), typeof(VoiceToTextPage));
            Routing.RegisterRoute(nameof(ModelManagerPage), typeof(ModelManagerPage));
            Routing.RegisterRoute(nameof(AsrLabPage), typeof(AsrLabPage));

            System.Diagnostics.Debug.WriteLine("[AppShell] Routes registered successfully");
            System.Diagnostics.Debug.WriteLine("[AppShell] ChatPage route: " + nameof(ChatPage));
            System.Diagnostics.Debug.WriteLine("[AppShell] ConversationListPage route: " + nameof(ConversationListPage));
            System.Diagnostics.Debug.WriteLine("[AppShell] ===== APPSHELL CONSTRUCTOR END =====");
        }
    }
}
