# Chutes API Fix - Testing Notes

## Summary of Changes

The Chutes API integration has been fixed. The issue was that the code was using the `chutes/` prefix on model names when calling the `llm.chutes.ai` endpoint directly, which is incorrect.

### What Was Fixed

**Problem:**
- The code was using: `actualModelName = $"chutes/{parts[1]}";`
- This caused the API to receive model names like `chutes/moonshotai/Kimi-K2.5-TEE`

**Solution:**
- Changed to: `actualModelName = parts[1];`
- Now the API receives clean model names like `moonshotai/Kimi-K2.5-TEE`

### Files Modified

1. **OpenRouterService.cs** - Removed the `chutes/` prefix in both `AnalyzeImageAsync` and `GenerateTextAsync` methods
2. **CHUTES_API_FIX_SUMMARY.md** - Updated documentation with the correct format
3. **ChutesCorrectFormatTest.cs** (NEW) - Test class to verify the correct format

## How to Test

### Manual Testing

1. Build and run the application
2. Go to Settings and select "Chutes" as the AI provider
3. Enter your Chutes API key
4. Select a model from the dropdown (e.g., "moonshotai/Kimi-K2.5-TEE")
5. Try a text chat or image analysis
6. The API should now respond successfully

### Using the Test Class

You can use the new `ChutesCorrectFormatTest` class to verify the fix:

```csharp
var test = new ChutesCorrectFormatTest();

// Test with your actual API key and model name
var result = await test.RunComparisonTestAsync(
    "your-chutes-api-key",
    "meta-llama/Llama-3.1-70B-Instruct"
);

Console.WriteLine(result);
```

This will test both formats (with and without the `chutes/` prefix) and show you which one works.

## Expected Behavior

**Before the fix:**
- API Request URL: `https://llm.chutes.ai/v1/chat/completions`
- Payload Model: `chutes/moonshotai/Kimi-K2.5-TEE`
- Result: 404 Error - "No matching cord found!"

**After the fix:**
- API Request URL: `https://llm.chutes.ai/v1/chat/completions`
- Payload Model: `moonshotai/Kimi-K2.5-TEE`
- Result: Success - Model responds with generated text

## Reference Documentation

- [Chutes LLM Chat Documentation](https://chutes.ai/docs/examples/llm-chat)
- [LiteLLM Chutes Provider](https://docs.litellm.ai/docs/providers/chutes)

**Key Point:** The `chutes/` prefix shown in LiteLLM docs is ONLY for use with the LiteLLM proxy server. When calling `llm.chutes.ai` directly, use the raw Hugging Face model name without any prefix.
