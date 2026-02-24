namespace ChemCalculationAndManagementApp.Services.Transcription
{
    /// <summary>
    /// Interface for transcription service
    /// </summary>
    public interface ITranscriptionService
    {
        /// <summary>
        /// Transcribe audio data to text
        /// </summary>
        Task<string> TranscribeAsync(byte[] audioData, string language, CancellationToken cancellationToken = default);
    }
}
