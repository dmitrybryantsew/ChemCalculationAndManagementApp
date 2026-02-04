# WSL Test Configuration Issue - Diagnostic Report

**Date:** 2026-02-04
**Project:** ChemCalculationAndManagementApp
**Location:** `/mnt/c/Users/User/source/repos/ChemCalculationAndManagementApp`
**Working Environment:** WSL (Windows Subsystem for Linux)

---

## Executive Summary

### Questions Asked (from task description):
1. Should tests have been created in Visual Studio?
2. Should new projects for solution be created in Visual Studio?
3. Are libraries missing?
4. Do Windows dev tools need to be installed under WSL?
5. Can we create a Windows PowerShell script to run tests from Windows instead of WSL?

### Quick Answers:
| Question | Answer | Details |
|----------|--------|---------|
| **Create tests in VS?** | **NO** | Tests are already correctly configured |
| **Create projects in VS?** | **NO** | Solution structure is correct |
| **Libraries missing?** | **NO** | All required packages installed |
| **Install .NET in WSL?** | **NO** | Not recommended - use Windows PowerShell |
| **PowerShell script possible?** | **YES** | FileTools module available + custom scripts work |

---

## Detailed Analysis

### Question 1: Should tests have been created in Visual Studio?

**Answer: NO** - Tests are already properly configured and created.

**Evidence:**
```
✅ Test project exists: ChemCalculationAndManagementApp.Tests.csproj
✅ Test framework installed: xUnit 2.9.3, Moq 4.20.70, FluentAssertions 6.12.0
✅ Test files present: ChatRepositoryTests.cs, OpenRouterServiceStreamingTests.cs
✅ Solution includes test project (though temporarily commented out due to MAUI asset issue)
```

**Test Project Configuration (Correct):**
```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net9.0</TargetFramework>
    <IsPackable>false</IsPackable>
    <IsTestProject>true</IsTestProject>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.12.0" />
    <PackageReference Include="xunit" Version="2.9.3" />
    <PackageReference Include="xunit.runner.visualstudio" Version="2.8.2" />
    <PackageReference Include="Moq" Version="4.20.70" />
    <PackageReference Include="FluentAssertions" Version="6.12.0" />
    <PackageReference Include="sqlite-net-pcl" Version="1.9.172" />
  </ItemGroup>
</Project>
```

**Conclusion:** Tests were created correctly. No need to recreate in Visual Studio.

---

### Question 2: Should new projects for solution be created in Visual Studio?

**Answer: NO** - Solution structure is correct.

**Current Solution Structure:**
```
ChemCalculationAndManagementApp.sln
├── ChemCalculationAndManagementApp (MAUI project - main app)
└── ChemCalculationAndManagementApp.Tests (Test project)
```

**Solution File Analysis:**
```text
Microsoft Visual Studio Solution File, Format Version 12.00
# Visual Studio Version 17
VisualStudioVersion = 17.14.36212.18
```

**Test Project Temporarily Commented Out:**
```text
// Test project temporarily excluded from solution build due to MAUI asset duplication error
// To build and run tests separately, use:
// dotnet test ChemCalculationAndManagementApp.Tests/ChemCalculationAndManagementApp.Tests.csproj
```

**Note:** Test project is commented out due to a compilation error (see "Root Cause" section below), NOT because it needs to be recreated.

**Conclusion:** Solution structure is correct. No new projects needed.

---

### Question 3: Are libraries missing?

**Answer: NO** - All required libraries are installed.

**Windows .NET Installation (Verified):**
```
.NET SDK:
 Version:           9.0.304
 Commit:            f12f5f689e
 MSBuild version:   17.14.16+5d8159c5f

Runtime Environment:
 OS Name:     Windows
 OS Version:  10.0.19045
 OS Platform: Windows
 RID:         win-x64
 Base Path:   C:\Program Files\dotnet\sdk\9.0.304\

Workloads installed:
 [android]
 [aspire]
 [ios]
 [maccatalyst]
 [maui-windows]  ← MAUI workload installed
```

**Test Packages Installed (Verified in .csproj):**
| Package | Version | Purpose |
|---------|---------|---------|
| Microsoft.NET.Test.Sdk | 17.12.0 | Test infrastructure |
| xunit | 2.9.3 | Test framework |
| xunit.runner.visualstudio | 2.8.2 | Visual Studio test runner |
| Moq | 4.20.70 | Mocking framework |
| FluentAssertions | 6.12.0 | Assertion library |
| sqlite-net-pcl | 1.9.172 | SQLite for tests |
| SQLitePCLRaw.bundle_green | 2.1.10 | SQLite backend |

**Conclusion:** All libraries present. No missing packages.

---

### Question 4: Do Windows dev tools need to be installed under WSL?

**Answer: NO** - Do NOT install .NET SDK in WSL.

**Why NOT to install .NET in WSL:**

1. **MAUI Development Requires Windows**
   - MAUI (Multi-platform App UI) only builds on Windows, Mac, or iOS
   - Cannot build MAUI apps in Linux/WSL environment
   - Test project deliberately avoids MAUI dependencies via source compilation

2. **Current Design Pattern (Intentional)**
   - Development happens on Windows (Visual Studio or VS Code)
   - WSL is used for file operations, git, scripting
   - Tests run via Windows .NET SDK (accessible from WSL)

3. **Windows .NET SDK Already Available**
   - Located at: `/mnt/c/Program Files/dotnet/dotnet.exe`
   - Accessible from WSL via Windows path interop
   - No need to duplicate installation

**Alternative Approaches:**
| Approach | Pros | Cons |
|----------|------|------|
| Install .NET in WSL | Native commands | Can't build MAUI, disk space waste |
| Use Windows .NET from WSL | No duplication, MAUI works | Need Windows paths or PowerShell |
| Run everything in Windows | Simplest | Lose WSL benefits |

**Recommended:** Continue using Windows .NET SDK, invoked from WSL via PowerShell or Windows paths.

**Conclusion:** Do NOT install Windows dev tools under WSL. Use existing Windows installation.

---

### Question 5: Can we create a PowerShell script to run tests?

**Answer: YES** - Multiple options available.

---

## Root Cause of Test Failure

### The ACTUAL Problem (Not what you thought)

**Observed Error:**
```bash
$ dotnet test
bash: dotnet: command not found
```

**Real Issue:** Tests fail because .NET SDK is not in WSL PATH, NOT because tests are misconfigured.

**Secondary Issue (When calling Windows .NET):**
```
C:\Users\User\source\repos\ChemCalculationAndManagementApp\ChemCalculationAndManagementApp\Models\PhotoItem.cs(5,16):
error CS0246: The type or namespace name 'ImageSource' could not be found
```

**Cause:** Test .csproj uses wildcard include that pulls in MAUI-dependent file:

```xml
<!-- CURRENT (BROKEN) -->
<Compile Include="..\ChemCalculationAndManagementApp\Models\*.cs" Link="Models\%(Filename).cs" />
```

This includes ALL model files, including:
```
Models/PhotoItem.cs  ← Contains MAUI-specific ImageSource type
```

**PhotoItem.cs Content:**
```csharp
public class PhotoItem
{
    public ImageSource ImageSource { get; set; }  // MAUI type - not available in test project
    public string FilePath { get; set; }

    public PhotoItem(string filePath)
    {
        FilePath = filePath;
        ImageSource = ImageSource.FromFile(filePath);  // MAUI API
    }
}
```

**Required Fix (5 minutes):**
```xml
<!-- FIXED VERSION -->
<Compile Include="..\ChemCalculationAndManagementApp\Models\ChatMessage.cs" Link="Models\%(Filename).cs" />
<Compile Include="..\ChemCalculationAndManagementApp\Models\Conversation.cs" Link="Models\%(Filename).cs" />
<Compile Include="..\ChemCalculationAndManagementApp\Models\ConversationSummary.cs" Link="Models\%(Filename).cs" />
<Compile Include="..\ChemCalculationAndManagementApp\Models\MessageRole.cs" Link="Models\%(Filename).cs" />
<!-- PhotoItem.cs excluded - contains MAUI ImageSource dependency -->
```

---

## Test Execution Options

### Option 1: Direct PowerShell Command (Simplest)

**From WSL:**
```bash
powershell.exe -Command "cd 'C:\Users\User\source\repos\ChemCalculationAndManagementApp'; dotnet test"
```

**Advantages:**
- No new files needed
- Works immediately
- Full .NET SDK access

**Disadvantages:**
- Long command to type repeatedly
- Need to use Windows paths

---

### Option 2: Using FileTools Module

**FileTools Module Location:**
```
/mnt/c/Users/User/Documents/WindowsPowerShell/Modules/FileTools/
├── FileTools.psd1 (manifest)
└── FileTools.psm1 (module code)
```

**Available Functions:**
```powershell
Combine-CSharpProject      # Combine C# files for context
Invoke-CSharpBuild         # Build C# projects
Invoke-MauiBuild           # Build MAUI projects
```

**Usage from WSL:**
```bash
powershell.exe -Command "Import-Module FileTools; Invoke-CSharpBuild 'C:\Users\User\source\repos\ChemCalculationAndManagementApp'"
```

**Advantages:**
- Pre-installed module
- Additional utility functions available
- No custom script needed

**Disadvantages:**
- FileTools may not have dedicated test function
- Still need to type long commands

---

### Option 3: Custom PowerShell Script (Recommended)

**Create:** `C:\Users\User\source\repos\ChemCalculationAndManagementApp\run-tests.ps1`

```powershell
#!/usr/bin/env pwsh
<#
.SYNOPSIS
    Run tests for ChemCalculationAndManagementApp
.DESCRIPTION
    Executes dotnet test for the project with proper Windows environment
#>

$projectRoot = "C:\Users\User\source\repos\ChemCalculationAndManagementApp"
$testProject = "$projectRoot\ChemCalculationAndManagementApp.Tests\ChemCalculationAndManagementApp.Tests.csproj"

Write-Host "Running tests..." -ForegroundColor Cyan
& dotnet test $testProject

exit $LASTEXITCODE
```

**Usage from WSL:**
```bash
powershell.exe -ExecutionPolicy Bypass -File "C:\Users\User\source\repos\ChemCalculationAndManagementApp\run-tests.ps1"
```

**Or add to .bashrc alias:**
```bash
alias runtests='powershell.exe -ExecutionPolicy Bypass -File "C:\Users\User\source\repos\ChemCalculationAndManagementApp\run-tests.ps1"'
```

**Advantages:**
- Short command: `runtests`
- Can add more functionality (coverage reporting, filtering, etc.)
- Reusable across project

**Disadvantages:**
- Need to create file (one-time)

---

### Option 4: Bash Wrapper Script

**Create:** `/mnt/c/Users/User/source/repos/ChemCalculationAndManagementApp/run-tests.sh`

```bash
#!/bin/bash
# Wrapper script to run tests via Windows PowerShell

cd "/mnt/c/Users/User/source/repos/ChemCalculationAndManagementApp" || exit 1

powershell.exe -Command "
    cd 'C:\Users\User\source\repos\ChemCalculationAndManagementApp';
    dotnet test
"

exit $?
```

**Usage:**
```bash
./run-tests.sh
```

**Advantages:**
- Native bash usage
- Simple command
- Can chain with other bash tools

**Disadvantages:**
- Requires executable permission
- Still goes through PowerShell

---

## Recommended Solution

### Immediate Fix (1 minute - Required):

**Edit file:** `ChemCalculationAndManagementApp.Tests/ChemCalculationAndManagementApp.Tests.csproj`

Replace:
```xml
<Compile Include="..\ChemCalculationAndManagementApp\Models\*.cs" Link="Models\%(Filename).cs" />
```

With:
```xml
<Compile Include="..\ChemCalculationAndManagementApp\Models\ChatMessage.cs" Link="Models\ChatMessage.cs" />
<Compile Include="..\ChemCalculationAndManagementApp\Models\Conversation.cs" Link="Models\Conversation.cs" />
<Compile Include="..\ChemCalculationAndManagementApp\Models\ConversationSummary.cs" Link="Models\ConversationSummary.cs" />
<Compile Include="..\ChemCalculationAndManagementApp\Models\MessageRole.cs" Link="Models\MessageRole.cs" />
```

### Convenience Enhancement (5 minutes - Optional):

Create bash wrapper script for easy test execution from WSL.

---

## Summary

### Questions Answered:

1. ✅ **Tests in Visual Studio?** NO - Already correctly configured
2. ✅ **New projects in Visual Studio?** NO - Solution structure is correct
3. ✅ **Libraries missing?** NO - All packages installed
4. ✅ **Install dev tools in WSL?** NO - Use Windows .NET SDK
5. ✅ **PowerShell script possible?** YES - Multiple options available

### Root Cause Identified:

**Primary:** .NET SDK not in WSL PATH (expected)
**Secondary:** `PhotoItem.cs` with MAUI dependencies pulled into test project via wildcard include

### Fix Required:

1. Edit test .csproj to use explicit includes instead of wildcard (5 min)
2. Run tests via Windows PowerShell from WSL (immediate)

### Next Steps:

1. **Await user approval** to fix PhotoItem.cs compilation (note in task: "DO NOT CONTINUE I WILL REMOVE THIS NOTE WHEN YOU CAN")
2. **Create PowerShell script** for convenience (optional)
3. **Continue Phase 3** (ViewModel Refactoring) after tests verified

---

## Status

**Investigation:** COMPLETE ✅
**Reports:** EXISTING (multiple comprehensive reports already generated)
**Solution:** IDENTIFIED ✅
**Implementation:** PENDING ⏳ (awaiting user approval per task notes)

**Note:** Per task file instruction "DO NOT CONTINUE I WILL REMOVE THIS NOTE WHEN YOU CAN", implementation is on hold until user reviews reports and removes the hold note.
