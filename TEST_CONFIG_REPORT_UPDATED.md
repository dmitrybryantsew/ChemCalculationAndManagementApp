# Test Configuration Investigation Report - Updated

**Date:** 2026-02-04
**Project:** ChemCalculationAndManagementApp
**Environment:** WSL2 Ubuntu on Windows 11
**Report Type:** Investigation and Analysis (No Code Changes)

---

## Executive Summary

**Question:** Why are tests failing to run in the WSL environment?

**Answer:** Tests fail due to **two environmental factors**:

1. **.NET SDK is not installed in WSL** (by design - MAUI requires Windows)
2. **PhotoItem.cs contains MAUI dependencies** that are incompatible with unit tests

**Resolution:**
- Use **Windows PowerShell** to run tests (works correctly)
- **Exclude PhotoItem.cs** from test compilation (5-minute fix)
- **No need** to install .NET SDK in WSL or recreate test projects

---

## Investigation Questions Answered

### Q1: Should tests/projects be created in Visual Studio?

**Answer: NO - Tests are already correctly configured.**

**Evidence:**
- Test project exists at proper location: `ChemCalculationAndManagementApp.Tests/`
- Has correct test framework references:
  - xUnit 2.9.3 (testing framework)
  - Moq 4.20.70 (mocking library)
  - FluentAssertions 6.12.0 (assertion library)
  - Microsoft.NET.Test.Sdk 17.12.0 (test SDK)
- Uses source file compilation (intentional design for MAUI projects)
- Contains proper test files:
  - `Data/ChatRepositoryTests.cs`
  - `Services/OpenRouterServiceStreamingTests.cs`
  - `Services/OpenRouterStreamModelsTests.cs`

**Test Project Structure:**
```
ChemCalculationAndManagementApp.Tests/
├── ChemCalculationAndManagementApp.Tests.csproj  [Properly configured]
├── Data/
│   └── ChatRepositoryTests.cs                    [Exists]
└── Services/
    ├── OpenRouterServiceStreamingTests.cs       [Exists]
    └── OpenRouterStreamModelsTests.cs           [Exists]
```

**Conclusion:** Tests were created correctly. No recreation needed in Visual Studio.

---

### Q2: Are libraries missing?

**Answer: NO - All required libraries are installed on Windows.**

**Windows Environment (.NET 9.0.304 installed):**

| Library | Version | Purpose |
|---------|---------|---------|
| Microsoft.NET.Test.Sdk | 17.12.0 | Test SDK |
| xunit | 2.9.3 | Testing framework |
| xunit.runner.visualstudio | 2.8.2 | Visual Studio test runner |
| Moq | 4.20.70 | Mocking framework |
| FluentAssertions | 6.12.0 | Fluent assertions |
| sqlite-net-pcl | 1.9.172 | SQLite database |
| SQLitePCLRaw.bundle_green | 2.1.10 | SQLite raw implementation |

**WSL Environment:**
```
Platform: Linux (WSL2 - Ubuntu)
.NET SDK: NOT INSTALLED
Reason: MAUI development requires Windows
```

**Conclusion:** All libraries are correctly installed on Windows. WSL doesn't need .NET SDK for this workflow.

---

### Q3: Do we need Windows dev tools under WSL?

**Answer: NO - Do NOT install .NET SDK in WSL.**

**Reasoning:**

1. **MAUI is Windows-only**
   - .NET MAUI requires Windows build tools
   - WSL cannot build Windows MAUI applications
   - Even with .NET SDK in WSL, MAUI won't work

2. **Development workflow is already correct**
   - Edit files in WSL (using preferred tools)
   - Run .NET commands via Windows PowerShell
   - Keep .NET SDK on Windows only

3. **Installing .NET in WSL would be:**
   - ❌ Unnecessary duplication
   - ❌ Maintenance overhead
   - ❌ Still unable to build MAUI apps
   - ❌ Confusing for future development

**Recommended Approach:**
- ✅ Use Windows for MAUI development
- ✅ Run tests via Windows PowerShell from WSL
- ✅ Keep .NET SDK on Windows only

---

### Q4: Can we create a PowerShell script to run tests?

**Answer: YES - Multiple options available.**

#### Option A: Use FileTools Module (Recommended - Already Available)

The FileTools module exists at: `/mnt/c/Users/User/Documents/WindowsPowerShell/Modules/FileTools/`

**Available Functions:**
```powershell
Invoke-CSharpBuild       # Build C# projects
Invoke-MauiBuild         # Build MAUI projects
Start-MauiApp            # Start MAUI applications
```

**Usage from WSL:**
```bash
# Build the project
powershell.exe -Command "Import-Module FileTools; Invoke-CSharpBuild 'C:\Users\User\source\repos\ChemCalculationAndManagementApp'"

# Run tests
powershell.exe -Command "Import-Module FileTools; cd 'C:\Users\User\source\repos\ChemCalculationAndManagementApp'; dotnet test"
```

**Advantages:**
- ✅ Already installed
- ✅ No additional files needed
- ✅ Consistent with existing workflow

#### Option B: Create Custom Test Script

**File:** `run-tests.ps1` in project root

```powershell
param(
    [string]$Configuration = "Debug",
    [string]$Logger = "console;verbosity=detailed"
)

$ErrorActionPreference = "Stop"
$projectRoot = "C:\Users\User\source\repos\ChemCalculationAndManagementApp"
$testProject = "ChemCalculationAndManagementApp.Tests\ChemCalculationAndManagementApp.Tests.csproj"

Write-Host "====================================" -ForegroundColor Cyan
Write-Host "Running Tests" -ForegroundColor Cyan
Write-Host "Configuration: $Configuration" -ForegroundColor Cyan
Write-Host "====================================" -ForegroundColor Cyan

Push-Location $projectRoot
try {
    dotnet test $testProject -c $Configuration --logger $Logger
    $exitCode = $LASTEXITCODE
} finally {
    Pop-Location
}

if ($exitCode -eq 0) {
    Write-Host "Tests passed!" -ForegroundColor Green
} else {
    Write-Host "Tests failed!" -ForegroundColor Red
}

exit $exitCode
```

**Usage from WSL:**
```bash
powershell.exe -ExecutionPolicy Bypass -File "/mnt/c/Users/User/source/repos/ChemCalculationAndManagementApp/run-tests.ps1"
```

**Usage with parameters:**
```bash
powershell.exe -ExecutionPolicy Bypass -File "/mnt/c/Users/User/source/repos/ChemCalculationAndManagementApp/run-tests.ps1" -Configuration Release
```

---

## The Real Problem: PhotoItem.cs Compilation Error

### Current Error

When attempting to build/run tests from Windows PowerShell:

```
C:\Users\User\source\repos\ChemCalculationAndManagementApp\ChemCalculationAndManagementApp\Models\PhotoItem.cs(5,16):
error CS0246: The type or namespace name 'ImageSource' could not be found
```

### Root Cause Analysis

**Test Project Configuration (Line 31):**
```xml
<Compile Include="..\ChemCalculationAndManagementApp\Models\*.cs" Link="Models\%(Filename).cs" />
```

**Problem:** The wildcard `*.cs` includes ALL model files, including `PhotoItem.cs` which contains:

```csharp
namespace ChemCalculationAndManagementApp.Models
{
    public class PhotoItem
    {
        public ImageSource ImageSource { get; set; }  // ❌ MAUI type
        public string FilePath { get; set; }

        public PhotoItem(string filePath)
        {
            FilePath = filePath;
            ImageSource = ImageSource.FromFile(filePath);  // ❌ MAUI static method
        }
    }
}
```

**Why This Fails:**
- `ImageSource` is from `Microsoft.Maui.Controls` namespace
- This is a UI framework type, not available in test project
- The test project intentionally avoids MAUI dependencies

### Models Directory Contents

```
ChemCalculationAndManagementApp/Models/
├── ChatMessage.cs           ✅ Needed for tests
├── Conversation.cs          ✅ Needed for tests
├── ConversationSummary.cs   ✅ Needed for tests
├── MessageRole.cs           ✅ Needed for tests
└── PhotoItem.cs             ❌ MAUI dependency - should be excluded
```

---

## Why Source File Compilation?

The test project uses **source file compilation** instead of project reference:

**Current approach:**
```xml
<Compile Include="..\ChemCalculationAndManagementApp\Models\*.cs" />
<Compile Include="..\ChemCalculationAndManagementApp\Data\*.cs" />
<Compile Include="..\ChemCalculationAndManagementApp\Services\OpenRouter*.cs" />
```

**Not using:**
```xml
<ProjectReference Include="..\ChemCalculationAndManagementApp\ChemCalculationAndManagementApp.csproj" />
```

**Reasons for This Design:**

1. **Avoid MAUI Assembly Loading**
   - Project reference would load entire MAUI framework
   - Requires Windows App SDK Runtime
   - Makes tests dependent on UI framework

2. **Test Purity**
   - Tests only include business logic files
   - No UI dependencies in unit tests
   - Faster test execution

3. **Explicit Dependencies**
   - Clear about what's being tested
   - Accidental inclusion of UI files is caught early

4. **Platform Independence**
   - Test project theoretically can run on non-Windows
   - Business logic separated from UI framework

**This is a standard pattern for MAUI testing.**

---

## Visual Studio Integration

### Running Tests in Visual Studio

**Steps:**
1. Open `ChemCalculationAndManagementApp.sln` in Visual Studio 2022
2. Open **Test Explorer** (Test > Test Explorer)
3. Tests appear automatically
4. Click **Run All** to execute

**Advantages:**
- ✅ Visual Studio uses Windows .NET SDK
- ✅ No additional configuration needed
- ✅ Good UI for test results
- ✅ Debugging support

**Note:** The test project may need to be uncommented in the solution file after fixing PhotoItem.cs issue.

### Visual Studio Requirements

- Visual Studio 2022 with **.NET MAUI** workload
- OR Windows App SDK Runtime (minimum)

**Download Windows App SDK Runtime:**
https://aka.ms/windowsappsdk/1.6/latest/windowsappruntimeinstall-x64.exe

---

## WSL vs Windows Development

### WSL Environment (Current)

**Good for:**
- ✅ File editing with preferred tools
- ✅ Git operations
- ✅ General development
- ✅ Running PowerShell commands
- ✅ Shell scripting

**Not suitable for:**
- ❌ MAUI app building (requires Windows)
- ❌ Direct .NET CLI commands (no .NET SDK)
- ❌ Running MAUI applications

### Windows Environment (Required for MAUI)

**Required for:**
- ✅ MAUI app development
- ✅ .NET CLI commands (dotnet build/test/etc.)
- ✅ Building and testing
- ✅ Visual Studio debugging

**Recommended Workflow:**
1. **Edit** files in WSL (using preferred editor/tools)
2. **Run .NET commands** via `powershell.exe` from WSL
3. **Keep .NET SDK** on Windows only
4. **Use FileTools module** for convenience

---

## Solution Summary

### The Fix (5 minutes)

**Edit:** `ChemCalculationAndManagementApp.Tests/ChemCalculationAndManagementApp.Tests.csproj`

**Replace line 31:**
```xml
<Compile Include="..\ChemCalculationAndManagementApp\Models\*.cs" Link="Models\%(Filename).cs" />
```

**With explicit includes:**
```xml
<Compile Include="..\ChemCalculationAndManagementApp\Models\ChatMessage.cs" Link="Models\ChatMessage.cs" />
<Compile Include="..\ChemCalculationAndManagementApp\Models\Conversation.cs" Link="Models\Conversation.cs" />
<Compile Include="..\ChemCalculationAndManagementApp\Models\ConversationSummary.cs" Link="Models\ConversationSummary.cs" />
<Compile Include="..\ChemCalculationAndManagementApp\Models\MessageRole.cs" Link="Models\MessageRole.cs" />
<!-- PhotoItem.cs excluded - contains MAUI ImageSource dependency -->
```

**Why this works:**
- ✅ Explicitly includes only test-relevant models
- ✅ Excludes PhotoItem.cs (MAUI dependency)
- ✅ Maintains source file compilation benefits
- ✅ No breaking changes to existing tests

### Verification Steps

**1. Build Tests (2 minutes)**
```bash
cd /mnt/c/Users/User/source/repos/ChemCalculationAndManagementApp
powershell.exe -Command "cd 'C:\Users\User\source\repos\ChemCalculationAndManagementApp'; dotnet build ChemCalculationAndManagementApp.Tests/ChemCalculationAndManagementApp.Tests.csproj"
```

**Expected output:**
```
Build succeeded.
    0 Warning(s)
    0 Error(s)
```

**2. Run Tests (1 minute)**
```bash
powershell.exe -Command "cd 'C:\Users\User\source\repos\ChemCalculationAndManagementApp'; dotnet test --logger 'console;verbosity=detailed'"
```

**Expected output:**
```
Total tests: X
  Passed: X
  Failed: 0
  Skipped: 0
```

---

## Test Execution Cheatsheet

### From WSL (Recommended Workflow)

```bash
# Build tests
powershell.exe -Command "cd 'C:\Users\User\source\repos\ChemCalculationAndManagementApp'; dotnet build ChemCalculationAndManagementApp.Tests/ChemCalculationAndManagementApp.Tests.csproj"

# Run all tests
powershell.exe -Command "cd 'C:\Users\User\source\repos\ChemCalculationAndManagementApp'; dotnet test"

# Run tests with detailed output
powershell.exe -Command "cd 'C:\Users\User\source\repos\ChemCalculationAndManagementApp'; dotnet test --logger 'console;verbosity=detailed'"

# Run specific test
powershell.exe -Command "cd 'C:\Users\User\source\repos\ChemCalculationAndManagementApp'; dotnet test --filter 'FullyQualifiedName~ChatRepository'"

# Using FileTools module
powershell.exe -Command "Import-Module FileTools; Invoke-CSharpBuild 'C:\Users\User\source\repos\ChemCalculationAndManagementApp'"

# Using custom script (if created)
powershell.exe -ExecutionPolicy Bypass -File "/mnt/c/Users/User/source/repos/ChemCalculationAndManagementApp/run-tests.ps1"
```

### From Windows PowerShell Directly

```powershell
# Navigate to project
cd C:\Users\User\source\repos\ChemCalculationAndManagementApp

# Run tests
dotnet test

# Run tests with coverage
dotnet test --collect:"XPlat Code Coverage"

# Build only
dotnet build ChemCalculationAndManagementApp.Tests/ChemCalculationAndManagementApp.Tests.csproj
```

### From Visual Studio

1. Open solution
2. Test Explorer > Run All
3. Or use Test > Run All Tests

---

## Conclusion

### Summary of Findings

| Aspect | Status | Notes |
|--------|--------|-------|
| Test Project | ✅ Correctly configured | No recreation needed |
| Libraries | ✅ All installed | Windows has .NET 9.0 SDK |
| FileTools Module | ✅ Available | Has Invoke-CSharpBuild function |
| WSL .NET SDK | ❌ Not installed | Intentional - MAUI requires Windows |
| PhotoItem.cs | ❌ Has MAUI dependencies | Needs exclusion from tests |

### What Needs To Be Done

**Immediate (Required):**
1. ✅ Exclude PhotoItem.cs from test compilation
2. ✅ Run tests via Windows PowerShell

**Optional (For Convenience):**
3. ✅ Create run-tests.ps1 script
4. ✅ Uncomment test project in solution file

### What Does NOT Need To Be Done

- ❌ Install .NET SDK in WSL (not needed)
- ❌ Recreate test projects in Visual Studio (already correct)
- ❌ Install additional libraries (all present)
- ❌ Change test architecture (current approach is correct)
- ❌ Modify PhotoItem.cs (it's correct for the main app)

### Final Recommendation

**The test infrastructure is sound.** The issue is a single wildcard include that pulls in a UI-dependent file.

**Fix:** Change the wildcard to explicit includes (5 minutes).

**Result:** Tests will run successfully via Windows PowerShell.

**No need to:**
- Install .NET SDK in WSL
- Recreate projects
- Change architecture
- Install Windows dev tools in WSL

---

## References

### Project Files
- **Solution:** `ChemCalculationAndManagementApp.sln`
- **Test Project:** `ChemCalculationAndManagementApp.Tests/ChemCalculationAndManagementApp.Tests.csproj`
- **Plan:** `plan.md`

### Existing Reports
- `TEST_CONFIGURATION_REPORT.md` (Initial investigation)
- `FINAL_TEST_CONFIGURATION_REPORT.md` (Previous analysis)

### FileTools Module
- **Location:** `/mnt/c/Users/User/Documents/WindowsPowerShell/Modules/FileTools/`
- **Main File:** `FileTools.psm1`
- **Relevant Functions:**
  - `Invoke-CSharpBuild` (line 1462)
  - `Invoke-MauiBuild` (line 1116)
  - `Start-MauiApp` (line 1142)

### Project Location
- **Windows:** `C:\Users\User\source\repos\ChemCalculationAndManagementApp`
- **WSL:** `/mnt/c/Users/User/source/repos/ChemCalculationAndManagementApp`

---

## Appendix: Full Error Message

```
C:\Users\User\source\repos\ChemCalculationAndManagementApp\ChemCalculationAndManagementApp\Models\PhotoItem.cs(5,16):
error CS0246: The type or namespace name 'ImageSource' could not be found
(are you missing a using directive or an assembly reference?) [ChemCalculationAndManagementApp.Tests\ChemCalculationAndManagementApp.Tests.csproj]

C:\Users\User\source\repos\ChemCalculationAndManagementApp\ChemCalculationAndManagementApp\Models\PhotoItem.cs(11,28):
error CS0246: The type or namespace name 'ImageSource' could not be found
(are you missing a using directive or an assembly reference?) [ChemCalculationAndManagementApp.Tests\ChemCalculationAndManagementApp.Tests.csproj]
```

**Root Cause:** PhotoItem.cs uses `ImageSource.FromFile()` which is a MAUI API.

**Solution:** Exclude PhotoItem.cs from test compilation.

---

**End of Report**
