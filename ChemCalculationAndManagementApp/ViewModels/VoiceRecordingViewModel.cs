using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ChemCalculationAndManagementApp.Models;
using ChemCalculationAndManagementApp.Services;
using ChemCalculationAndManagementApp.Services.Audio;
using ChemCalculationAndManagementApp.Services.Transcription;
using Microsoft.Maui.ApplicationModel;

namespace ChemCalculationAndManagementApp.ViewModels
{
    /// <summary>
    /// ViewModel for the voice recording page
    /// </summary>
    public partial class VoiceRecordingViewModel : ObservableObject
    {
        private readonly IAudioRecorderService _audioService;
        private readonly ITranscriptionService _transcriptionService;
        private readonly IClipboardService _clipboardService;
        private readonly ISettingsService _settingsService;

        [ObservableProperty]
        private bool _isRecording;

        [ObservableProperty]
        private bool _isTranscribing;

        [ObservableProperty]
        private string _transcribedText = string.Empty;

        [ObservableProperty]
        private string _statusMessage = "Ready";

        [ObservableProperty]
        private TextMode _selectedTextMode = TextMode.Replace;

        [ObservableProperty]
        private string _replaceButtonColor = "#512BD4";

        [ObservableProperty]
        private string _addButtonColor = "#512BD4";

        public VoiceRecordingViewModel(
            IAudioRecorderService audioService,
            ITranscriptionService transcriptionService,
            IClipboardService clipboardService,
            ISettingsService settingsService)
        {
            _audioService = audioService;
            _transcriptionService = transcriptionService;
            _clipboardService = clipboardService;
            _settingsService = settingsService;

            SelectedTextMode = _settingsService.TranscriptionTextMode;
            UpdateModeButtonColors();
        }

        [RelayCommand]
        private async Task StartRecordingAsync()
        {
            try
            {
                var hasPermission = await _audioService.RequestPermissionAsync();
                if (!hasPermission)
                {
                    StatusMessage = "Microphone permission denied";
                    return;
                }

                var success = await _audioService.StartRecordingAsync();
                if (success)
                {
                    IsRecording = true;
                    StatusMessage = "Recording... (Release to stop)";
                }
                else
                {
                    StatusMessage = "Failed to start recording";
                }
            }
            catch (Exception ex)
            {
                StatusMessage = $"Error: {ex.Message}";
                System.Diagnostics.Debug.WriteLine($"[Voice] Start error: {ex.Message}");
            }
        }

        [RelayCommand]
        private async Task StopRecordingAsync()
        {
            try
            {
                if (!IsRecording)
                {
                    return;
                }

                StatusMessage = "Processing...";
                var audioData = await _audioService.StopRecordingAsync();
                IsRecording = false;

                if (audioData.Length == 0)
                {
                    StatusMessage = "No audio recorded";
                    return;
                }

                IsTranscribing = true;
                StatusMessage = "Transcribing...";

                var language = _settingsService.TranscriptionLanguage;
                var transcribedText = await _transcriptionService.TranscribeAsync(audioData, language);

                await ApplyTextModeAsync(transcribedText);

                await _clipboardService.SetTextAsync(TranscribedText);
                StatusMessage = "Done! Copied to clipboard";
                IsTranscribing = false;
            }
            catch (Exception ex)
            {
                StatusMessage = $"Error: {ex.Message}";
                IsRecording = false;
                IsTranscribing = false;
                System.Diagnostics.Debug.WriteLine($"[Voice] Transcription error: {ex.Message}");
            }
        }

        [RelayCommand]
        private void SetTextMode(TextMode mode)
        {
            SelectedTextMode = mode;
            _settingsService.TranscriptionTextMode = mode;
            UpdateModeButtonColors();
        }

        [RelayCommand]
        private async Task CopyToClipboardAsync()
        {
            try
            {
                await _clipboardService.SetTextAsync(TranscribedText);
                StatusMessage = "Copied to clipboard";
            }
            catch (Exception ex)
            {
                StatusMessage = $"Copy failed: {ex.Message}";
            }
        }

        private async Task ApplyTextModeAsync(string newText)
        {
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                if (SelectedTextMode == TextMode.Replace)
                {
                    TranscribedText = newText;
                }
                else
                {
                    if (string.IsNullOrWhiteSpace(TranscribedText))
                    {
                        TranscribedText = newText;
                    }
                    else
                    {
                        var separator = TranscribedText.EndsWith(' ') || newText.StartsWith(' ')
                            ? string.Empty
                            : " ";
                        TranscribedText = TranscribedText + separator + newText;
                    }
                }
            });
        }

        private void UpdateModeButtonColors()
        {
            const string greenColor = "#4CAF50";
            const string defaultColor = "#512BD4";

            if (SelectedTextMode == TextMode.Replace)
            {
                ReplaceButtonColor = greenColor;
                AddButtonColor = defaultColor;
            }
            else
            {
                ReplaceButtonColor = defaultColor;
                AddButtonColor = greenColor;
            }
        }
    }
}
