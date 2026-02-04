using ChemCalculationAndManagementApp.Services;

namespace ChemCalculationAndManagementApp.Tests.Services
{
    /// <summary>
    /// Test implementation of clipboard service that stores copied text in memory
    /// </summary>
    public class TestClipboardService : IClipboardService
    {
        public string? LastCopiedText { get; private set; }

        public Task SetTextAsync(string text)
        {
            LastCopiedText = text;
            return Task.CompletedTask;
        }

        public Task<string?> GetTextAsync()
        {
            return Task.FromResult(LastCopiedText);
        }

        /// <summary>
        /// Clears the clipboard (useful for test cleanup)
        /// </summary>
        public void Clear()
        {
            LastCopiedText = null;
        }
    }
}
