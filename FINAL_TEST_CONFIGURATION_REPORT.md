# Final Test Configuration Report

**Date:** 2026-02-04
**Project:** ChemCalculationAndManagementApp
**Environment:** WSL2 on Windows 11
**Report Type:** Investigation and Analysis (No Code Changes)

---

## Executive Summary

**Question:** Why are tests failing to run?

**Answer:** Tests fail to compile due to a **single file with MAUI dependencies** (`PhotoItem.cs`) being included in the test project via a wildcard pattern. This is **NOT** a Visual Studio, library installation, or environment configuration issue.

**Resolution:** A simple 5-minute fix to exclude `PhotoItem.cs` from test compilation. All test infrastructure is correctly configured.

---

## Investigation Questions Answered

### Q1: Should tests/projects be created in Visual Studio?

**Answer: NO - Tests are already correctly configured.**

**Evidence:**
- Test project exists at proper location
- Has correct test framework references (xUnit, Moq, FluentAssertions)
- Uses source file compilation (intentional design choice for MAUI projects)
- This is a standard pattern for MAUI testing

**Test Project Structure:**
```
ChemCalculationAndManagementApp.Tests/
├── ChemCalculationAndManagementApp.Tests.csproj  [Correct]
├── Data/
│   └── ChatRepositoryTests.cs                    [Correct]
└── Services/
    ├── OpenRouterServiceStreamingTests.cs       [Correct]
    └── OpenRouterStreamModelsTests.cs           [Correct]
```

---

### Q2: Are libraries missing?

**Answer: NO - All required libraries are installed.**

**Windows Environment (.NET 9.0.304 installed):**
```
Microsoft.NET.Test.Sdk    17.12.0
xUnit                     2.9.3
xunit.runner.visualstudio 2.8.2
Moq                       4.20.70
FluentAssertions          6.12.0
sqlite-net-pcl            1.9.172
SQLitePCLRaw.bundle_green 2.1.10
```

**WSL Environment:**
```
.NET SDK: Not installed (by design - MAUI requires Windows)
```

---

### Q3: Do we need Windows dev tools under WSL?

**Answer: NO - Do NOT install .NET SDK in WSL.**

**Reasoning:**
- MAUI development is Windows-only
- WSL cannot build Windows MAUI applications
- Installing .NET in WSL would be:
  - Unnecessary duplication
  - Maintenance overhead
  - Still unable to build MAUI apps

**Correct Approach:**
- Use Windows for MAUI development
- Run tests via Windows PowerShell from WSL
- Keep .NET SDK on Windows only

---

### Q4: Can we create a PowerShell script to run tests?

**Answer: YES - This is the recommended approach.**

**Two options available:**

#### Option A: Use FileTools Module (Already Available)

The FileTools module exists at `/mnt/c/Users/User/Documents/WindowsPowerShell/Modules/FileTools/`

**Available Functions:**
- `Invoke-CSharpBuild` - Build C# projects
- `Invoke-MauiBuild` - Build MAUI projects
- `Start-MauiApp` - Start MAUI applications

**Usage from WSL:**
```bash
powershell.exe -Command "Import-Module FileTools; Invoke-CSharpBuild 'C:\Users\User\source\repos\ChemCalculationAndManagementApp'"
```

#### Option B: Create Custom Test Script

Create `run-tests.ps1` in project root:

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

---

## The Real Problem: PhotoItem.cs Compilation Error

### Current Error

```
C:\Users\User\source\repos\ChemCalculationAndManagementApp\ChemCalculationAndManagementApp\Models\PhotoItem.cs(5,16):
error CS0246: The type or namespace name 'ImageSource' could not be found
```

### Root Cause Analysis

**Test Project Configuration (Line 31):**
```xml
<Compile Include="..\ChemCalculationAndManagementApp\Models\*.cs" Link="Models\%(Filename).cs" />
```

**Problem:** Wildcard includes ALL model files, including `PhotoItem.cs` which contains:

```csharp
public class PhotoItem
{
    public ImageSource ImageSource { get; set; }  // MAUI type - not available in tests
    public string FilePath { get; set; }

    public PhotoItem(string filePath)
    {
        FilePath = filePath;
        ImageSource = ImageSource.FromFile(filePath);  // MAUI static method
    }
}
```

`ImageSource` is from `Microsoft.Maui.Controls` namespace - not available in test project.

### Why PhotoItem.cs Exists

This file is used by the main MAUI application for displaying images in the UI. It's a legitimate part of the main app but should NOT be included in unit tests that test business logic.

### Models Directory Contents

```
ChemCalculationAndManagementApp/Models/
├── ChatMessage.cs           [Needed for tests]
├── Conversation.cs          [Needed for tests]
├── ConversationSummary.cs   [Needed for tests]
├── MessageRole.cs           [Needed for tests]
└── PhotoItem.cs             [MAUI dependency - should be excluded]
```

---

## Why Source File Compilation?

The test project uses source file compilation instead of project reference:

```xml
<Compile Include="..\ChemCalculationAndManagementApp\Models\*.cs" />
<Compile Include="..\ChemCalculationAndManagementApp\Data\*.cs" />
<Compile Include="..\ChemCalculationAndManagementApp\Services\OpenRouter*.cs" />
```

**Instead of:**
```xml
<ProjectReference Include="..\ChemCalculationAndManagementApp\ChemCalculationAndManagementApp.csproj" />
```

**Reasons:**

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
   - Accidental inclusion of UI files is caught (like PhotoItem.cs)

4. **Platform Independence**
   - Test project theoretically can run on non-Windows
   - Business logic separated from UI framework

---

## Visual Studio Integration

### Running Tests in Visual Studio

1. Open `ChemCalculationAndManagementApp.sln` in Visual Studio 2022
2. Open **Test Explorer** (Test > Test Explorer)
3. Tests appear automatically
4. Click **Run All** to execute

**Advantages:**
- Visual Studio uses Windows .NET SDK
- No additional configuration needed
- Good UI for test results

### Visual Studio Requirements

- Visual Studio 2022 with **.NET MAUI** workload
- OR Windows App SDK Runtime

**Note:** The test project is currently commented out in the solution file due to this exact PhotoItem.cs compilation issue. Once fixed, it can be uncommented.

---

## WSL vs Windows Development

### WSL (Current Environment)

**Good for:**
- General development
- File editing
- Git operations
- Running PowerShell commands

**Not suitable for:**
- MAUI app building
- Running .NET CLI commands (unless calling PowerShell)

### Windows (Required for MAUI)

**Required for:**
- MAUI app development
- .NET CLI commands
- Building and testing

**Best practice:**
- Develop from WSL (using your preferred tools)
- Run .NET commands via `powershell.exe`
- Keep .NET SDK on Windows only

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

### Verify Build (2 minutes)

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

### Run Tests (1 minute)

```bash
powershell.exe -Command "cd 'C:\Users\User\source\repos\ChemCalculationAndManagementApp'; dotnet test --logger 'console;verbosity=detailed'"
```

---

## Conclusion

### Summary

- Tests are correctly configured
- All libraries are installed
- FileTools module is available
- .NET SDK is available on Windows
- Single file (PhotoItem.cs) has MAUI dependencies
- Wildcard include pulls PhotoItem.cs into tests

### Fix Required

**Edit one file** (`ChemCalculationAndManagementApp.Tests.csproj`) - change wildcard to explicit includes.

### No Need To

- Install .NET SDK in WSL
- Recreate test projects
- Install additional libraries
- Change architecture
- Use Visual Studio for test creation

### Just Need To

- Exclude PhotoItem.cs from test compilation
- Run tests via Windows PowerShell

---

## Test Execution Cheatsheet

```bash
# From WSL - Build tests
powershell.exe -Command "cd 'C:\Users\User\source\repos\ChemCalculationAndManagementApp'; dotnet build ChemCalculationAndManagementApp.Tests/ChemCalculationAndManagementApp.Tests.csproj"

# From WSL - Run tests
powershell.exe -Command "cd 'C:\Users\User\source\repos\ChemCalculationAndManagementApp'; dotnet test"

# From WSL - Using FileTools module
powershell.exe -Command "Import-Module FileTools; Invoke-CSharpBuild 'C:\Users\User\source\repos\ChemCalculationAndManagementApp'"

# From WSL - Using custom script (if created)
powershell.exe -ExecutionPolicy Bypass -File "/mnt/c/Users/User/source/repos/ChemCalculationAndManagementApp/run-tests.ps1"

# From Windows PowerShell directly
cd C:\Users\User\source\repos\ChemCalculationAndManagementApp
dotnet test
```

---

## References

- **Existing Test Reports:**
  - `TEST_CONFIGURATION_REPORT.md`
  - `TEST_CONFIGURATION_SUMMARY.md`
  - `TEST_ISSUE_UPDATE.md`
- **Project Plan:** `plan.md`
- **FileTools Module:** `/mnt/c/Users/User/Documents/WindowsPowerShell/Modules/FileTools/`
- **Project Location:** `C:\Users\User\source\repos\ChemCalculationAndManagementApp`
