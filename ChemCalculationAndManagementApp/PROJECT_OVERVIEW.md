# ChemCalculationAndManagementApp - Project Overview

## Project Type
.NET 9 MAUI cross-platform application targeting Android, iOS, Mac Catalyst, and Windows.
Single-project structure with XAML UI and C# code-behind/ViewModels.

## Purpose
A chemistry-focused calculation and management app with integrated AI chat, voice-to-text,
batch analysis, and Google Sheets/Drive connectivity. Functions as a lab or research
assistant tool combining chemical analysis workflows with LLM-powered conversation
and transcription.

## Key Features
- AI Chat: Full chat interface with conversation history, clipboard support, and multiple LLM backends
- Voice-to-Text: Multiple transcription engines (Chutes Whisper API, local Whisper CPU/GPU, Android WhisperCpp)
- Batch Analysis: Dedicated page/service for running chemical analyses in bulk
- Google Integration: Google Sheets v4 and Drive v3 APIs for data import/export
- Settings Management: Comprehensive settings page with configurable AI providers/models
- Local Database: SQLite via sqlite-net-pcl for persisting conversations and messages
- SkiaSharp Graphics: Custom rendering via SkiaSharp.Views.Maui.Controls

## Architecture
- MVVM pattern using CommunityToolkit.Mvvm
- Dependency injection via Microsoft.Extensions.DependencyInjection
- Services layer:
  - ApiService (Python backend on localhost:8001)
  - OpenRouterService (Chutes, ZAI, OpenRouter LLM providers)
  - AiModelService (model fetching)
  - GoogleSheetsService
  - BatchAnalysisService
  - TranscriptionRouterService (routes to appropriate Whisper backend)
- Data layer: DatabaseService + ChatRepository (SQLite-backed)
- Models: ChatMessage, Conversation, ConversationSummary, PhotoItem, TextMode, MessageRole
- SSL bypass configured for development (both Android and Windows handlers)

## Notable Dependencies
- CommunityToolkit.Mvvm 8.4.0
- Google.Apis (Auth, Drive.v3, Sheets.v4) 1.72.0
- Newtonsoft.Json 13.0.4
- Plugin.Maui.Audio 4.0.0 (audio recording)
- SkiaSharp.Views.Maui.Controls 2.88.9
- sqlite-net-pcl 1.9.172 + SQLitePCLRaw.bundle_green 2.1.10
- Whisper.net 1.8.0 (Windows-only, with native DLL references)
- Microsoft.Extensions.Http 9.0.7

## Pages
| Page | Description |
|------|-------------|
| MainPage | Landing/dashboard |
| ChatPage | AI conversation interface |
| ConversationListPage | Browse past conversations |
| AnalysisSelectionPage | Choose analysis type |
| BatchAnalysisPage | Run batch chemical analyses |
| VoiceToTextPage | Record and transcribe audio |
| SettingsPage | Configure providers, models, API keys |
| AppShell | Shell navigation container |

## Project Structure
```
ChemCalculationAndManagementApp/
├── APIServices/          # ApiService.cs (Python backend client)
├── Converters/           # XAML value converters
├── Data/                 # DatabaseService, ChatRepository
├── Models/               # ChatMessage, Conversation, PhotoItem, TextMode, MessageRole
├── Permissions/          # Platform permission declarations
├── Platforms/            # Platform-specific code (Android JNI/Java, Windows Whisper)
├── Properties/           # Assembly info
├── Resources/            # Fonts, Images, AppIcon, Splash, Raw assets
├── Services/             # Core services
│   ├── Audio/            # AudioRecorderService
│   ├── Transcription/    # Whisper backends (Chutes, Local CPU/GPU, Android Cpp)
│   ├── AiModelService.cs
│   ├── BatchAnalysisService.cs
│   ├── GoogleSheetsService.cs
│   ├── OpenRouterService.cs
│   ├── SettingsService.cs
│   └── ClipboardService.cs
├── ViewModels/           # MVVM view models
├── AnalysisSelectionPage.xaml/.cs
├── BatchAnalysisPage.xaml/.cs
├── ChatPage.xaml/.cs
├── ConversationListPage.xaml/.cs
├── MainPage.xaml/.cs
├── SettingsPage.xaml/.cs
├── VoiceToTextPage.xaml/.cs
├── AppShell.xaml/.cs
├── MauiProgram.cs        # DI container setup
└── ChemCalculationAndManagementApp.csproj
```

## Backend Integration
The app communicates with a Python backend at localhost:8001 (or 10.0.2.2:8001 for
Android emulator) via ApiService. It also makes direct calls to cloud APIs including
OpenRouter, Google Sheets/Drive, and Chutes Whisper.

## Target Frameworks
- net9.0-android (min SDK 21)
- net9.0-ios (min 15.0)
- net9.0-maccatalyst (min 15.0)
- net9.0-windows10.0.19041.0 (min 10.0.17763.0)
