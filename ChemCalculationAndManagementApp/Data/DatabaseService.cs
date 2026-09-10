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
                Debug.WriteLine($"[DatabaseService] ===== DATABASE PROPERTY ACCESS =====");
                Debug.WriteLine($"[DatabaseService] Thread={System.Threading.Thread.CurrentThread.ManagedThreadId}, IsThreadPoolThread={System.Threading.Thread.CurrentThread.IsThreadPoolThread}");

                if (_database == null)
                {
                    Debug.WriteLine($"[DatabaseService] ===== INITIALIZING DATABASE =====");
                    var databasePath = _pathProvider.GetDatabasePath(DatabaseName);
                    Debug.WriteLine($"[DatabaseService] Database path: {databasePath}");
                    Debug.WriteLine($"[DatabaseService] File exists before init: {File.Exists(databasePath)}");

                    _database = new SQLiteAsyncConnection(databasePath, SQLiteOpenFlags.Create | SQLiteOpenFlags.ReadWrite | SQLiteOpenFlags.FullMutex);

                    Debug.WriteLine($"[DatabaseService] Creating Conversation table...");
                    _database.CreateTableAsync<Models.Conversation>().Wait();
                    Debug.WriteLine($"[DatabaseService] Conversation table created");

                    Debug.WriteLine($"[DatabaseService] Creating ChatMessage table...");
                    _database.CreateTableAsync<Models.ChatMessage>().Wait();
                    Debug.WriteLine($"[DatabaseService] ChatMessage table created");

                    Debug.WriteLine($"[DatabaseService] Creating PersonalOrganizerRecord table...");
                    _database.CreateTableAsync<Models.PersonalOrganizerRecord>().Wait();
                    Debug.WriteLine($"[DatabaseService] PersonalOrganizerRecord table created");
                    EnsurePersonalOrganizerSchema(_database);

                    Debug.WriteLine($"[DatabaseService] Creating IssueRecord table...");
                    _database.CreateTableAsync<Models.IssueRecord>().Wait();
                    Debug.WriteLine($"[DatabaseService] IssueRecord table created");

                    Debug.WriteLine($"[DatabaseService] Creating PlanNodeRecord table...");
                    _database.CreateTableAsync<Models.PlanNodeRecord>().Wait();
                    Debug.WriteLine($"[DatabaseService] PlanNodeRecord table created");
                    EnsurePlanNodeSchema(_database);

                    Debug.WriteLine($"[DatabaseService] File exists after init: {File.Exists(databasePath)}");

                    // Verify tables exist and are queryable
                    var convCount = _database.Table<Models.Conversation>().CountAsync().Result;
                    var msgCount = _database.Table<Models.ChatMessage>().CountAsync().Result;
                    Debug.WriteLine($"[DatabaseService] Table verification: Conversations={convCount}, Messages={msgCount}");

                    Debug.WriteLine($"[DatabaseService] Database initialized successfully");
                    Debug.WriteLine($"[DatabaseService] ===== DATABASE INITIALIZATION COMPLETE =====");
                }
                else
                {
                    Debug.WriteLine($"[DatabaseService] Database already initialized - returning existing connection");
                }
                Debug.WriteLine($"[DatabaseService] ===== END DATABASE PROPERTY ACCESS =====");
                return _database;
            }
        }

        /// <summary>
        /// Gets the full path to the database file.
        /// </summary>
        public string DatabasePath => _pathProvider.GetDatabasePath(DatabaseName);

        private static void EnsurePersonalOrganizerSchema(SQLiteAsyncConnection database)
        {
            AddColumnIfMissing(database, "PersonalOrganizerRecord", "Area", "TEXT");
            AddColumnIfMissing(database, "PersonalOrganizerRecord", "ExternalSource", "TEXT");
            AddColumnIfMissing(database, "PersonalOrganizerRecord", "ExternalId", "TEXT");
            AddColumnIfMissing(database, "PersonalOrganizerRecord", "ExternalNodeId", "TEXT");
            AddColumnIfMissing(database, "PersonalOrganizerRecord", "LastSyncedAt", "TEXT");
            AddColumnIfMissing(database, "PersonalOrganizerRecord", "IsHidden", "INTEGER NOT NULL DEFAULT 0");
            AddColumnIfMissing(database, "PersonalOrganizerRecord", "NextAction", "TEXT");
            AddColumnIfMissing(database, "PersonalOrganizerRecord", "ReviewReason", "TEXT");
        }

        private static void EnsurePlanNodeSchema(SQLiteAsyncConnection database)
        {
            AddColumnIfMissing(database, "PlanNodeRecord", "ManualX", "REAL");
            AddColumnIfMissing(database, "PlanNodeRecord", "ManualY", "REAL");
        }

        private static void AddColumnIfMissing(SQLiteAsyncConnection database, string tableName, string columnName, string columnType)
        {
            try
            {
                database.ExecuteAsync($"ALTER TABLE {tableName} ADD COLUMN {columnName} {columnType}").Wait();
            }
            catch (AggregateException ex) when (ex.InnerExceptions.Any(e => e.Message.Contains("duplicate column", StringComparison.OrdinalIgnoreCase)))
            {
            }
            catch (Exception ex) when (ex.Message.Contains("duplicate column", StringComparison.OrdinalIgnoreCase))
            {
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
                await _database.DropTableAsync<Models.PersonalOrganizerRecord>();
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
