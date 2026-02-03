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

- [ ] Phase 1: Data Persistence Foundation
  - [ ] Task 1.1: Add SQLite packages
  - [ ] Task 1.2: Create data models
  - [ ] Task 1.3: Implement repository
  - [ ] Task 1.4: Write data layer tests
- [ ] Phase 2: Streaming Support
  - [ ] Task 2.1: Research streaming APIs
  - [ ] Task 2.2: Extend service for streaming
  - [ ] Task 2.3: Create streaming models
  - [ ] Task 2.4: Write streaming tests
- [ ] Phase 3: ViewModel Refactoring
  - [ ] Task 3.1: Create MessageViewModel
  - [ ] Task 3.2: Refactor ChatViewModel
  - [ ] Task 3.3: Create ConversationListViewModel
  - [ ] Task 3.4: Write ViewModel tests
- [ ] Phase 4: UI Implementation
  - [ ] Task 4.1: Design ChatPage UI
  - [ ] Task 4.2: Create MessageBubble control
  - [ ] Task 4.3: Create ConversationListPage
  - [ ] Task 4.4: Implement copy functionality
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
