# Objective: Add AI Model Selection and Chat/Test Page

## Project Location
`/mnt/c/Users/User/source/repos/ChemCalculationAndManagementApp`

## Mission
Create a system to dynamically fetch and select AI models from providers (Z.AI and OpenRouter) with a Chat/Test page to verify models work.

## Current Status

### Phase 1: AiModelService ✅ (COMPLETE)
**File:** `Services\AiModelService.cs`

- Service exists with `AiModel` class and `ModelListResponse`
- Fallback lists for Z.AI (glm-4-plus, glm-4-0520, etc.) and OpenRouter (gemini, qwen, deepseek)
- `FetchZaiModels()` and `FetchOpenRouterModels()` methods
- Registered in `MauiProgram.cs`

### Phase 2: Chat & Test Page ❌ (NOT COMPLETE)
- **Create:** `ViewModels\ChatViewModel.cs`
- **Create:** `ChatPage.xaml`
- **Create:** `ChatPage.xaml.cs`
- **Register:** in `MauiProgram.cs`

### Phase 3: Navigation ❌ (NOT COMPLETE)
- **Update:** `AppShell.xaml` - Add FlyoutItem for Chat page

### Phase 4: Integration with Analysis ❌ (NOT COMPLETE)
- **Update:** `ViewModels\AnalysisSelectionViewModel.cs`
- Inject `AiModelService`
- Add `SelectedAiModel` property
- Load models and pass to `BatchAnalysisService`

## Tasks
- [x] Phase 2: Create ChatViewModel.cs ✅ COMMIT: 08e857c
- [ ] Phase 2: Create ChatPage.xaml and ChatPage.xaml.cs
- [ ] Phase 2: Register Chat page/viewmodel in MauiProgram.cs
- [ ] Phase 3: Add navigation to AppShell.xaml
- [ ] Phase 4: Integrate model selection in AnalysisSelectionViewModel

## Next Step
Implement Phase 2: Create ChatPage.xaml and ChatPage.xaml.cs
