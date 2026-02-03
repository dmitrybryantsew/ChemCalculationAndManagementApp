# Scratchpad - Chat Enhancement Implementation

## Objective
Create enhanced chat functionality for "AI Chat & Test" navigation menu with:
1. Conversation-style chat UI (user prompts + model answers as separate bubbles)
2. Persistent chat storage (auto-save conversations)
3. Manual chat deletion
4. Streaming text generation
5. Thinking/reasoning display when model supports it
6. Copy text functionality (right-click menu: copy as text or Markdown)
7. TDD approach with high-quality, clean architecture

## Current Understanding

### Existing Codebase
- **.NET MAUI** app with MVVM pattern (CommunityToolkit.Mvvm)
- **ChatPage.xaml** has single ResponseText field - not conversation-style
- **ChatViewModel** handles model selection and message sending
- **OpenRouterService** supports OpenRouter, Z.AI, and Chutes providers
- **Storage**: Only MAUI Preferences for settings - no chat persistence
- **Tests**: Minimal - only Chutes API integration tests

### Key Files
- `ChatPage.xaml` - Current UI (needs refactoring)
- `ChatViewModel.cs` - Current VM (needs major refactoring)
- `OpenRouterService.cs` - AI service (needs streaming support)
- `OpenRouterModels.cs` - Request/Response models
- `Services/SettingsService.cs` - Settings management
- `MauiProgram.cs` - DI configuration

## Implementation Plan Created

Created comprehensive `plan.md` with 6 phases:
1. Data Persistence Foundation (SQLite + Repository)
2. Streaming Support (SSE parsing)
3. ViewModel Refactoring (MessageViewModel, conversation management)
4. UI Implementation (MessageBubble, ConversationListPage)
5. Integration & Testing
6. Polish & Documentation

## Progress

### Phase 1: Data Persistence Foundation ✅ COMPLETE

- [x] Task 1.1: Add SQLite packages to project
  - Added `sqlite-net-pcl` (v1.9.172)
  - Added `SQLitePCLRaw.bundle_green` (v2.1.10)

- [x] Task 1.2: Create data models
  - `ChatMessage.cs` - Message entity with role, content, thinking, image support
  - `MessageRole.cs` - Enum (User, Assistant, System)
  - `Conversation.cs` - Conversation entity with metadata
  - `ConversationSummary.cs` - Lightweight DTO for conversation list

- [x] Task 1.3: Implement repository pattern
  - `IChatRepository.cs` - Repository interface with full CRUD
  - `DatabaseService.cs` - SQLite initialization and connection management
  - `ChatRepository.cs` - Full implementation with error handling

- [x] Task 1.4: Write data layer tests
  - `ChatRepositoryTests.cs` - Comprehensive test coverage:
    - Conversation creation, update, deletion
    - Message operations (add, update, delete)
    - Image data storage
    - Thinking content preservation
    - Search functionality
    - Conversation summaries with sorting

### Next Phase: Phase 2 - Streaming Support

## Files Created This Iteration

### Models
- `ChemCalculationAndManagementApp/Models/ChatMessage.cs`
- `ChemCalculationAndManagementApp/Models/MessageRole.cs`
- `ChemCalculationAndManagementApp/Models/Conversation.cs`
- `ChemCalculationAndManagementApp/Models/ConversationSummary.cs`

### Data Layer
- `ChemCalculationAndManagementApp/Data/IChatRepository.cs`
- `ChemCalculationAndManagementApp/Data/DatabaseService.cs`
- `ChemCalculationAndManagementApp/Data/ChatRepository.cs`

### Tests
- `ChemCalculationAndManagementApp.Tests/Data/ChatRepositoryTests.cs`

### Project Files Modified
- `ChemCalculationAndManagementApp.csproj` - Added SQLite packages
- `ChemCalculationAndManagementApp.Tests.csproj` - Added SQLite test packages

## Technical Notes

### Architecture Patterns Used
- **Repository pattern** - Clean data access abstraction
- **DTO pattern** - ConversationSummary for performance optimization
- **Async/Await** - All database operations are async
- **Error handling** - Try-catch with Debug logging in all repository methods
- **SQLite attributes** - PrimaryKey, AutoIncrement, Indexed, MaxLength, Ignore

### Key Design Decisions
1. **Message.ConversationId indexed** - Fast message lookups per conversation
2. **Conversation.MessageCount cached** - Avoid COUNT queries for list view
3. **Conversation.Messages not persisted** - Loaded separately to avoid circular dependencies
4. **ImageDataUrl stored in ChatMessage** - Vision support with max 2MB storage
5. **ThinkingContent separate from Content** - Can display collapsed or separately

## Next Steps

Ready to proceed with **Phase 2: Streaming Support**:
- Research OpenRouter SSE format for streaming responses
- Create streaming models (StreamChunk, StreamDelta)
- Extend OpenRouterService with `GenerateTextStreamAsync`
- Write tests for streaming chunk parsing
