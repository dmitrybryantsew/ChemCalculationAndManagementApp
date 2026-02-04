# Test Configuration Summary - Quick Reference

**Date:** February 4, 2026
**Status:** Investigation Complete - No Code Changes Made

---

## TL;DR

**Problem:** Tests fail to compile because `PhotoItem.cs` (with MAUI dependencies) is included via wildcard.

**Solution:** Exclude `PhotoItem.cs` from test compilation and run tests via Windows PowerShell.

**Time to Fix:** 5 minutes

---

## Quick Answers

### Should tests/projects be created in Visual Studio?
**NO** - Already correctly configured.

### Are libraries missing?
**NO** - All present on Windows (.NET 9.0.304).

### Do we need Windows dev tools under WSL?
**NO** - MAUI requires Windows; run tests via PowerShell from WSL.

### Can we use FileTools module?
**PARTIALLY** - Can build, but no test runner. Use `dotnet test` directly.

---

## Current Issue

```
error CS0246: The type or namespace name 'ImageSource' could not be found
```

**Location:** `ChemCalculationAndManagementApp.Tests/ChemCalculationAndManagementApp.Tests.csproj:31`

**Cause:** Wildcard includes `PhotoItem.cs` which contains MAUI dependencies.

**Problem File:** `Models/PhotoItem.cs`
```csharp
public ImageSource ImageSource { get; set; }  // MAUI type
ImageSource = ImageSource.FromFile(filePath);  // MAUI API
```

---

## The Fix (Future Work)

**File:** `ChemCalculationAndManagementApp.Tests/ChemCalculationAndManagementApp.Tests.csproj`

**Line 31 - Replace:**
```xml
<Compile Include="..\ChemCalculationAndManagementApp\Models\*.cs" Link="Models\%(Filename).cs" />
```

**With:**
```xml
<Compile Include="..\ChemCalculationAndManagementApp\Models\ChatMessage.cs" Link="Models\ChatMessage.cs" />
<Compile Include="..\ChemCalculationAndManagementApp\Models\Conversation.cs" Link="Models\Conversation.cs" />
<Compile Include="..\ChemCalculationAndManagementApp\Models\ConversationSummary.cs" Link="Models\ConversationSummary.cs" />
<Compile Include="..\ChemCalculationAndManagementApp\Models\MessageRole.cs" Link="Models\MessageRole.cs" />
<!-- PhotoItem.cs excluded - contains MAUI ImageSource dependency -->
```

---

## Running Tests (After Fix)

### From WSL (Recommended)
```bash
# Navigate to project
cd /mnt/c/Users/User/source/repos/ChemCalculationAndManagementApp

# Run tests
powershell.exe -Command "cd 'C:\Users\User\source\repos\ChemCalculationAndManagementApp'; dotnet test --logger 'console;verbosity=detailed'"
```

### Using FileTools (Build Only)
```bash
powershell.exe -Command "Import-Module FileTools; Invoke-CSharpBuild 'C:\Users\User\source\repos\ChemCalculationAndManagementApp'"
```

### From Windows PowerShell
```powershell
cd C:\Users\User\source\repos\ChemCalculationAndManagementApp
dotnet test
```

### From Visual Studio
1. Open `ChemCalculationAndManagementApp.sln`
2. Test Explorer > Run All

---

## Environment Status

| Component | Status | Notes |
|-----------|--------|-------|
| Windows .NET SDK | ✅ 9.0.304 | Fully configured |
| WSL .NET SDK | ❌ Not installed | Intentional - MAUI requires Windows |
| Test Libraries | ✅ All present | xUnit, Moq, FluentAssertions |
| FileTools Module | ✅ Available | `/mnt/c/Users/User/Documents/WindowsPowerShell/Modules/FileTools/` |
| PhotoItem.cs | ❌ MAUI dependency | Needs exclusion from tests |

---

## Architecture Notes

**Why Source File Compilation?**
```xml
<!-- Test project compiles source files directly -->
<Compile Include="..\ChemCalculationAndManagementApp\Models\*.cs" />

<!-- NOT using project reference -->
<!-- <ProjectReference Include="..\ChemCalculationAndManagementApp\ChemCalculationAndManagementApp.csproj" /> -->
```

**Benefits:**
- Avoids loading entire MAUI framework
- Tests only business logic, not UI
- Faster execution
- Platform-independent

**Trade-off:**
- Must explicitly exclude UI-dependent files
- Wildcard includes need careful management

---

## FileTools Module

**Location:** `C:\Users\User\Documents\WindowsPowerShell\Modules\FileTools\`

**Available Functions:**
- `Invoke-CSharpBuild` - Build C# projects (line 1462)
- `Invoke-MauiBuild` - Build MAUI projects (line 1116)

**Usage:**
```bash
powershell.exe -Command "Import-Module FileTools; Invoke-CSharpBuild 'C:\Users\User\source\repos\ChemCalculationAndManagementApp'"
```

**Note:** No test runner function - use `dotnet test` directly.

---

## Next Steps (When Ready to Fix)

1. ✅ Exclude PhotoItem.cs from test compilation (5 min)
2. ✅ Build tests to verify no errors
3. ✅ Run tests to verify they pass
4. ✅ Optional: Create run-tests.ps1 script

---

## What Does NOT Need To Be Done

- ❌ Install .NET SDK in WSL
- ❌ Recreate test projects in Visual Studio
- ❌ Install additional libraries
- ❌ Modify PhotoItem.cs (it's correct for main app)
- ❌ Change test architecture

---

**Full Report:** See `WSL_TEST_INVESTIGATION_REPORT.md` for detailed analysis.
