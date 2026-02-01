// ViewModels/MainViewModel.cs
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;
using System.Diagnostics;
using ChemCalculationAndManagementApp.Models; // Your PhotoItem model
using ChemCalculationAndManagementApp.Permissions; // Custom permissions
using Microsoft.Maui.ApplicationModel; // MAUI permissions
using MauiPermissions = Microsoft.Maui.ApplicationModel.Permissions; // Alias to avoid conflicts

namespace ChemCalculationAndManagementApp.ViewModels
{
    public partial class MainViewModel : ObservableObject
    {
        // --- 1. DATA MODEL DEFINITION ---
        // Instead of reading from disk, we define your structure in code.
        private readonly Dictionary<string, List<string>> _workshopMachines = new()
        {
            ["Workshop10"] = new List<string> { "Stemma1", "Stemma2" },
            ["Workshop7"] = new List<string> { "Desma", "Stemma" },
            ["Workshop8"] = new List<string> { "Desma3", "Desma4" }
        };

        private readonly Dictionary<string, List<string>> _machineParameters = new()
        {
            // Parameters for Workshop 10 machines
            ["Stemma1"] = new List<string> { "pu_legs", "pu_puParams", "tpu_legs", "tpu_tpuParams" },
            ["Stemma2"] = new List<string> { "pu_legs", "pu_puParams", "tpu_legs", "tpu_tpuParams" },
            // Parameters for Workshop 7 machines
            ["Desma"] = new List<string> { "pu_legs", "pu_puParams" },
            ["Stemma"] = new List<string> { "pu_legs", "pu_puParams", "tpu_legs", "tpu_tpuParams" },
            // Parameters for Workshop 8 machines
            ["Desma3"] = new List<string> { "pu_legs", "pu_puParams", "tpu_legs", "tpu_tpuParams" },
            ["Desma4"] = new List<string> { "pu_legs", "pu_puParams", "tpu_legs", "tpu_tpuParams" },
        };

        // --- 2. PUBLIC STORAGE PATH ---
        // This method gets the root of the public "Documents" folder.
        // On Android, this is typically /storage/emulated/0/Documents
        private string GetPublicRootPath()
        {
#if ANDROID
            // On Android, we use the public Documents directory
            return Android.OS.Environment.GetExternalStoragePublicDirectory(Android.OS.Environment.DirectoryDocuments).AbsolutePath;
#elif WINDOWS
    // On Windows, we get the user's Documents folder
    return System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments);
#elif IOS || MACCATALYST
    // On iOS and macOS, apps are sandboxed. We save to a public-facing folder
    // within the app's container. This is the best practice for Apple platforms.
    // The user can access this via the Files app.
    return Path.Combine(FileSystem.AppDataDirectory, "Documents");
#else
    // A fallback for any other platforms
    return null;
#endif
        }

        private readonly string _baseStoragePath; // Will be set to <Public Storage>/TOFData

        // --- 3. UI-BOUND PROPERTIES ---
        [ObservableProperty]
        private string selectedWorkshop;

        [ObservableProperty]
        private string selectedMachine;

        [ObservableProperty]
        private string selectedParameter;

        // The "Day" is no longer a picker. It's determined at save time.

        public ObservableCollection<PhotoItem> CapturedPhotos { get; } = new();

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsPhotoSessionActive))]
        private bool isCapturing;

        public bool IsPhotoSessionActive => CapturedPhotos.Count > 0;

        [ObservableProperty]
        private string statusMessage;

        public ObservableCollection<string> Workshops { get; } = new();
        public ObservableCollection<string> Machines { get; } = new();
        public ObservableCollection<string> Parameters { get; } = new();

        public MainViewModel()
        {
            _baseStoragePath = Path.Combine(GetPublicRootPath(), "TOFData");
            InitializeViewModel();
        }

        private void InitializeViewModel()
        {
            // Populate the first picker from our data model
            Workshops.Clear();
            foreach (var workshop in _workshopMachines.Keys)
            {
                Workshops.Add(workshop);
            }
            StatusMessage = "Please select a workshop to begin.";
        }

        // --- 4. CASCADING PICKER LOGIC (from Data Model) ---

        partial void OnSelectedWorkshopChanged(string value)
        {
            // When a workshop is selected, populate the machines for it.
            Machines.Clear();
            Parameters.Clear();
            SelectedMachine = null;
            SelectedParameter = null;

            if (!string.IsNullOrEmpty(value) && _workshopMachines.ContainsKey(value))
            {
                foreach (var machine in _workshopMachines[value])
                {
                    Machines.Add(machine);
                }
            }
        }

        partial void OnSelectedMachineChanged(string value)
        {
            // When a machine is selected, populate its parameters.
            Parameters.Clear();
            SelectedParameter = null;

            if (!string.IsNullOrEmpty(value) && _machineParameters.ContainsKey(value))
            {
                // We always add "ContainersData" as a special case option
                Parameters.Add("ContainersData");
                foreach (var parameter in _machineParameters[value])
                {
                    Parameters.Add(parameter);
                }
            }
        }

        // --- 5. CORE COMMANDS ---

        [RelayCommand]
        async Task TakePhoto()
        {
            // This command is already correct and can remain as-is.
            if (!MediaPicker.Default.IsCaptureSupported)
            {
                StatusMessage = "Error: Camera not available.";
                return;
            }

            FileResult photo = await MediaPicker.Default.CapturePhotoAsync();
            if (photo != null)
            {
                try
                {
                    string fileName = $"temp_photo_{Guid.NewGuid()}.jpg";
                    string localFilePath = Path.Combine(FileSystem.CacheDirectory, fileName);

                    using (Stream sourceStream = await photo.OpenReadAsync())
                    using (FileStream localFileStream = File.OpenWrite(localFilePath))
                    {
                        await sourceStream.CopyToAsync(localFileStream);
                    }

                    var photoItem = new PhotoItem(localFilePath);
                    CapturedPhotos.Add(photoItem);
                    StatusMessage = $"{CapturedPhotos.Count} photo(s) ready to save.";
                    OnPropertyChanged(nameof(IsPhotoSessionActive));
                }
                catch (Exception ex)
                {
                    StatusMessage = $"Error processing photo: {ex.Message}";
                    Debug.WriteLine($"Error in TakePhoto: {ex}");
                }
            }
        }

        [RelayCommand]
        async Task SaveAllPhotos()
        {
            if (!IsPhotoSessionActive || string.IsNullOrEmpty(SelectedWorkshop) || string.IsNullOrEmpty(SelectedMachine) || string.IsNullOrEmpty(SelectedParameter))
            {
                StatusMessage = "Error: Please make all selections first.";
                return;
            }

            try
            {
                // IMPORTANT: Request permission before trying to save
                var status = await MauiPermissions.RequestAsync<ManageExternalStoragePermission>();
                if (status != PermissionStatus.Granted)
                {
                    StatusMessage = "Permission to write to storage was denied.";
                    return;
                }

                // --- 6. DYNAMIC PATH CONSTRUCTION ---
                string todayDateFolder = DateTime.Now.ToString("yyyy-MM-dd");
                string finalFolderPath;

                if (SelectedParameter == "ContainersData")
                {
                    // Special case for containers data
                    finalFolderPath = Path.Combine(_baseStoragePath, SelectedWorkshop, todayDateFolder, "ContainersData");
                }
                else
                {
                    // Regular path: split "pu_legs" into "pu" and "legs"
                    string[] paramParts = SelectedParameter.Split('_');
                    string material = paramParts[0]; // e.g., "pu"
                    string subFolder = paramParts[1]; // e.g., "legs"

                    finalFolderPath = Path.Combine(_baseStoragePath, SelectedWorkshop, todayDateFolder, SelectedMachine, material, subFolder);
                }

                // Create the entire directory structure if it doesn't exist
                Directory.CreateDirectory(finalFolderPath);

                int savedCount = 0;
                foreach (var photoItem in CapturedPhotos)
                {
                    if (File.Exists(photoItem.FilePath))
                    {
                        string fileName = $"photo_{DateTime.Now:HHmmss}_{savedCount + 1}.jpg";
                        string finalFilePath = Path.Combine(finalFolderPath, fileName);

                        File.Copy(photoItem.FilePath, finalFilePath, true);
                        savedCount++;
                    }
                }

                StatusMessage = $"Success! Saved {savedCount} photos to TOFData folder.";
                Debug.WriteLine($"Saved to: {finalFolderPath}");
                ClearPhotos(); // Clear the session after successful save
            }
            catch (Exception ex)
            {
                StatusMessage = $"Failed to save photos: {ex.Message}";
                Debug.WriteLine($"Error in SaveAllPhotos: {ex}");
            }
        }

        [RelayCommand]
        void ClearPhotos()
        {
            // This command is also correct and can remain as-is.
            foreach (var photoItem in CapturedPhotos)
            {
                try
                {
                    if (File.Exists(photoItem.FilePath))
                    {
                        File.Delete(photoItem.FilePath);
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Error deleting temp file {photoItem.FilePath}: {ex}");
                }
            }
            CapturedPhotos.Clear();
            StatusMessage = "Session cleared. Ready for new capture.";
            OnPropertyChanged(nameof(IsPhotoSessionActive));
        }
    }
}