// MauiProgram.cs
using CommunityToolkit.Maui;
using ChemCalculationAndManagementApp.Services;
using ChemCalculationAndManagementApp.Services.Audio;
using ChemCalculationAndManagementApp.Services.Llm;
using ChemCalculationAndManagementApp.Services.Llm.Agent;
using ChemCalculationAndManagementApp.Services.Llm.Agent.Tools;
using ChemCalculationAndManagementApp.Services.Llm.Models;
using ChemCalculationAndManagementApp.Services.Asr;
using ChemCalculationAndManagementApp.Services.Retrieval;
using ChemCalculationAndManagementApp.Services.Transcription;
using ChemCalculationAndManagementApp.Services.Tts;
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

            // D2. ASR lab — one driver per testable path, so every path can be measured against the
            // same clip instead of being compared from memory.
            //
            // Every engine that already sits behind ITranscriptionService needs no new code to be
            // measured, only a different instance — which is why four paths are covered by one
            // adapter. Paths listed in the catalogue with no driver here (sherpa-onnx, Vosk,
            // Android SpeechRecognizer) are reported as skipped rather than omitted, so the
            // remaining work stays visible in the UI.
            //
            // Registered transient rather than singleton: ChutesWhisperService comes from
            // AddHttpClient and is transient, so holding it in a singleton would capture its
            // HttpClient for the process lifetime.
            builder.Services.AddTransient<IAsrPathDriver>(sp => new TranscriptionServiceDriver(
                AsrPathCatalog.FindPathById("whispercpp-android")!,
                sp.GetRequiredService<AndroidWhisperCppService>()));
            builder.Services.AddTransient<IAsrPathDriver>(sp => new TranscriptionServiceDriver(
                AsrPathCatalog.FindPathById("whispernet-cpu")!,
                sp.GetRequiredService<LocalWhisperService>()));
            builder.Services.AddTransient<IAsrPathDriver>(sp => new TranscriptionServiceDriver(
                AsrPathCatalog.FindPathById("whispernet-gpu")!,
                sp.GetRequiredService<LocalWhisperGpuService>()));
            builder.Services.AddTransient<IAsrPathDriver>(sp => new TranscriptionServiceDriver(
                AsrPathCatalog.FindPathById("cloud-baseline")!,
                sp.GetRequiredService<ChutesWhisperService>()));
            builder.Services.AddTransient(sp => new AsrBenchmarkService(sp.GetServices<IAsrPathDriver>()));
            builder.Services.AddTransient<AsrLabViewModel>();
            builder.Services.AddTransient<AsrLabPage>();

            // D2. Text to speech
            // Singleton, unlike ITranscriptionService: a TTS backend holds live state (an Android
            // TextToSpeech engine, a loaded ONNX graph, the player mid-utterance), so a transient
            // registration would leak a native engine per resolution and stop() would reach a
            // different instance than the one speaking.
            builder.Services.AddSingleton<PlatformTtsService>();
            builder.Services.AddSingleton<SherpaTtsService>();
            builder.Services.AddSingleton<ITtsService, TtsRouterService>();

            // E. LLM chat (cloud adapter + on-device llama.cpp + router)
            // Model downloads deliberately do NOT use GetInsecureHandler(). Everything else in
            // this file accepts any certificate for the dev backend's benefit; multi-hundred-MB
            // model binaries must not be fetched over an unvalidated connection.
            builder.Services.AddSingleton<IModelDownloadService>(sp =>
            {
                var httpClient = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
                httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(
                    "ChemCalculationAndManagementApp/1.0 (on-device-llm)");
                var settings = sp.GetRequiredService<ISettingsService>();
                return new ModelDownloadService(httpClient, settings);
            });
            builder.Services.AddSingleton<LocalLlamaService>();
            builder.Services.AddSingleton<CloudLlmService>();
            builder.Services.AddTransient<ILlmChatService, LlmRouterService>();

            // F. Agent layer (tool registry + on-device agent loop)
            // The registry is a singleton because the tool surface is fixed for the process, and
            // because its construction-time validation (duplicate names, optional parameters the
            // grammar cannot express) should run once rather than on every turn.
            builder.Services.AddSingleton<IPersonalOrganizerStore, OrganizerStoreAdapter>();
            builder.Services.AddSingleton<ILlmTool, SearchOrganizerTool>();
            builder.Services.AddSingleton<ILlmTool, SetBookProgressTool>();

            // Book retrieval. The library itself takes directories rather than discovering them, so
            // the platform-specific question of where books live is answered once, here, and the
            // retrieval layer stays testable without a device.
            builder.Services.AddSingleton(_ => new BookLibrary(ResolveBookDirectories()));
            builder.Services.AddSingleton<IBookSearchStore, BookLibraryAdapter>();
            builder.Services.AddSingleton<ILlmTool, SearchBooksTool>();

            builder.Services.AddSingleton(sp => new LlmToolRegistry(sp.GetServices<ILlmTool>()));
            builder.Services.AddTransient<LocalAgentService>();

            // Model manager page: the UI that makes the download service reachable.
            builder.Services.AddTransient<ModelManagerViewModel>();
            builder.Services.AddTransient<ModelManagerPage>();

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
            builder.Services.AddSingleton<PersonalOrganizerRepository>();
            builder.Services.AddSingleton<IssueRepository>();
            builder.Services.AddSingleton<PlanNodeRepository>();
            builder.Services.AddSingleton<PersonalOrganizerSpreadsheetReader>();
            builder.Services.AddSingleton<PersonalOrganizerClassifier>();
            builder.Services.AddSingleton<PersonalOrganizerImportService>();
            builder.Services.AddSingleton<PersonalOrganizerGoogleExportService>();
            builder.Services.AddHttpClient<GitHubProjectImportService>()
                .ConfigurePrimaryHttpMessageHandler(GetInsecureHandler);
            builder.Services.AddHttpClient<GitHubIssueService>()
                .ConfigurePrimaryHttpMessageHandler(GetInsecureHandler);

            // --- 3. PAGES & VIEWMODELS ---
            builder.Services.AddSingleton<MainPage>();
            builder.Services.AddSingleton<MainViewModel>(sp => new MainViewModel(sp.GetRequiredService<SettingsService>()));

            builder.Services.AddSingleton<AnalysisSelectionPage>();
            builder.Services.AddSingleton<AnalysisSelectionViewModel>();

            builder.Services.AddSingleton<SettingsPage>();
            builder.Services.AddSingleton<SettingsViewModel>(sp =>
                new SettingsViewModel(
                    sp.GetRequiredService<SettingsService>(),
                    sp.GetRequiredService<AiModelService>(),
                    sp.GetRequiredService<ITtsService>(),
                    sp.GetRequiredService<BookLibrary>()));

            // Transient Pages (Created on demand)
            builder.Services.AddTransient<BatchAnalysisPage>();
            builder.Services.AddTransient<BatchAnalysisViewModel>();

            builder.Services.AddTransient<ChatPage>();
            builder.Services.AddTransient<ChatViewModel>();

            builder.Services.AddTransient<PersonalOrganizerPage>();
            builder.Services.AddTransient<PersonalOrganizerViewModel>();

            builder.Services.AddTransient<ConversationListPage>();
            builder.Services.AddTransient<ConversationListViewModel>();

            builder.Services.AddTransient<VoiceToTextPage>();
            builder.Services.AddTransient<VoiceRecordingViewModel>();

#if DEV_CONSOLE
            // On-device verification channel — a file-based command inbox under
            // Documents/devconsole. Flag-gated rather than DEBUG-gated so it can also exist in a
            // Release build, which is the only config Step 9's RTF measurement is valid on.
            builder.Services.AddSingleton<Services.DevConsole.DevConsoleService>();
#endif

            var app = builder.Build();

#if DEV_CONSOLE
            // Started after Build() so the service can resolve anything it needs lazily, and
            // before the first page exists — commands may legitimately arrive while the app is
            // still on its splash.
            app.Services.GetRequiredService<Services.DevConsole.DevConsoleService>().Start();
#endif

            return app;
        }

        /// <summary>
        /// Where the book library looks for pre-extracted corpora.
        ///
        /// Two directories, and both are deliberate. The app-private one always works and needs no
        /// permission, so an import done from inside the app has somewhere to land. The public
        /// Documents folder is what makes a book *loadable without the app's help* — a file manager
        /// or <c>adb push</c> can put a corpus there, which is how a book gets in before any import
        /// UI exists. It is the same folder batch analysis already reads, so it is already a place
        /// this app expects to find user files.
        ///
        /// Created up front, best-effort: a missing directory would present as "the library is empty"
        /// with no hint that the folder was never there.
        /// </summary>
        private static IReadOnlyList<string> ResolveBookDirectories()
        {
            var directories = new List<string>
            {
                Path.Combine(FileSystem.AppDataDirectory, "Books")
            };

#if ANDROID
            var publicDocuments = Android.OS.Environment
                .GetExternalStoragePublicDirectory(Android.OS.Environment.DirectoryDocuments)
                ?.AbsolutePath;

            if (!string.IsNullOrWhiteSpace(publicDocuments))
            {
                directories.Add(Path.Combine(publicDocuments, "Books"));
            }
#endif

            foreach (var directory in directories)
            {
                try
                {
                    Directory.CreateDirectory(directory);
                }
                catch (Exception ex)
                {
                    // Not fatal: the library simply finds nothing there. Worth saying out loud,
                    // because the symptom otherwise looks like a retrieval failure.
                    System.Diagnostics.Debug.WriteLine(
                        $"[BookLibrary] Could not create '{directory}': {ex.Message}");
                }
            }

            return directories;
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
