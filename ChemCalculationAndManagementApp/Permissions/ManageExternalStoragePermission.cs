namespace ChemCalculationAndManagementApp.Permissions
{
    public class ManageExternalStoragePermission : Microsoft.Maui.ApplicationModel.Permissions.BasePlatformPermission
    {
#if ANDROID
        public override (string androidPermission, bool isRuntime)[] RequiredPermissions =>
            new List<(string, bool)>
            {
                // Both are needed. ReadExternalStorage is used to trigger the prompt
                // on some Android versions, and ManageExternalStorage is the actual permission.
                (Android.Manifest.Permission.ReadExternalStorage, true),
                (Android.Manifest.Permission.ManageExternalStorage, true)
            }.ToArray();
#endif
    }
}