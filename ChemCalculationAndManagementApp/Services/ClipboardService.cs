using Microsoft.Maui.ApplicationModel.DataTransfer;

namespace ChemCalculationAndManagementApp.Services
{
    /// <summary>
    /// MAUI implementation of clipboard service using the Clipboard API
    /// </summary>
    public class ClipboardService : IClipboardService
    {
        public Task SetTextAsync(string text)
        {
            return Clipboard.Default.SetTextAsync(text);
        }

        public Task<string?> GetTextAsync()
        {
            return Clipboard.Default.GetTextAsync();
        }
    }
}
