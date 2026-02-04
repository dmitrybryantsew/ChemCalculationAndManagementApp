namespace ChemCalculationAndManagementApp.Services
{
    /// <summary>
    /// Interface for application settings.
    /// Enables dependency injection and testing without concrete dependencies.
    /// </summary>
    public interface ISettingsService
    {
        bool ZaiSubscriptionMode { get; set; }
    }
}
