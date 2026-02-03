# Chutes API Fix - Complete Solution Guide

## Problem Statement

The application receives a 404 error when attempting to use Chutes AI for chat completions:

```
[AI Request] URL: https://api.chutes.ai/chutes/2ff25e81-4586-5ec8-b892-3a6f342693d7/v1/chat/completions
Payload: {"model":"moonshotai/Kimi-K2.5-TEE","messages":[...],"max_tokens":2000}
Response: 404 {"detail":"No matching cord found!"}
```

**Note:** "Cord" is Chutes terminology for an HTTP API endpoint. The error means the URL path doesn't match a valid endpoint.

## Root Cause

The original code used an incorrect API endpoint format. The Chutes platform provides two separate APIs:

1. **Management API** (`api.chutes.ai`) - For listing and managing chutes (models)
   - Example: `https://api.chutes.ai/chutes/?include_public=true&limit=100`
   - This endpoint was working correctly

2. **LLM API** (`llm.chutes.ai`) - For actual chat completions
   - Example: `https://llm.chutes.ai/v1/chat/completions`
   - This is the endpoint that should be used

The error occurred because the code was trying to use the management API path structure for chat completions.

## The Fix

### Changes Made to OpenRouterService.cs

The fix has been implemented in the uncommitted changes to `OpenRouterService.cs`:

#### 1. URL Constant Changed

**Before:**
```csharp
private const string ChutesBaseUrlTemplate = "https://api.chutes.ai/chutes/{0}/v1/chat/completions";

// Usage:
string modelSlug = model.Replace("/", "-");
targetUrl = string.Format(ChutesBaseUrlTemplate, modelSlug);
```

**After:**
```csharp
private const string ChutesLlmApiUrl = "https://llm.chutes.ai/v1/chat/completions";

// Usage:
targetUrl = ChutesLlmApiUrl;
```

#### 2. Model Name Parsing

The `AiModelService` returns models in the format: `UUID|ModelName` (e.g., `2ff25e81-4586-5ec8-b892-3a6f342693d7|moonshotai/Kimi-K2.5-TEE`)

**Before:**
```csharp
// The UUID was incorrectly used to construct the URL
string modelSlug = model.Replace("/", "-");
targetUrl = string.Format(ChutesBaseUrlTemplate, modelSlug);
```

**After:**
```csharp
// Extract the model name from the UUID|Name format
// The UUID is NOT used in the URL
string actualModelName = model;
if (model.Contains("|"))
{
    var parts = model.Split('|');
    actualModelName = parts[1]; // Use just the model name
}
targetUrl = ChutesLlmApiUrl;

// Use actualModelName in the request payload
var requestPayload = new ChatRequest
{
    Model = actualModelName,  // e.g., "moonshotai/Kimi-K2.5-TEE"
    // ...
};
```

### Important Notes

1. **No Prefix Required:** When calling `llm.chutes.ai` directly, use the Hugging Face model name directly. Do NOT add the `chutes/` prefix.

2. **The `chutes/` prefix is ONLY for LiteLLM proxy:** If you're using LiteLLM as a proxy server, you would use `chutes/model-name`, but for direct API calls to `llm.chutes.ai`, use the model name as-is.

3. **UUID is not used in URL:** The UUID from the model list is only used for identification. The centralized `llm.chutes.ai` endpoint routes requests based on the model name in the payload.

## Verification

### Test Classes Available

The following test classes have been created to verify the fix:

1. **ChutesApiTest.cs** - Basic test class with correct API usage
2. **ChutesLlmTest.cs** - Comprehensive test with multiple model formats
3. **ChutesWorkingTest.cs** - Demonstrates working implementation
4. **ChutesApiSolutionTest.cs** - Tests both centralized and deployment-specific endpoints
5. **ChutesVerificationTest.cs** - Final verification comparing old vs new implementation

### How to Test

#### Option 1: Using the Test Classes Directly

```csharp
// Quick verification test
var test = new ChutesLlmTest();
var result = await test.QuickTest("your-api-key", "moonshotai/Kimi-K2.5-TEE");
System.Diagnostics.Debug.WriteLine(result);

// Comprehensive test
var comprehensive = await test.TestAllModelFormatsAsync(
    "your-api-key",
    "moonshotai/Kimi-K2.5-TEE",
    "Tell me about yourself"
);
System.Diagnostics.Debug.WriteLine(comprehensive);
```

#### Option 2: Testing from the App UI

1. **Rebuild the application** with the updated `OpenRouterService.cs`
2. Run the application
3. Go to Settings and select "Chutes" as the AI provider
4. Enter your Chutes API key
5. Go to Chat page and load models
6. Select a model (e.g., "moonshotai/Kimi-K2.5-TEE")
7. Send a message like "tell me about yourself"
8. The AI should respond correctly

#### Option 3: Running from Visual Studio Debugger

1. Set breakpoints in `OpenRouterService.cs`:
   - Line 62 (where `targetUrl = ChutesLlmApiUrl;` is set)
   - Line 113 (where the debug log shows the URL and payload)
2. Run the application in debug mode
3. Send a chat message
4. Verify the URL in the debug output is `https://llm.chutes.ai/v1/chat/completions`
5. Verify the model in the payload is the model name without prefix

## Expected Behavior After Fix

### Debug Output Should Show:
```
[AI Request] URL: https://llm.chutes.ai/v1/chat/completions
Payload: {"model":"moonshotai/Kimi-K2.5-TEE","messages":[...],"max_tokens":2000}
Response: 200 OK
```

### AI Response Should Work:
```
"I am Kimi, an AI assistant developed by Moonshot AI. I'm designed to help you..."
```

## Files Modified

1. **ChemCalculationAndManagementApp/Services/OpenRouterService.cs**
   - Changed URL from decentralized subdomain format to centralized LLM endpoint
   - Updated `AnalyzeImageAsync` method
   - Updated `GenerateTextAsync` method
   - Added model name parsing for UUID|Name format

2. **ChemCalculationAndManagementApp/Services/AiModelService.cs**
   - Already correctly returns models in UUID|Name format
   - No changes needed

3. **Test Classes Added:**
   - ChutesApiTest.cs
   - ChutesLlmTest.cs
   - ChutesWorkingTest.cs
   - ChutesApiSolutionTest.cs
   - ChutesVerificationTest.cs
   - ChutesCorrectFormatTest.cs

## Next Steps

1. **Build the application** to compile the updated code
2. **Test with a real API key** using the Chat page
3. **Verify the fix** by checking:
   - URL in debug output is `https://llm.chutes.ai/v1/chat/completions`
   - Model name in payload has no prefix
   - AI responds correctly
4. **Commit the changes** once verified working

## Troubleshooting

### Error: "No matching cord found!"
- **Cause:** Still using old URL format
- **Solution:** Rebuild application with updated code

### Error: 401 Unauthorized
- **Cause:** Invalid API key
- **Solution:** Verify API key in Settings

### Error: Model not found
- **Cause:** Incorrect model name format
- **Solution:** Use model name directly without `chutes/` prefix

### Error: Network connection failed
- **Cause:** Network or SSL issues
- **Solution:** Check internet connection and SSL configuration in HttpClient

## References

- [Chutes LLM Chat Documentation](https://chutes.ai/docs/examples/llm-chat)
- [LiteLLM Chutes Provider](https://docs.litellm.ai/docs/providers/chutes)
- Base URL: `https://llm.chutes.ai/v1/`
- Endpoint: `https://llm.chutes.ai/v1/chat/completions`
- Model format: Direct HuggingFace model names (e.g., `meta-llama/Llama-3.1-70B-Instruct`)

## Summary

| Aspect | Old (Incorrect) | New (Correct) |
|--------|-----------------|---------------|
| URL | `https://api.chutes.ai/chutes/{UUID}/v1/chat/completions` | `https://llm.chutes.ai/v1/chat/completions` |
| Model in Payload | `moonshotai/Kimi-K2.5-TEE` | `moonshotai/Kimi-K2.5-TEE` (same) |
| UUID Usage | Used in URL path | Not used in URL |
| Prefix | None | None (chutes/ is only for LiteLLM) |
| Result | 404 Error | 200 OK + AI Response |

---

**Status:** Fix implemented in code, pending rebuild and testing.
