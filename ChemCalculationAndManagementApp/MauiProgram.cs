// MauiProgram.cs
using ChemCalculationAndManagementApp.Services;
using ChemCalculationAndManagementApp.ViewModels;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;

namespace ChemCalculationAndManagementApp
{
    public static class MauiProgram
    {
        public static MauiApp CreateMauiApp()
        {
            var builder = MauiApp.CreateBuilder();
            builder
                .UseMauiApp<App>()
                .ConfigureFonts(fonts =>
                {
                    fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                    fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
                });

#if DEBUG
            builder.Logging.AddDebug();
#endif
            // --- ADD THIS SECTION ---

            // 1. UPDATE the HttpClient registration to bypass SSL errors
            builder.Services.AddHttpClient<ApiService>(client =>
            {
                // Set the base address of your Python API
                client.BaseAddress = new Uri("http://localhost:8001");
            }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
            {
                ServerCertificateCustomValidationCallback = (message, cert, chain, errors) => true
            });

            // 2. DO THE SAME for OpenRouterService (Generic AI Service)
            builder.Services.AddHttpClient<OpenRouterService>()
                .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
                {
                    ServerCertificateCustomValidationCallback = (message, cert, chain, errors) => true
                });

            // Register OpenRouterService with factory pattern to receive SettingsService
            builder.Services.AddTransient<OpenRouterService>(sp =>
            {
                var settings = sp.GetRequiredService<SettingsService>();
                // We pass an empty string for API key initially, as it's passed dynamically in methods now
                return new OpenRouterService("", settings);
            });

            // Register your services
            builder.Services.AddSingleton<ApiService>();
            builder.Services.AddSingleton<SettingsService>();
            //builder.Services.AddSingleton<AnalysisPrompts>(); // Not strictly needed as it's static, but good practice

            // Register pages and viewmodels
            builder.Services.AddSingleton<MainPage>();
            builder.Services.AddSingleton<MainViewModel>();

            // The new analysis selection page
            builder.Services.AddSingleton<AnalysisSelectionPage>();
            builder.Services.AddSingleton<AnalysisSelectionViewModel>();

            // The destination analysis page should be Transient
            builder.Services.AddTransient<BatchAnalysisPage>();
            builder.Services.AddTransient<BatchAnalysisViewModel>();

            // Settings page
            builder.Services.AddSingleton<SettingsPage>();
            builder.Services.AddSingleton<SettingsViewModel>();

            builder.Services.AddSingleton<GoogleSheetsService>();
            builder.Services.AddSingleton<BatchAnalysisService>(); // <-- Add the new service
            // Register AiModelService with HttpClient that bypasses SSL validation
            builder.Services.AddHttpClient<AiModelService>()
                .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
                {
                    // Fixes "SSL connection could not be established"
                    ServerCertificateCustomValidationCallback = (message, cert, chain, errors) => true
                });

            // 3. Register the new ViewModels and Pages
            builder.Services.AddTransient<ChatPage>();
            builder.Services.AddTransient<ChatViewModel>();

            // --- Register ViewModels ---
            // Transient means a new ViewModel is created each time it's requested (e.g., for a new page).
            //builder.Services.AddTransient<MainViewModel>();
            //builder.Services.AddTransient<AnalysisSelectionViewModel>(); // <-- Register this ViewModel


            return builder.Build();
        }
    }
}