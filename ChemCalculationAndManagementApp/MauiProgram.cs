// MauiProgram.cs
using CommunityToolkit.Maui;
using ChemCalculationAndManagementApp.Services;
using ChemCalculationAndManagementApp.Services.Audio;
using ChemCalculationAndManagementApp.Services.Transcription;
using ChemCalculationAndManagementApp.ViewModels;
using ChemCalculationAndManagementApp.Data;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp.Views.Maui.Controls.Hosting;

namespace ChemCalculationAndManagementApp
{
    public static class MauiProgram
    {
        public static MauiApp CreateMauiApp()
        {
            var builder = MauiApp.CreateBuilder();
            builder
                .UseMauiApp<App>()
                .UseMauiCommunityToolkit()
                .UseSkiaSharp()
                .ConfigureFonts(fonts =>
                {
                    fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                    fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
                });

#if DEBUG
            builder.Logging.AddDebug();
#endif

            // --- 1. SERVICES WITH SSL BYPASS ---

            // Register Settings first (singleton) - both as interface and concrete class
            builder.Services.AddSingleton<SettingsService>();
            builder.Services.AddSingleton<ISettingsService>(sp => sp.GetRequiredService<SettingsService>());

            // A. ApiService (Python Backend)
            builder.Services.AddHttpClient<ApiService>(client =>
            {
                // Use 10.0.2.2 for Android Emulator, Localhost for Windows
                string baseUrl = DeviceInfo.Platform == DevicePlatform.Android
                    ? "http://10.0.2.2:8001"
                    : "http://localhost:8001";
                client.BaseAddress = new Uri(baseUrl);
            })
            .ConfigurePrimaryHttpMessageHandler(GetInsecureHandler);

            // B. OpenRouterService (Chutes, ZAI, OpenRouter)
            // Register as singleton with manual factory to inject both HttpClient and ISettingsService
            builder.Services.AddSingleton<OpenRouterService>(sp =>
            {
                var handler = GetInsecureHandler();
                var httpClient = new HttpClient(handler);
                var settings = sp.GetRequiredService<ISettingsService>();
                return new OpenRouterService(httpClient, settings);
            });

            // C. AiModelService (Fetching Models)
            builder.Services.AddHttpClient<AiModelService>()
                .ConfigurePrimaryHttpMessageHandler(GetInsecureHandler);

            // D. Transcription services (Voice to Text)
            builder.Services.AddHttpClient<ChutesWhisperService>()
                .ConfigurePrimaryHttpMessageHandler(GetInsecureHandler);
            builder.Services.AddHttpClient<OpenAiProxyMultimodalTranscriptionService>()
                .ConfigurePrimaryHttpMessageHandler(GetInsecureHandler);
            builder.Services.AddSingleton<LocalWhisperService>();
            builder.Services.AddSingleton<LocalWhisperGpuService>();
            builder.Services.AddSingleton<AndroidWhisperCppService>();
            builder.Services.AddTransient<ITranscriptionService, TranscriptionRouterService>();

            // --- 2. SINGLETONS ---
            // DO NOT re-register ApiService, OpenRouterService, or AiModelService here!
            // (OpenRouterService is now registered above with ISettingsService injection)
            builder.Services.AddSingleton<GoogleSheetsService>();
            builder.Services.AddSingleton<BatchAnalysisService>();
            builder.Services.AddSingleton<IAudioRecorderService, AudioRecorderService>();

            // Chat/Database services
            System.Diagnostics.Debug.WriteLine("[MauiProgram] Registering Database and Chat services...");
            builder.Services.AddSingleton<DatabaseService>();
            System.Diagnostics.Debug.WriteLine("[MauiProgram]   - DatabaseService registered as Singleton");
            builder.Services.AddSingleton<IChatRepository>(sp => {
                System.Diagnostics.Debug.WriteLine("[MauiProgram] ===== CREATING CHATREPOSITORY INSTANCE =====");
                var dbService = sp.GetRequiredService<DatabaseService>();
                System.Diagnostics.Debug.WriteLine("[MauiProgram]   - DatabaseService injected: " + (dbService != null ? "YES" : "NO"));
                var repo = new ChatRepository(dbService!);
                System.Diagnostics.Debug.WriteLine("[MauiProgram]   - ChatRepository instance created");
                System.Diagnostics.Debug.WriteLine("[MauiProgram] ===== CHATREPOSITORY INSTANCE CREATED =====");
                return repo;
            });
            System.Diagnostics.Debug.WriteLine("[MauiProgram]   - IChatRepository registered as Singleton");
            builder.Services.AddSingleton<IClipboardService, ClipboardService>();
            System.Diagnostics.Debug.WriteLine("[MauiProgram]   - IClipboardService registered as Singleton");
            System.Diagnostics.Debug.WriteLine("[MauiProgram] All Chat/Database services registered");
            builder.Services.AddSingleton<IRpLlmClient, RpLlmClient>();
            builder.Services.AddSingleton<RpSimulationService>();
            builder.Services.AddSingleton<RpWorldSaveService>();
            builder.Services.AddSingleton<RpWorldInspectionService>();
            builder.Services.AddSingleton<RpInventoryService>();
            builder.Services.AddSingleton<RpMarkdownImportService>();
            builder.Services.AddSingleton<RpInteractionService>();
            builder.Services.AddSingleton<RpAbilityService>();
            builder.Services.AddSingleton<RpCaveMapGenerator>();
            builder.Services.AddSingleton<RpMapRenderProjectionService>();
            builder.Services.AddSingleton<RpFlowFieldService>();
            builder.Services.AddSingleton<RpPathfindingService>();
            builder.Services.AddSingleton<PersonalOrganizerRepository>();
            builder.Services.AddSingleton<PersonalOrganizerSpreadsheetReader>();
            builder.Services.AddSingleton<PersonalOrganizerClassifier>();
            builder.Services.AddSingleton<PersonalOrganizerImportService>();
            builder.Services.AddSingleton<PersonalOrganizerGoogleExportService>();

            // --- 3. PAGES & VIEWMODELS ---
            builder.Services.AddSingleton<MainPage>();
            builder.Services.AddSingleton<MainViewModel>(sp => new MainViewModel(sp.GetRequiredService<SettingsService>()));

            builder.Services.AddSingleton<AnalysisSelectionPage>();
            builder.Services.AddSingleton<AnalysisSelectionViewModel>();

            builder.Services.AddSingleton<SettingsPage>();
            builder.Services.AddSingleton<SettingsViewModel>(sp =>
                new SettingsViewModel(
                    sp.GetRequiredService<SettingsService>(),
                    sp.GetRequiredService<AiModelService>()));

            // Transient Pages (Created on demand)
            builder.Services.AddTransient<BatchAnalysisPage>();
            builder.Services.AddTransient<BatchAnalysisViewModel>();

            builder.Services.AddTransient<ChatPage>();
            builder.Services.AddTransient<ChatViewModel>();

            builder.Services.AddTransient<RpSystemPage>();
            builder.Services.AddTransient<RpSystemViewModel>();

            builder.Services.AddTransient<PersonalOrganizerPage>();
            builder.Services.AddTransient<PersonalOrganizerViewModel>();

            builder.Services.AddTransient<ConversationListPage>();
            builder.Services.AddTransient<ConversationListViewModel>();

            builder.Services.AddTransient<VoiceToTextPage>();
            builder.Services.AddTransient<VoiceRecordingViewModel>();

            return builder.Build();
        }

        // --- HELPER: ROBUST SSL BYPASS ---
        // This ensures the correct handler is used for Android vs Windows
        private static HttpMessageHandler GetInsecureHandler()
        {
#if ANDROID
            var handler = new Xamarin.Android.Net.AndroidMessageHandler();
            handler.ServerCertificateCustomValidationCallback = (message, cert, chain, errors) => true;
            return handler;
#else
            var handler = new HttpClientHandler();
            handler.ServerCertificateCustomValidationCallback = (message, cert, chain, errors) => true;
            return handler;
#endif
        }
    }
}
