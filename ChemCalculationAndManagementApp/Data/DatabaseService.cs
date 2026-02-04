using SQLite;
using System;
using System.IO;
using System.Diagnostics;

namespace ChemCalculationAndManagementApp.Data
{
    /// <summary>
    /// Manages SQLite database initialization and connection.
    /// Ensures the database is created and tables are properly initialized.
    /// </summary>
    public class DatabaseService
    {
        private const string DatabaseName = "chat.db";
        private SQLiteAsyncConnection? _database;
        private readonly IDatabasePathProvider _pathProvider;

        /// <summary>
        /// Initializes a new instance with the specified path provider.
        /// If no provider is specified, uses the default MAUI path provider.
        /// </summary>
        public DatabaseService(IDatabasePathProvider? pathProvider = null)
        {
            _pathProvider = pathProvider ?? CreateDefaultPathProvider();
        }

        /// <summary>
        /// Creates the default path provider for the current platform.
        /// Separated into a method to avoid loading MAUI assemblies when a custom provider is supplied.
        /// </summary>
        private static IDatabasePathProvider CreateDefaultPathProvider()
        {
            return new MauiDatabasePathProvider();
        }

        /// <summary>
        /// Gets the database connection, initializing it if necessary.
        /// </summary>
        public SQLiteAsyncConnection Database
        {
            get
            {
                if (_database == null)
                {
                    var databasePath = _pathProvider.GetDatabasePath(DatabaseName);
                    _database = new SQLiteAsyncConnection(databasePath, SQLiteOpenFlags.Create | SQLiteOpenFlags.ReadWrite | SQLiteOpenFlags.FullMutex);
                    _database.CreateTableAsync<Models.Conversation>().Wait();
                    _database.CreateTableAsync<Models.ChatMessage>().Wait();
                    Debug.WriteLine($"[DatabaseService] Database initialized at: {databasePath}");
                }
                return _database;
            }
        }

        /// <summary>
        /// Gets the full path to the database file.
        /// </summary>
        public string DatabasePath => _pathProvider.GetDatabasePath(DatabaseName);

        /// <summary>
        /// Resets the database by deleting all data.
        /// Useful for testing or clearing user data.
        /// </summary>
        public async Task ResetDatabaseAsync()
        {
            if (_database != null)
            {
                await _database.DropTableAsync<Models.Conversation>();
                await _database.DropTableAsync<Models.ChatMessage>();
                _database = null;
            }

            // Delete the actual database file
            var databasePath = DatabasePath;
            if (File.Exists(databasePath))
            {
                File.Delete(databasePath);
            }

            Debug.WriteLine("[DatabaseService] Database reset complete");
        }

        /// <summary>
        /// Closes the database connection.
        /// Must be called before attempting to delete the database file.
        /// </summary>
        public async Task CloseAsync()
        {
            if (_database != null)
            {
                await _database.CloseAsync();
                _database = null;
                Debug.WriteLine("[DatabaseService] Database connection closed");
            }
        }
    }

    /// <summary>
    /// MAUI-specific implementation of IDatabasePathProvider using FileSystem.AppDataDirectory.
    /// </summary>
#if ANDROID || IOS || MACCATALYST || WINDOWS
    internal class MauiDatabasePathProvider : IDatabasePathProvider
    {
        public string GetDatabasePath(string databaseName)
        {
            return Path.Combine(Microsoft.Maui.Storage.FileSystem.AppDataDirectory, databaseName);
        }
    }
#else
    /// <summary>
    /// Fallback path provider for non-MAUI environments (e.g., testing on Linux/Mac without MAUI SDK).
    /// </summary>
    internal class MauiDatabasePathProvider : IDatabasePathProvider
    {
        public string GetDatabasePath(string databaseName)
        {
            return Path.Combine(Path.GetTempPath(), databaseName);
        }
    }
#endif
}
