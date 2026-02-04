# Chat Enhancement Implementation Plan

## Objective
Create enhanced chat functionality for the "AI Chat & Test" navigation menu with the following features:
1. **Conversation-style chat UI** - User prompts and model answers displayed as separate message bubbles
2. **Persistent chat storage** - Conversations automatically saved in app storage
3. **Manual chat deletion** - Users can delete conversations
4. **Streaming text generation** - Real-time token-by-token display of model responses
5. **Thinking/reasoning display** - Show model thinking process when supported (e.g., "thought" field in responses)
6. **Copy text functionality** - Right-click context menu on messages to copy as text or Markdown
7. **TDD approach** - Tests for all important components

## Current State Analysis

### Existing Infrastructure
- **Framework**: .NET MAUI with MVVM (CommunityToolkit.Mvvm)
- **Chat Page**: ChatPage.xaml + ChatViewModel.cs
- **AI Service**: OpenRouterService.cs supporting OpenRouter, Z.AI, and Chutes providers
- **Data Models**: OpenRouterModels.cs with ChatRequest, ChatResponse, etc.
- **Storage**: SettingsService using MAUI Preferences (key-value only)

### Current Limitations
1. Single ResponseText field - not a conversation history
2. No persistent storage of conversations
3. No streaming support (blocking API calls)
4. No thinking/reasoning display
5. No copy functionality
6. No conversation management (delete, export, etc.)
7. Tests are minimal (only Chutes API integration tests)

## Architecture Design

### Data Layer
```
Models/
├── ChatMessage.cs           - Message entity (role, content, timestamp, thinking)
├── Conversation.cs          - Conversation entity (id, title, created, updated, messages)
├── ConversationSummary.cs   - DTO for conversation list display
└── MessageRole.cs           - Enum: User, Assistant, System

Data/
├── IChatRepository.cs       - Repository interface
├── ChatRepository.cs        - SQLite implementation
└── DatabaseService.cs       - SQLite database initialization
```

### Service Layer
```
Services/
├── OpenRouterService.cs     - EXTEND: Add streaming support
├── IStreamingChatService.cs - New: Interface for streaming operations
└── ChatExportService.cs     - New: Export conversations (JSON, markdown)
```

### ViewModel Layer
```
ViewModels/
├── ChatViewModel.cs         - REFACTOR: Support conversation history
├── ConversationListViewModel.cs - New: Manage conversations
└── MessageViewModel.cs      - New: Individual message with copy commands
```

### View Layer
```
Views/ (rename from Pages)
├── ChatPage.xaml            - REFACTOR: Conversation-style UI
├── ConversationListPage.xaml - New: Sidebar or separate page for history
└── MessageBubble.xaml       - New: Reusable message component
```

## Implementation Tasks

### Phase 1: Data Persistence Foundation
**Task 1.1**: Add SQLite NuGet packages
- `Microsoft.Data.Sqlite` for database
- `sqlite-net-pcl` for ORM (simpler than raw SQLite)

**Task 1.2**: Create data models
- `ChatMessage` with fields: Id, ConversationId, Role, Content, ThinkingContent, Timestamp, TokenCount
- `Conversation` with fields: Id, Title, ModelUsed, Provider, CreatedAt, UpdatedAt, MessageCount

**Task 1.3**: Implement repository pattern
- `IChatRepository` interface
- `ChatRepository` with CRUD operations
- `DatabaseService` for SQLite initialization

**Task 1.4**: Write tests for data layer
- Test conversation creation
- Test message appending
- Test conversation deletion
- Test SQLite operations

### Phase 2: Streaming Support
**Task 2.1**: Research streaming API format
- OpenRouter streaming: Server-Sent Events (SSE)
- Z.AI streaming: Need to research
- Chutes streaming: Need to research
- Common format: OpenAI-compatible streaming chunks

**Task 2.2**: Extend OpenRouterService
- Add `GenerateTextStreamAsync()` method
- Return `IAsyncEnumerable<StreamChunk>`
- Handle SSE parsing

**Task 2.3**: Create streaming models
- `StreamChunk` model: delta, finish_reason, etc.
- Handle "thinking" field if present

**Task 2.4**: Write tests for streaming
- Test chunk parsing
- Test error handling during stream
- Test cancellation

### Phase 3: ViewModel Refactoring
**Task 3.1**: Create MessageViewModel
- Properties: Content, Role, IsStreaming, ThinkingContent
- Commands: CopyAsText, CopyAsMarkdown, Delete

**Task 3.2**: Refactor ChatViewModel
- Replace `ResponseText` with `ObservableCollection<MessageViewModel>`
- Add conversation management (load, save, new, delete)
- Support streaming message updates
- Handle thinking display

**Task 3.3**: Create ConversationListViewModel
- Load all conversations
- Commands: Select, Delete, New, Search

**Task 3.4**: Write ViewModel tests
- Test message appending
- Test conversation state management
- Test streaming UI updates

### Phase 4: UI Implementation
**Task 4.1**: Design ChatPage UI
- Left sidebar: Conversation list (collapsible)
- Main area: Chat messages (scrollable)
- Bottom: Input area (text box, image picker, send button)
- Message bubbles: Different styles for user/assistant

**Task 4.2**: Create MessageBubble control
- User message: Right-aligned, blue background
- Assistant message: Left-aligned, gray background
- Thinking indicator: Collapsible "Thinking..." section
- Copy menu: Three dots button with context menu

**Task 4.3**: Create ConversationListPage
- List view of conversations
- Swipe-to-delete or context menu
- Search/filter functionality

**Task 4.4**: Implement copy functionality
- Text mode: Plain text copy
- Markdown mode: Preserve formatting
- Platform-specific clipboard handling

### Phase 5: Integration & Testing
**Task 5.1**: Wire up dependency injection
- Register repository in MauiProgram.cs
- Register new ViewModels

**Task 5.2**: End-to-end testing
- Test full conversation flow
- Test streaming display
- Test persistence across app restarts
- Test thinking display

**Task 5.3**: UI/UX refinement
- Loading states
- Error messages
- Empty states
- Performance optimization (virtualization for long conversations)

### Phase 6: Polish & Documentation
**Task 6.1**: Add tests for TDD compliance
- Unit tests for ViewModels (80%+ coverage)
- Integration tests for Repository
- UI tests (if using UI testing framework)

**Task 6.2**: Documentation
- Update README with new features
- Add inline code comments
- Create user guide for chat features

## Technical Decisions

### Why SQLite?
- Built-in support across all MAUI platforms
- No external server required
- Efficient for local chat storage
- Supports complex queries (filter, search)

### Why sqlite-net-pcl?
- Simple ORM that works well with MAUI
- Less boilerplate than raw ADO.NET
- Good performance for chat-sized data

### Why ObservableCollection for messages?
- Automatic UI updates when messages arrive
- Built-in support for data binding
- Efficient for streaming scenarios

### Why MessageBubble as separate control?
- Reusable across chat and history views
- Easier to style and test
- Cleaner separation of concerns

## Progress Tracking

- [x] Phase 1: Data Persistence Foundation
  - [x] Task 1.1: Add SQLite packages
  - [x] Task 1.2: Create data models
  - [x] Task 1.3: Implement repository
  - [x] Task 1.4: Write data layer tests
- [x] Phase 2: Streaming Support
  - [x] Task 2.1: Research streaming APIs
  - [x] Task 2.2: Extend service for streaming
  - [x] Task 2.3: Create streaming models
  - [x] Task 2.4: Write streaming tests
- [x] Phase 3: ViewModel Refactoring
  - [x] Task 3.1: Create MessageViewModel
  - [x] Task 3.2: Refactor ChatViewModel
  - [x] Task 3.3: Create ConversationListViewModel
  - [x] Task 3.4: Write ViewModel tests
  - [x] **Task 3.5: Fix Compilation Errors** (2026-02-04)
    - Fixed ConversationListViewModel.NewConversationAsync - CreateConversationAsync returns int, not Conversation
    - Fixed ChatViewModel - Added IClipboardService dependency injection
    - Fixed ChatViewModel - Updated all MessageViewModel constructor calls to include IClipboardService
    - Fixed ChatViewModel - Updated StreamResult property names (IsError→Error, ErrorMessage→Error, IsDone→IsComplete)
    - Fixed ChatViewModel.NewConversation - Handle int return type from CreateConversationAsync
    - Added fallback to non-streaming for image messages (streaming doesn't support images yet)
    - **Build Status:** 0 errors, all tests compile successfully
- [x] Phase 4: UI Implementation (COMPLETE - 2026-02-04)
  - [x] Task 4.1: Design ChatPage UI (2026-02-04)
    - Created conversation-style message bubbles UI
    - User messages: Blue, right-aligned (#007AFF)
    - Assistant messages: Gray, left-aligned (#E5E5EA)
    - System messages: Yellow, centered (#FFEB3B)
    - Empty state with helpful messaging
    - Responsive input area with image preview
  - [x] Task 4.2: Create MessageBubble control (2026-02-04)
    - Implemented as DataTemplate within ChatPage.xaml
    - User template: Shows "You", timestamp, image, content, copy menu
    - Assistant template: Shows "AI", timestamp, streaming indicator, thinking section (collapsible), content, copy menu
    - System template: Shows centered system messages
    - Copy menu with "Copy as Text" and "Copy as Markdown" options
  - [x] Task 4.3: Create MessageTemplateSelector (2026-02-04)
    - DataTemplateSelector that chooses appropriate template based on MessageRole
  - [x] Task 4.4: Create supporting converters (2026-02-04)
    - BoolToArrowConverter - Shows ▼ for expanded, ▶ for collapsed
    - NotNullConverter - Converts non-null to true for visibility
  - [x] Task 4.5: Implement copy functionality (2026-02-04)
    - CopyAsTextAsync command in MessageViewModel
    - CopyAsMarkdownAsync command in MessageViewModel
    - ToggleMenu command for showing/hiding copy options
  - [x] Task 4.6: Add ClearImage command (2026-02-04)
    - Added to ChatViewModel for removing selected images
  - [x] Task 4.7: Register ClipboardService in DI (2026-02-04)
    - Added IClipboardService registration in MauiProgram.cs
  - [x] Task 4.8: Create ConversationListPage (2026-02-04) ✅ COMPLETE
    - Created full conversation history page UI
    - List view with search functionality
    - Delete button for each conversation
    - New chat button for creating fresh conversations
    - Empty state with helpful messaging
    - Loading overlay with busy indicator
    - Bottom status bar showing conversation count
    - Event-based communication with ChatPage
    - Registered in DI and AppShell routes
- [ ] Phase 5: Integration & Testing
  - [ ] Task 5.1: Wire up DI
  - [ ] Task 5.2: End-to-end testing
  - [ ] Task 5.3: UI/UX refinement
- [ ] Phase 6: Polish & Documentation
  - [ ] Task 6.1: TDD compliance tests
  - [ ] Task 6.2: Documentation

## Risks & Mitigations

### Risk 1: Streaming format differences across providers
**Mitigation**: Create abstraction layer that normalizes streaming responses

### Risk 2: MAUI SQLite platform differences
**Mitigation**: Use sqlite-net-pcl which handles platform specifics

### Risk 3: UI performance with long conversations
**Mitigation**: Use collection virtualization and limit loaded messages

### Risk 4: Copy functionality platform differences
**Mitigation**: Use MAUI's Clipboard API with platform-specific fallbacks

## Notes
- Always read this plan before continuing work
- Update progress tracking as tasks complete
- Create memories for architectural decisions and patterns discovered
