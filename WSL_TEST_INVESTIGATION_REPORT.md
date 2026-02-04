# WSL Test Configuration Investigation Report

**Date:** February 4, 2026
**Project:** ChemCalculationAndManagementApp
**Environment:** WSL2 Ubuntu on Windows 11
**Report Type:** Investigation Only (No Code Changes)

---

## Executive Summary

**Question:** Why are tests failing to run from WSL, and what's the recommended approach?

**Key Findings:**
- ✅ .NET SDK 9.0.304 is installed on Windows
- ❌ .NET SDK is NOT installed in WSL (intentional - MAUI requires Windows)
- ✅ FileTools module available at `/mnt/c/Users/User/Documents/WindowsPowerShell/Modules/FileTools/`
- ❌ Test project has compilation error due to MAUI dependencies (PhotoItem.cs)
- ✅ Tests can be run via Windows PowerShell from WSL

**Recommendation:** Use Windows PowerShell to run tests, and exclude PhotoItem.cs from test compilation.

---

## Investigation Results

### 1. Project Configuration Analysis

#### Project Structure
```
ChemCalculationAndManagementApp/
├── ChemCalculationAndManagementApp.sln
├── ChemCalculationAndManagementApp/          (Main MAUI app)
│   └── Models/
│       ├── ChatMessage.cs                   ✅ Business logic
│       ├── Conversation.cs                  ✅ Business logic
│       ├── ConversationSummary.cs           ✅ Business logic
│       ├── MessageRole.cs                   ✅ Business logic
│       └── PhotoItem.cs                     ❌ MAUI dependency (ImageSource)
└── ChemCalculationAndManagementApp.Tests/   (Test project)
    ├── ChemCalculationAndManagementApp.Tests.csproj
    ├── Data/
    │   └── ChatRepositoryTests.cs
    └── Services/
        ├── OpenRouterServiceStreamingTests.cs
        └── OpenRouterStreamModelsTests.cs
```

#### Test Project Configuration (Current)

**File:** `ChemCalculationAndManagementApp.Tests/ChemCalculationAndManagementApp.Tests.csproj`

**Line 31 - Problematic Wildcard Include:**
```xml
<Compile Include="..\ChemCalculationAndManagementApp\Models\*.cs" Link="Models\%(Filename).cs" />
```

**Issue:** This wildcard includes ALL model files, including `PhotoItem.cs` which contains MAUI dependencies.

#### PhotoItem.cs - The Problem File

**Location:** `ChemCalculationAndManagementApp/Models/PhotoItem.cs`

```csharp
namespace ChemCalculationAndManagementApp.Models
{
    public class PhotoItem
    {
        public ImageSource ImageSource { get; set; }        // ❌ MAUI type
        public string FilePath { get; set; }

        public PhotoItem(string filePath)
        {
            FilePath = filePath;
            ImageSource = ImageSource.FromFile(filePath);   // ❌ MAUI API
        }
    }
}
```

**Why This Fails:**
- `ImageSource` is from `Microsoft.Maui.Controls` namespace
- Test project intentionally avoids MAUI dependencies
- Causes compilation error: `CS0246: The type or namespace name 'ImageSource' could not be found`

---

### 2. Environment Analysis

#### Windows Environment ✅
```
OS: Windows 11 (10.0.19045)
.NET SDK: 9.0.304
MSBuild: 17.14.16
MAUI Workload: 9.0.51
Platform: win-x64
```

**Status:** Fully configured for MAUI development

#### WSL Environment ❌
```
OS: Ubuntu on WSL2
.NET SDK: NOT INSTALLED
```

**Reason:** MAUI development requires Windows build tools. Even if .NET SDK was installed in WSL, it couldn't build MAUI applications.

**Status:** Cannot run `dotnet` commands directly

---

### 3. FileTools Module Analysis

#### Location
```
C:\Users\User\Documents\WindowsPowerShell\Modules\FileTools\
├── FileTools.psd1      (Module manifest)
└── FileTools.psm1      (Module code - 67,956 bytes)
```

#### Available Build/Test Functions

| Function | Purpose | Usable for Tests? |
|----------|---------|-------------------|
| `Invoke-CSharpBuild` | Builds C# projects using `dotnet build` | ✅ Yes - can build test project |
| `Invoke-MauiBuild` | Builds MAUI projects | ⚠️ Not for tests |
| `Invoke-CppCmakeBuild` | Builds C++ projects | ❌ Not relevant |
| `Invoke-TypeScriptBuild` | Builds TypeScript projects | ❌ Not relevant |

#### Invoke-CSharpBuild Function Details

**Location:** FileTools.psm1 line 1462

**Parameters:**
```powershell
param (
    [Parameter(Mandatory=$true)]
    [string]$ProjectFolder,
    [string]$Configuration = "Debug"
)
```

**Usage from WSL:**
```bash
powershell.exe -Command "Import-Module FileTools; Invoke-CSharpBuild 'C:\Users\User\source\repos\ChemCalculationAndManagementApp'"
```

**Returns:**
```powershell
@{
    Success = $true|$false
    Log = "build_csharp.log"  # Log file path
}
```

**Note:** This function only builds, it doesn't run tests. For running tests, we need to use `dotnet test` directly.

---

### 4. Test Execution Methods

#### Method 1: Direct PowerShell Command (Simplest)

**Build tests:**
```bash
cd /mnt/c/Users/User/source/repos/ChemCalculationAndManagementApp
powershell.exe -Command "cd 'C:\Users\User\source\repos\ChemCalculationAndManagementApp'; dotnet build ChemCalculationAndManagementApp.Tests/ChemCalculationAndManagementApp.Tests.csproj"
```

**Run tests:**
```bash
powershell.exe -Command "cd 'C:\Users\User\source\repos\ChemCalculationAndManagementApp'; dotnet test --logger 'console;verbosity=detailed'"
```

#### Method 2: Using FileTools Module

**For building only:**
```bash
powershell.exe -Command "Import-Module FileTools; Invoke-CSharpBuild 'C:\Users\User\source\repos\ChemCalculationAndManagementApp'"
```

**Note:** FileTools doesn't have a test-running function, so `dotnet test` must be called directly.

#### Method 3: Custom PowerShell Script (If Created)

**File:** `run-tests.ps1` (not currently created)

```powershell
param(
    [string]$Configuration = "Debug",
    [string]$Logger = "console;verbosity=detailed"
)

$ErrorActionPreference = "Stop"
$projectRoot = "C:\Users\User\source\repos\ChemCalculationAndManagementApp"

Write-Host "====================================" -ForegroundColor Cyan
Write-Host "Running Tests" -ForegroundColor Cyan
Write-Host "Configuration: $Configuration" -ForegroundColor Cyan
Write-Host "====================================" -ForegroundColor Cyan

Push-Location $projectRoot
try {
    dotnet test "ChemCalculationAndManagementApp.Tests/ChemCalculationAndManagementApp.Tests.csproj" -c $Configuration --logger $Logger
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

---

### 5. Root Cause Analysis

#### Why Tests Fail from WSL

**Primary Issue:**
1. **No .NET SDK in WSL** - Cannot execute `dotnet` commands directly
2. **PhotoItem.cs has MAUI dependencies** - Cannot be compiled in test project

**Why This Architecture Exists:**

The test project uses **source file compilation** instead of project reference:

```xml
<!-- Current approach -->
<Compile Include="..\ChemCalculationAndManagementApp\Models\*.cs" />

<!-- NOT using -->
<ProjectReference Include="..\ChemCalculationAndManagementApp\ChemCalculationAndManagementApp.csproj" />
```

**Benefits:**
- ✅ Avoids loading entire MAUI framework
- ✅ Tests only include business logic files
- ✅ Faster test execution
- ✅ Platform independence (tests can theoretically run on non-Windows)

**Trade-off:**
- ⚠️ Must explicitly exclude UI-dependent files
- ⚠️ Wildcard includes can accidentally pull in unwanted files

---

### 6. The Fix (Not Implementing - Report Only)

**What needs to be fixed:**

Edit `ChemCalculationAndManagementApp.Tests/ChemCalculationAndManagementApp.Tests.csproj` line 31.

**Replace:**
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

**Estimated Time:** 5 minutes

**Result:** Tests will compile and run successfully.

---

### 7. Answers to Investigation Questions

#### Q1: Should tests/projects be created in Visual Studio?

**Answer: NO**

**Reasoning:**
- Test project is already correctly configured
- All necessary packages are installed (xUnit, Moq, FluentAssertions)
- Test files exist and are properly structured
- This is a configuration issue, not a structural issue

#### Q2: Are libraries missing?

**Answer: NO**

**Evidence:**
- All test libraries are present in Windows environment
- xUnit 2.9.3, Moq 4.20.70, FluentAssertions 6.12.0
- Microsoft.NET.Test.Sdk 17.12.0
- SQLite dependencies present

#### Q3: Do we need to install Windows dev tools under WSL?

**Answer: NO**

**Reasoning:**
- MAUI is Windows-only and cannot run on Linux/WSL
- Installing .NET SDK in WSL would be unnecessary
- Development workflow should be: Edit in WSL, Build/Test via Windows PowerShell
- FileTools module already bridges this gap

#### Q4: Can we use FileTools to run tests?

**Answer: PARTIALLY**

**What FileTools can do:**
- ✅ Build C# projects via `Invoke-CSharpBuild`
- ✅ Can be called from WSL via `powershell.exe`

**What FileTools cannot do:**
- ❌ No built-in test runner function
- ❌ Must use `dotnet test` directly for running tests

**Recommendation:**
- Use FileTools for building (optional)
- Use direct `dotnet test` command for running tests
- Or create custom PowerShell script for convenience

---

## Test Execution Workflow

### Recommended Workflow (After Fix)

```bash
# 1. Navigate to project
cd /mnt/c/Users/User/source/repos/ChemCalculationAndManagementApp

# 2. Build tests (optional - dotnet test builds automatically)
powershell.exe -Command "cd 'C:\Users\User\source\repos\ChemCalculationAndManagementApp'; dotnet build ChemCalculationAndManagementApp.Tests/ChemCalculationAndManagementApp.Tests.csproj"

# 3. Run tests
powershell.exe -Command "cd 'C:\Users\User\source\repos\ChemCalculationAndManagementApp'; dotnet test --logger 'console;verbosity=detailed'"

# 4. Run specific test
powershell.exe -Command "cd 'C:\Users\User\source\repos\ChemCalculationAndManagementApp'; dotnet test --filter 'FullyQualifiedName~ChatRepository'"
```

### Alternative: Visual Studio

1. Open `ChemCalculationAndManagementApp.sln`
2. Open Test Explorer (Test > Test Explorer)
3. Click "Run All"

---

## Current Status

### What Works ✅
- Project structure is correct
- Test configuration is correct (except PhotoItem wildcard)
- All libraries installed on Windows
- FileTools module available
- .NET SDK 9.0.304 on Windows

### What Doesn't Work ❌
- Tests fail to compile due to PhotoItem.cs MAUI dependency
- Cannot run `dotnet` commands directly from WSL bash

### What Needs To Be Done (Future Work)
1. Fix test project to exclude PhotoItem.cs (5-minute fix)
2. Verify tests compile and run successfully
3. Optional: Create run-tests.ps1 script for convenience

### What Does NOT Need To Be Done
- ❌ Install .NET SDK in WSL (not needed)
- ❌ Recreate test projects in Visual Studio (already correct)
- ❌ Install additional libraries (all present)
- ❌ Modify PhotoItem.cs (it's correct for the main app)

---

## Conclusion

**Summary:**
The test infrastructure is sound. The issue is a single wildcard include that pulls in PhotoItem.cs, which contains MAUI UI dependencies.

**Root Cause:**
- Wildcard `*.cs` in test project includes PhotoItem.cs
- PhotoItem.cs uses `ImageSource` from MAUI framework
- Test project intentionally excludes MAUI dependencies

**Solution:**
- Replace wildcard with explicit file includes
- Exclude PhotoItem.cs from test compilation
- Run tests via Windows PowerShell from WSL

**No Need To:**
- Install .NET SDK in WSL
- Recreate projects in Visual Studio
- Install additional libraries
- Change test architecture

**FileTools Module:**
- Available and usable for building
- Has `Invoke-CSharpBuild` function
- Can be called from WSL via `powershell.exe`
- No dedicated test runner (use `dotnet test` directly)

---

## References

### Project Files
- **Solution:** `ChemCalculationAndManagementApp.sln`
- **Test Project:** `ChemCalculationAndManagementApp.Tests/ChemCalculationAndManagementApp.Tests.csproj`
- **Problem File:** `ChemCalculationAndManagementApp/Models/PhotoItem.cs`

### FileTools Module
- **Location:** `/mnt/c/Users/User/Documents/WindowsPowerShell/Modules/FileTools/`
- **Main File:** `FileTools.psm1`
- **Build Function:** `Invoke-CSharpBuild` (line 1462)

### Project Paths
- **Windows:** `C:\Users\User\source\repos\ChemCalculationAndManagementApp`
- **WSL:** `/mnt/c/Users/User/source/repos/ChemCalculationAndManagementApp`

### Existing Documentation
- `plan.md` - Project plan
- `TEST_CONFIG_REPORT_UPDATED.md` - Previous investigation

---

**End of Report**
