namespace ChemCalculationAndManagementApp.Services.Audio
{
    /// <summary>
    /// Interface for audio recording service
    /// </summary>
    public interface IAudioRecorderService
    {
        /// <summary>
        /// Request microphone permission from the user
        /// </summary>
        Task<bool> RequestPermissionAsync();

        /// <summary>
        /// Start audio recording
        /// </summary>
        Task<bool> StartRecordingAsync();

        /// <summary>
        /// Stop audio recording and get audio data
        /// </summary>
        Task<byte[]> StopRecordingAsync();

        /// <summary>
        /// Cancel current recording without saving
        /// </summary>
        Task CancelRecordingAsync();

        /// <summary>
        /// Check if currently recording
        /// </summary>
        bool IsRecording { get; }
    }
}
