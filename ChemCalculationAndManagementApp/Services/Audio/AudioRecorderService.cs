using Plugin.Maui.Audio;
using Microsoft.Maui.ApplicationModel;

namespace ChemCalculationAndManagementApp.Services.Audio
{
    /// <summary>
    /// Audio recording service using Plugin.Maui.Audio
    /// Records audio in WAV format compatible with Whisper API
    /// </summary>
    public class AudioRecorderService : IAudioRecorderService
    {
        private IAudioRecorder? _audioRecorder;

        public bool IsRecording { get; private set; }

        public async Task<bool> RequestPermissionAsync()
        {
            var status = await global::Microsoft.Maui.ApplicationModel.Permissions.RequestAsync<global::Microsoft.Maui.ApplicationModel.Permissions.Microphone>();
            return status == PermissionStatus.Granted;
        }

        public async Task<bool> StartRecordingAsync()
        {
            try
            {
                if (IsRecording)
                {
                    return false;
                }

                var recorderOptions = new AudioRecorderOptions
                {
                    SampleRate = 16000,
                    Channels = ChannelType.Mono,
                    BitDepth = BitDepth.Pcm16bit,
                    Encoding = Encoding.Wav,
                    ThrowIfNotSupported = true
                };

                _audioRecorder = AudioManager.Current.CreateRecorder(recorderOptions);
                await _audioRecorder.StartAsync();
                IsRecording = true;
                return true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[AudioRecorder] Start error: {ex.Message}");
                IsRecording = false;
                return false;
            }
        }

        public async Task<byte[]> StopRecordingAsync()
        {
            try
            {
                if (!IsRecording)
                {
                    return Array.Empty<byte>();
                }

                var recorder = _audioRecorder;
                if (recorder == null)
                {
                    IsRecording = false;
                    return Array.Empty<byte>();
                }

                var recordedAudio = await recorder.StopAsync();
                IsRecording = false;

                if (recordedAudio == null)
                {
                    return Array.Empty<byte>();
                }

                using var audioStream = recordedAudio.GetAudioStream();
                if (audioStream == null)
                {
                    return Array.Empty<byte>();
                }

                using var memoryStream = new MemoryStream();
                await audioStream.CopyToAsync(memoryStream);
                return memoryStream.ToArray();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[AudioRecorder] Stop error: {ex.Message}");
                IsRecording = false;
                return Array.Empty<byte>();
            }
        }

        public async Task CancelRecordingAsync()
        {
            try
            {
                if (IsRecording)
                {
                    var recorder = _audioRecorder;
                    if (recorder == null)
                    {
                        IsRecording = false;
                        return;
                    }

                    await recorder.StopAsync();
                    IsRecording = false;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[AudioRecorder] Cancel error: {ex.Message}");
            }
        }
    }
}
