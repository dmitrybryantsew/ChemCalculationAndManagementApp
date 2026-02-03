using SQLite;
using System;
using System.IO;
using Microsoft.Maui.Storage;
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

        /// <summary>
        /// Gets the database connection, initializing it if necessary.
        /// </summary>
        public SQLiteAsyncConnection Database
        {
            get
            {
                if (_database == null)
                {
                    _database = new SQLiteAsyncConnection(DatabasePath, SQLiteOpenFlags.Create | SQLiteOpenFlags.ReadWrite | SQLiteOpenFlags.FullMutex);
                    _database.CreateTableAsync<Models.Conversation>().Wait();
                    _database.CreateTableAsync<Models.ChatMessage>().Wait();
                    Debug.WriteLine($"[DatabaseService] Database initialized at: {DatabasePath}");
                }
                return _database;
            }
        }

        /// <summary>
        /// Gets the full path to the database file.
        /// Uses platform-specific storage directories.
        /// </summary>
        private string DatabasePath
        {
            get
            {
                // MAUI provides a cross-platform way to get the app data directory
                return Path.Combine(FileSystem.AppDataDirectory, DatabaseName);
            }
        }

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
            if (File.Exists(DatabasePath))
            {
                File.Delete(DatabasePath);
            }

            Debug.WriteLine("[DatabaseService] Database reset complete");
        }
    }
}
