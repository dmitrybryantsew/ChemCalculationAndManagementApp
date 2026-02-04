namespace ChemCalculationAndManagementApp.Data
{
    /// <summary>
    /// Provides database file paths, allowing for test injection and platform independence.
    /// </summary>
    public interface IDatabasePathProvider
    {
        /// <summary>
        /// Gets the full path to the database file.
        /// </summary>
        string GetDatabasePath(string databaseName);
    }
}
