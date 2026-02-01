using Android.App;
using Android.Content;
using Android.Content.PM;

namespace ChemCalculationAndManagementApp.Platforms.Android
{
    [Activity(NoHistory = true, LaunchMode = LaunchMode.SingleTop, Exported = true)]
    [IntentFilter(new[] { Intent.ActionView },
                  Categories = new[] { Intent.CategoryDefault, Intent.CategoryBrowsable },
                  DataScheme = CALLBACK_SCHEME, // FIXED: Match your package name
                  DataPath = "/oauth2redirect")] // Add the host part
    public class WebAuthenticationCallbackActivity : Microsoft.Maui.Authentication.WebAuthenticatorCallbackActivity
    {
        const string CALLBACK_SCHEME = "com.googleusercontent.apps.288715676910-bqh348p288k1oiq2ki4956iv6pdug70v";
    }
}