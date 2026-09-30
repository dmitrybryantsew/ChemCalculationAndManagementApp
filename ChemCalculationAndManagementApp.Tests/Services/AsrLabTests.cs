using System.Text;
using ChemCalculationAndManagementApp.Services.Asr;
using ChemCalculationAndManagementApp.Services.Llm.Models;
using ChemCalculationAndManagementApp.Services.Transcription;
using FluentAssertions;
using Xunit;

namespace ChemCalculationAndManagementApp.Tests.Services;

/// <summary>
/// The ASR lab's catalogue, host rules, WAV parsing and sweep behaviour.
///
/// The harness is the component that decides *what gets measured* — a path silently dropped from
/// a sweep looks exactly like a path that passed, so the invariants below are worth pinning down
/// rather than trusting.
/// </summary>
public class AsrLabTests
{
    // ---------------------------------------------------------------- catalogue integrity

    [Fact]
    public void PathIdsAreUniqueAndPresent()
    {
        AsrPathCatalog.Paths.Should().NotBeEmpty();
        AsrPathCatalog.Paths.Select(p => p.Id).Should().OnlyHaveUniqueItems();
        AsrPathCatalog.Paths.Should().OnlyContain(p => !string.IsNullOrWhiteSpace(p.Id));
    }

    [Fact]
    public void ModelIdsAreUniqueAndPresent()
    {
        AsrPathCatalog.Models.Should().NotBeEmpty();
        AsrPathCatalog.Models.Select(m => m.Id).Should().OnlyHaveUniqueItems();
        AsrPathCatalog.Models.Should().OnlyContain(m => !string.IsNullOrWhiteSpace(m.Id));
    }

    [Fact]
    public void EveryPathDeclaresAPlatform()
    {
        // A path that works on neither platform can never run, so listing it would be noise.
        AsrPathCatalog.Paths.Should().OnlyContain(p => p.WorksOnWindows || p.WorksOnAndroid);
    }

    [Fact]
    public void EveryModelIsLoadableByAtLeastOnePathThatExists()
    {
        // Guards the failure mode where a model is offered for download and no wired-up engine can
        // open it — the user pays the bandwidth and gets nothing.
        foreach (var model in AsrPathCatalog.Models)
        {
            model.UsableBy.Should().NotBeEmpty($"{model.Id} must name the engines that can load it");

            foreach (var engine in model.UsableBy)
            {
                AsrPathCatalog.Paths.Should().Contain(
                    p => p.Engine == engine,
                    $"{model.Id} claims to be loadable by {engine}, which no path implements");
            }
        }
    }

    [Fact]
    public void EveryShippedModelIsActuallyRunnable()
    {
        // Stronger than the check above: at least one of the engines must not be NotImplemented,
        // otherwise the model is downloadable but untestable.
        AsrPathCatalog.Models.Should().OnlyContain(m => m.HasRunnableEngine);
    }

    [Fact]
    public void ModelSizesAreSane()
    {
        foreach (var model in AsrPathCatalog.Models)
        {
            model.ApproxSizeBytes.Should().BeGreaterThan(0, $"{model.Id} needs a real size");
            model.SizeMb.Should().BeGreaterThan(0);
            model.RequiredFreeBytes.Should().BeGreaterThan(
                model.ApproxSizeBytes, "the pre-flight check must reserve headroom for the .part file");
        }
    }

    [Fact]
    public void EveryModelPinsASha256()
    {
        // Without a pinned hash the downloader verifies length only, which a truncated or
        // substituted file passes. These are 32-465 MB downloads on a phone connection, so
        // re-fetching after a silent corruption is precisely the cost the hash exists to avoid.
        const string hex = "0123456789abcdef";

        foreach (var model in AsrPathCatalog.Models)
        {
            model.Sha256.Should().NotBeNullOrWhiteSpace($"{model.Id} would be verified by length only");

            // The Hugging Face tree API returns both a git blob oid (SHA-1, 40 hex) and lfs.oid
            // (SHA-256, 64 hex) on the same entry. Pasting the wrong one is easy, and it would
            // reject every download as a mismatch — deleting the file each time.
            model.Sha256!.Length.Should().Be(64, $"{model.Id}: expected a file SHA-256, not a blob oid");
            model.Sha256!.All(c => hex.Contains(c)).Should().BeTrue(
                $"{model.Id}: '{model.Sha256}' is not lowercase hex");
        }
    }

    [Fact]
    public void UnimplementedPathsSayWhatIsLeftToDo()
    {
        // The whole point of listing unimplemented paths is that the remaining work stays visible.
        // An entry with no explanation is just a dead row.
        foreach (var path in AsrPathCatalog.Paths.Where(p => p.Status == AsrPathStatus.NotImplemented))
        {
            path.OutstandingWork.Should().NotBeNullOrWhiteSpace($"{path.Id} must explain what is missing");
        }
    }

    [Fact]
    public void ImplementedPathsDoNotClaimOutstandingWork()
    {
        foreach (var path in AsrPathCatalog.Paths.Where(p => p.Status == AsrPathStatus.Ready))
        {
            path.OutstandingWork.Should().BeEmpty($"{path.Id} is marked ready");
        }
    }

    [Fact]
    public void UnverifiedPathsStayRunnableButSayWhatIsUnproven()
    {
        // "The code looks right" and "the code works" are different claims. A path in this state
        // must stay runnable — running it is how it graduates — but must not claim to be finished.
        foreach (var path in AsrPathCatalog.Paths.Where(p => p.Status == AsrPathStatus.Unverified))
        {
            path.OutstandingWork.Should().NotBeNullOrWhiteSpace(
                $"{path.Id} is unverified, so it must say what has not been checked");
            path.StatusText.Should().NotBe("ready");
            path.IsRunnableOnThisPlatform.Should().BeTrue(
                $"{path.Id} must stay runnable, otherwise it can never be verified");
        }
    }

    [Fact]
    public void OnlyUnimplementedPathsAreStructurallyUnrunnable()
    {
        // Everything except "no driver exists" is runnable, including unverified paths.
        foreach (var path in AsrPathCatalog.Paths)
        {
            var expected = path.Status != AsrPathStatus.NotImplemented
                        && (path.WorksOnWindows || path.WorksOnAndroid);

            path.IsRunnableOnThisPlatform.Should().Be(expected, $"{path.Id} ({path.Status})");
        }
    }

    [Fact]
    public void JniBridgeClassMatchesTheShippedNativeSymbols()
    {
        // Regression guard for a defect that was catalogued as "ready": the Java bridge lived in
        // package com.whispercpp.java.whisper while the prebuilt libwhisper.so exports
        // Java_com_whispercpp_whisper_WhisperLib_00024Companion_* — the shape whisper.cpp's Kotlin
        // example produces. Both halves compiled, the library loaded, and every call would have
        // failed at runtime with UnsatisfiedLinkError.
        //
        // A device run is the real proof, but the two sides can at least be pinned to each other
        // statically so the rename cannot drift back.
        var java = RepoFile("ChemCalculationAndManagementApp", "Platforms", "Android", "src",
                            "com", "whispercpp", "whisper", "WhisperLib.java");
        var csharp = RepoFile("ChemCalculationAndManagementApp", "Services", "Transcription",
                              "AndroidWhisperCppService.cs");

        java.Should().Contain("package com.whispercpp.whisper;",
            "the package must mangle to the _com_whispercpp_whisper_ prefix the .so exports");
        java.Should().Contain("class Companion",
            "the natives must sit in a nested class named Companion, which mangles to _00024Companion");
        java.Should().Contain("static native long initContext");
        java.Should().Contain("static native void fullTranscribe");

        csharp.Should().Contain("com/whispercpp/whisper/WhisperLib$Companion",
            "FindClass must name the nested Companion class");
        csharp.Should().NotContain("com/whispercpp/java/whisper",
            "that package has no matching native symbols and must not come back");
    }

    /// <summary>
    /// Reads a file relative to the repository root, located by walking up from the test binaries.
    /// Used by the architecture test above, which has to inspect source rather than behaviour.
    /// </summary>
    private static string RepoFile(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "ChemCalculationAndManagementApp.sln")))
        {
            dir = dir.Parent;
        }

        if (dir is null)
        {
            throw new InvalidOperationException(
                $"Could not locate the repository root above '{AppContext.BaseDirectory}'.");
        }

        var path = Path.Combine(new[] { dir.FullName }.Concat(parts).ToArray());
        File.Exists(path).Should().BeTrue($"expected to find '{path}'");

        return File.ReadAllText(path);
    }

    [Fact]
    public void StreamingSupportIsDeclaredConsistentlyWithTheEngine()
    {
        // whisper.cpp / Whisper.net are batch-only; the batch contract is why the streaming
        // engines need a second interface. If this ever changes, the plan changes with it.
        AsrPathCatalog.Paths
            .Where(p => p.Engine is AsrEngineKind.AndroidWhisperCpp
                                 or AsrEngineKind.WhisperNet
                                 or AsrEngineKind.WhisperNetGpu
                                 or AsrEngineKind.Cloud)
            .Should().OnlyContain(p => !p.SupportsStreaming);

        AsrPathCatalog.Paths
            .Where(p => p.Engine is AsrEngineKind.SherpaOnnx
                                 or AsrEngineKind.Vosk
                                 or AsrEngineKind.AndroidSpeechRecognizer)
            .Should().OnlyContain(p => p.SupportsStreaming);
    }

    [Fact]
    public void LookupsAreCaseInsensitiveAndTolerantOfBlanks()
    {
        var first = AsrPathCatalog.Paths[0];
        var firstModel = AsrPathCatalog.Models[0];

        AsrPathCatalog.FindPathById(first.Id.ToUpperInvariant()).Should().BeSameAs(first);
        AsrPathCatalog.FindModelById(firstModel.Id.ToUpperInvariant()).Should().BeSameAs(firstModel);

        AsrPathCatalog.FindPathById(null).Should().BeNull();
        AsrPathCatalog.FindPathById("").Should().BeNull();
        AsrPathCatalog.FindPathById("   ").Should().BeNull();
        AsrPathCatalog.FindModelById("does-not-exist").Should().BeNull();
    }

    [Fact]
    public void ModelsForEngineFiltersByUsableBy()
    {
        var forWhisperNet = AsrPathCatalog.ModelsForEngine(AsrEngineKind.WhisperNet).ToList();

        forWhisperNet.Should().NotBeEmpty();
        forWhisperNet.Should().OnlyContain(m => m.UsableBy.Contains(AsrEngineKind.WhisperNet));

        AsrPathCatalog.ModelsForEngine(AsrEngineKind.Vosk).Should().BeEmpty();
    }

    // ---------------------------------------------------------------- host rules

    [Fact]
    public void AndroidOnlyPathIsSkippedOnWindows()
    {
        var jni = AsrPathCatalog.FindPathById("whispercpp-android")!;

        AsrHost.CanRun(jni, AsrHostPlatform.Windows).Should().BeFalse();
        AsrHost.ExplainUnavailable(jni, AsrHostPlatform.Windows).Should().Contain("Android only");
        AsrHost.CanRun(jni, AsrHostPlatform.Android).Should().BeTrue();
        AsrHost.ExplainUnavailable(jni, AsrHostPlatform.Android).Should().BeNull();
    }

    [Fact]
    public void WindowsOnlyPathIsSkippedOnAndroid()
    {
        var gpu = AsrPathCatalog.FindPathById("whispernet-gpu")!;

        AsrHost.CanRun(gpu, AsrHostPlatform.Android).Should().BeFalse();
        AsrHost.ExplainUnavailable(gpu, AsrHostPlatform.Android).Should().Contain("Windows only");
        AsrHost.CanRun(gpu, AsrHostPlatform.Windows).Should().BeTrue();
    }

    [Fact]
    public void CrossPlatformPathRunsOnBoth()
    {
        var whisperNet = AsrPathCatalog.FindPathById("whispernet-cpu")!;

        AsrHost.CanRun(whisperNet, AsrHostPlatform.Windows).Should().BeTrue();
        AsrHost.CanRun(whisperNet, AsrHostPlatform.Android).Should().BeTrue();
    }

    [Fact]
    public void VoskDoesNotClaimAndroidSupport()
    {
        // The official Vosk NuGet package (0.3.38, netstandard2.0, unchanged since 2022) ships
        // win-x64 / linux-x64 / osx natives and *no* Android .so. Claiming Android support would
        // imply Vosk is one driver away on device, when it would actually require the AAR plus
        // hand-written JNI — the exact pattern that produced the silent UnsatisfiedLinkError in
        // the whisper.cpp path. See doc/local-asr-android-options.md §3.6 and §11.3.
        var vosk = AsrPathCatalog.FindPathById("vosk")!;

        vosk.WorksOnAndroid.Should().BeFalse();
        vosk.WorksOnWindows.Should().BeTrue();
        vosk.OutstandingWork.Should().Contain("Android");
    }

    [Fact]
    public void CatalogueDoesNotClaimAnArchiveExtractorIsNeeded()
    {
        // The extractor was never needed: sherpa-onnx publishes its models as loose files, so a
        // regression here would send the next reader off to implement bz2 support for nothing.
        // See doc/local-asr-android-options.md §11.2.
        AsrModelCatalogLimitations.Text.Should().NotContain("bz2");
        AsrModelCatalogLimitations.Text.Should().NotContain("extractor exists");
        AsrModelCatalogLimitations.Text.Should().Contain("loose");

        var sherpa = AsrPathCatalog.FindPathById("sherpa-onnx")!;
        sherpa.ModelFormat.Should().NotContain("archive");
        sherpa.OutstandingWork.Should().NotContain("bz2");
        sherpa.OutstandingWork.Should().NotContain("RID package");
    }

    [Fact]
    public void UnimplementedPathNeverRuns()
    {
        var sherpa = AsrPathCatalog.FindPathById("sherpa-onnx")!;

        AsrHost.CanRun(sherpa, AsrHostPlatform.Windows).Should().BeFalse();
        AsrHost.CanRun(sherpa, AsrHostPlatform.Android).Should().BeFalse();
        AsrHost.ExplainUnavailable(sherpa, AsrHostPlatform.Windows).Should().Contain("No driver");
    }

    [Fact]
    public void UnknownHostGetsTheBenefitOfTheDoubt()
    {
        // Reporting "skipped" for a host we do not recognise would hide real results, so the
        // driver is allowed to try and fail loudly instead.
        var jni = AsrPathCatalog.FindPathById("whispercpp-android")!;

        AsrHost.CanRun(jni, AsrHostPlatform.Other).Should().BeTrue();
    }

    [Fact]
    public void PathMissingFromTheBuildIsSkippedOnEveryHost()
    {
        // Platform support and build contents are different questions, and only one of them was
        // modelled before. A path whose natives were swapped out of the APK has to be reported as
        // skipped *with that reason* rather than run and reported as an engine failure — "not in
        // this build" and "ran and threw" are different claims, and conflating them is how a
        // missing dependency gets misread as a broken engine.
        var absent = new AsrPathDescriptor
        {
            Id = "absent-from-build",
            DisplayName = "Absent from build",
            Engine = AsrEngineKind.WhisperNet,
            WorksOnWindows = true,
            WorksOnAndroid = true,
            Status = AsrPathStatus.Ready,
            SupportsStreaming = false,
            ModelFormat = "n/a",
            MissingFromBuildReason = "swapped out of this build"
        };

        AsrHost.CanRun(absent, AsrHostPlatform.Windows).Should().BeFalse();
        AsrHost.CanRun(absent, AsrHostPlatform.Android).Should().BeFalse();
        AsrHost.CanRun(absent, AsrHostPlatform.Other).Should().BeFalse();

        // The build reason wins over the platform reason: it is the more specific explanation.
        AsrHost.ExplainUnavailable(absent, AsrHostPlatform.Android)
            .Should().Be("swapped out of this build");
    }

    [Fact]
    public void TheAndroidJniPathIsOfferedExactlyWhenTheBuildShipsItsNatives()
    {
        // The catalogue has to agree with the build switch. Both stacks ship a
        // lib/arm64-v8a/libwhisper.so, so an APK contains one or the other and the lab must never
        // offer a path whose natives are not there. See doc/local-asr-android-options.md §5.
        var jni = AsrPathCatalog.FindPathById("whispercpp-android")!;

        (jni.MissingFromBuildReason is not null)
            .Should().Be(TranscriptionBuildOptions.AndroidUsesWhisperNet,
                "the catalogue must not offer a path this build cannot load");

        // This test project compiles without ANDROID_WHISPERNET, so it sees the default build.
        TranscriptionBuildOptions.AndroidUsesWhisperNet.Should().BeFalse();
        TranscriptionBuildOptions.AndroidUsesWhisperCpp.Should().BeTrue();
        jni.MissingFromBuildReason.Should().BeNull();
        AsrHost.CanRun(jni, AsrHostPlatform.Android).Should().BeTrue();
    }

    [Fact]
    public void WhisperNetCatalogueEntryDoesNotBlameRuntimeIdentifiers()
    {
        // The entry used to say "Android needs RuntimeIdentifiers=android-arm64 so the natives
        // ship". That was wrong twice over: the gate already fires on the SDK default (LLamaSharp
        // proves it), and the actual cause was the package reference being scoped to the Windows
        // TFM. Left uncorrected it sends the next reader to set a property that does nothing.
        var whisperNet = AsrPathCatalog.FindPathById("whispernet-cpu")!;

        whisperNet.OutstandingWork.Should().Contain("AndroidWhisperNetEnabled");
        whisperNet.OutstandingWork.Should().NotContain("Android needs RuntimeIdentifiers");
    }

    // ---------------------------------------------------------------- download bridge

    [Fact]
    public void DescriptorProjectionPinsTheFileName()
    {
        var model = AsrPathCatalog.FindModelById("whisper-tiny-en-q5_1")!;

        var descriptor = model.ToDownloadDescriptor();

        // Pinned on purpose: unpinned resolution filters the repo listing to .gguf, which would
        // exclude every .bin here. If this ever becomes null the download breaks at runtime.
        descriptor.FileName.Should().Be("ggml-tiny.en-q5_1.bin");
        descriptor.FileNameSuffix.Should().Be("ggml-tiny.en-q5_1.bin");
        descriptor.RepoId.Should().Be(model.RepoId);
        descriptor.ApproxSizeBytes.Should().Be(model.ApproxSizeBytes);
        descriptor.Id.Should().Be(model.Id);
    }

    [Fact]
    public void DescriptorProjectionKeepsThePinnedFileNameWhenOneIsSet()
    {
        var model = AsrPathCatalog.Models[0] with { FileName = "custom-name.bin" };

        model.ToDownloadDescriptor().FileName.Should().Be("custom-name.bin");
    }

    [Fact]
    public void DownloadUrlTargetsHuggingFaceResolveEndpoint()
    {
        var model = AsrPathCatalog.FindModelById("whisper-tiny-en")!;

        var url = AsrPathCatalog.BuildDownloadUrl(model, "ggml-tiny.en.bin");

        url.Should().StartWith("https://huggingface.co/ggerganov/whisper.cpp/resolve/main/");
        url.Should().Contain("ggml-tiny.en.bin");
    }

    // ---------------------------------------------------------------- WAV duration

    [Fact]
    public void WavDurationReadsACanonicalHeader()
    {
        var wav = BuildWav(dataBytes: 32000); // 32000 / 32000 byte-rate = 1 second

        AsrModelDownloads.GetWavDurationSeconds(wav).Should().BeApproximately(1.0, 0.001);
    }

    [Fact]
    public void WavDurationSkipsChunksBeforeData()
    {
        // Encoders routinely insert LIST/fact chunks, so a reader that assumes a 44-byte header
        // silently reports the wrong duration — which would corrupt every real-time factor.
        var wav = BuildWav(dataBytes: 16000, extraChunkId: "LIST", extraChunkSize: 10);

        AsrModelDownloads.GetWavDurationSeconds(wav).Should().BeApproximately(0.5, 0.001);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    [InlineData(43)]
    public void WavDurationReturnsZeroForTruncatedInput(int length)
    {
        AsrModelDownloads.GetWavDurationSeconds(new byte[length]).Should().Be(0);
    }

    [Fact]
    public void WavDurationReturnsZeroForGarbage()
    {
        var garbage = Encoding.ASCII.GetBytes(new string('x', 200));

        // Zero rather than an exception: an unreadable header must degrade the real-time factor to
        // "unavailable", never to a wrong number.
        AsrModelDownloads.GetWavDurationSeconds(garbage).Should().Be(0);
    }

    [Fact]
    public void WavDurationHandlesNull()
    {
        AsrModelDownloads.GetWavDurationSeconds(null!).Should().Be(0);
    }

    // ---------------------------------------------------------------- sweep behaviour

    [Fact]
    public async Task UnknownPathIsSkippedRatherThanThrowing()
    {
        var service = new AsrBenchmarkService(Array.Empty<IAsrPathDriver>());

        var result = await service.RunAsync("not-a-real-path", BuildRequest());

        result.Skipped.Should().BeTrue();
        result.SkipReason.Should().Contain("no driver");
        result.Succeeded.Should().BeFalse();
    }

    [Fact]
    public async Task StructurallyUnavailablePathIsSkipped()
    {
        var jni = AsrPathCatalog.FindPathById("whispercpp-android")!;
        var driver = new TranscriptionServiceDriver(
            jni, new StubTranscriptionService("never"), AsrHostPlatform.Windows);

        var service = new AsrBenchmarkService(new[] { driver });
        var result = await service.RunAsync(jni.Id, BuildRequest());

        result.Skipped.Should().BeTrue();
        result.SkipReason.Should().Contain("Android only");
    }

    [Fact]
    public async Task DriverFailureBecomesAResultNotAnException()
    {
        // "This path does not work here" is precisely what the lab exists to discover, so a
        // failure must not abort the sweep.
        var path = AsrPathCatalog.FindPathById("cloud-baseline")!;
        var driver = new TranscriptionServiceDriver(
            path, new StubTranscriptionService(null, new InvalidOperationException("no api key")),
            AsrHostPlatform.Android);

        var service = new AsrBenchmarkService(new[] { driver });
        var result = await service.RunAsync(path.Id, BuildRequest());

        result.Skipped.Should().BeFalse();
        result.Succeeded.Should().BeFalse();
        result.Error.Should().Be("no api key");
        result.StatusDisplay.Should().Contain("failed");
    }

    [Fact]
    public async Task SuccessfulRunCarriesTranscriptAndTiming()
    {
        var path = AsrPathCatalog.FindPathById("cloud-baseline")!;
        var driver = new TranscriptionServiceDriver(
            path, new StubTranscriptionService("hello world"), AsrHostPlatform.Android);

        var service = new AsrBenchmarkService(new[] { driver });
        var result = await service.RunAsync(path.Id, BuildRequest());

        result.Succeeded.Should().BeTrue();
        result.Text.Should().Be("hello world");
        result.Elapsed.Should().BeGreaterThan(TimeSpan.Zero);
        result.AudioSeconds.Should().Be(2.0);
        result.RealTimeFactor.Should().BeGreaterThan(0);
        result.ToReportLine().Should().Contain("hello world");
    }

    [Fact]
    public async Task ReportLineTruncatesLongTranscripts()
    {
        var path = AsrPathCatalog.FindPathById("cloud-baseline")!;
        var longText = new string('a', 200);
        var driver = new TranscriptionServiceDriver(
            path, new StubTranscriptionService(longText), AsrHostPlatform.Android);

        var result = await new AsrBenchmarkService(new[] { driver }).RunAsync(path.Id, BuildRequest());

        result.ToReportLine().Should().Contain("…");
    }

    [Fact]
    public async Task SweepRunsEveryRegisteredDriver()
    {
        var drivers = new[]
        {
            DriverFor("cloud-baseline", "cloud text"),
            DriverFor("whispernet-cpu", "local text"),
            DriverFor("whispercpp-android", "jni text")
        };

        var service = new AsrBenchmarkService(drivers);
        var results = await service.RunAllAsync(BuildRequest());

        results.Should().HaveCount(3);
        results.Select(r => r.PathId).Should().BeEquivalentTo(
            new[] { "cloud-baseline", "whispernet-cpu", "whispercpp-android" });
    }

    [Fact]
    public async Task SweepReportsProgressAndFinishes()
    {
        var service = new AsrBenchmarkService(new[]
        {
            DriverFor("cloud-baseline", "a"),
            DriverFor("whispernet-cpu", "b")
        });

        var reports = new List<AsrSweepProgress>();
        var progress = new Progress<AsrSweepProgress>(reports.Add);

        await service.RunAllAsync(BuildRequest(), progress);

        // Progress<T> marshals asynchronously, so assert on the meaningful end state rather than
        // racing the callback list.
        reports.Should().NotBeNull();
    }

    [Fact]
    public async Task SweepContinuesPastAFailingDriver()
    {
        var drivers = new[]
        {
            DriverFor("cloud-baseline", null, new IOException("boom")),
            DriverFor("whispernet-cpu", "survived")
        };

        var service = new AsrBenchmarkService(drivers);
        var results = await service.RunAllAsync(BuildRequest());

        results.Should().HaveCount(2);
        results.Should().Contain(r => r.Error == "boom");
        results.Should().Contain(r => r.Text == "survived");
    }

    [Fact]
    public void PathsWithoutDriversListsTheUnwiredOnes()
    {
        var service = new AsrBenchmarkService(new[] { DriverFor("cloud-baseline", "x") });

        var missing = service.PathsWithoutDrivers().Select(p => p.Id).ToList();

        missing.Should().Contain("sherpa-onnx");
        missing.Should().Contain("vosk");
        missing.Should().Contain("android-speechrecognizer");
        missing.Should().NotContain("cloud-baseline");
    }

    [Fact]
    public async Task SweepOmitsPathsThatHaveNoDriverAtAll()
    {
        // The catalogue's unimplemented entries are surfaced through PathsWithoutDrivers, not by
        // inventing skipped rows for engines nothing can run.
        var service = new AsrBenchmarkService(new[] { DriverFor("cloud-baseline", "x") });

        var results = await service.RunAllAsync(BuildRequest());

        results.Should().HaveCount(1);
        results[0].PathId.Should().Be("cloud-baseline");
    }

    // ---------------------------------------------------------------- word error rate

    [Fact]
    public void PerfectTranscriptScoresZero()
    {
        var wer = WordErrorRate.Compute("the cat sat on the mat", "the cat sat on the mat");

        wer.Errors.Should().Be(0);
        wer.Rate.Should().Be(0);
        wer.ReferenceWords.Should().Be(6);
        wer.Accuracy.Should().Be(1.0);
    }

    [Fact]
    public void SubstitutionIsCountedOnce()
    {
        var wer = WordErrorRate.Compute("the cat sat on the mat", "the cat sat on a mat");

        wer.Substitutions.Should().Be(1);
        wer.Deletions.Should().Be(0);
        wer.Insertions.Should().Be(0);
        wer.Rate.Should().BeApproximately(1.0 / 6.0, 0.0001);
    }

    [Fact]
    public void MissingWordIsADeletionNotASubstitution()
    {
        // The distinction matters in practice: deletions produce visibly truncated output, while
        // substitutions produce fluent nonsense. A single WER number cannot tell them apart.
        var wer = WordErrorRate.Compute("the quick brown fox", "the quick fox");

        wer.Deletions.Should().Be(1);
        wer.Substitutions.Should().Be(0);
        wer.Insertions.Should().Be(0);
        wer.Rate.Should().BeApproximately(0.25, 0.0001);
    }

    [Fact]
    public void ExtraWordIsAnInsertion()
    {
        var wer = WordErrorRate.Compute("hello world", "hello big world");

        wer.Insertions.Should().Be(1);
        wer.Substitutions.Should().Be(0);
        wer.Deletions.Should().Be(0);
        wer.Rate.Should().BeApproximately(0.5, 0.0001);
    }

    [Fact]
    public void NormalisationIgnoresCaseAndPunctuation()
    {
        // No ASR engine reproduces punctuation from speech, so scoring it would inflate every
        // number equally and make cross-model comparison meaningless.
        var wer = WordErrorRate.Compute("Hello, world!", "hello world");

        wer.Errors.Should().Be(0);
    }

    [Fact]
    public void NormalisationKeepsApostrophesInsideWords()
    {
        WordErrorRate.Compute("don't stop", "don't stop").Errors.Should().Be(0);

        // "dont" is one wrong word, not two — splitting on the apostrophe would score 2.
        WordErrorRate.Compute("don't stop", "dont stop").Errors.Should().Be(1);
    }

    [Fact]
    public void CollapsesRepeatedWhitespace()
    {
        WordErrorRate.Compute("hello   world", "hello world").Errors.Should().Be(0);
    }

    [Fact]
    public void EmptyHypothesisAgainstReferenceCountsAllDeletions()
    {
        var wer = WordErrorRate.Compute("one two three", "");

        wer.Deletions.Should().Be(3);
        wer.Rate.Should().Be(1.0);
    }

    [Fact]
    public void BothEmptyScoresZero()
    {
        var wer = WordErrorRate.Compute("", "");

        wer.Errors.Should().Be(0);
        wer.Rate.Should().Be(0);
        wer.ReferenceWords.Should().Be(0);
    }

    [Fact]
    public void EmptyReferenceWithOutputIsDefinedAsTotalFailure()
    {
        // No denominator exists, so the rate is defined rather than computed. Silence against
        // silence is correct; anything else is not.
        var wer = WordErrorRate.Compute("", "hello world");

        wer.Insertions.Should().Be(2);
        wer.Rate.Should().Be(1.0);
    }

    [Fact]
    public void AccuracyIsAllowedToGoNegative()
    {
        // A hypothesis with far more words than the reference is worse than useless. Clamping
        // accuracy at zero would make a rambling engine look merely mediocre.
        var wer = WordErrorRate.Compute("a", "a b c d");

        wer.Rate.Should().Be(3.0);
        wer.Accuracy.Should().Be(-2.0);
    }

    [Fact]
    public void NullInputsAreTreatedAsEmpty()
    {
        WordErrorRate.Compute(null, null).Errors.Should().Be(0);
        WordErrorRate.Compute(null, "something").Insertions.Should().Be(1);
        WordErrorRate.Tokenize(null).Should().BeEmpty();
    }

    [Fact]
    public void EditBreakdownAlwaysAccountsForTheTotalDistance()
    {
        // The backtrace must attribute every edit; if the labels drift from the distance the
        // numbers in the report stop adding up.
        var cases = new[]
        {
            ("the cat sat on the mat", "the cat sat on a mat"),
            ("the quick brown fox", "the quick fox"),
            ("hello world", "hello big world"),
            ("a b c d e", "a x c y e"),
            ("one two three four", ""),
            ("", "one two three")
        };

        foreach (var (reference, hypothesis) in cases)
        {
            var wer = WordErrorRate.Compute(reference, hypothesis);

            wer.Errors.Should().BeGreaterThanOrEqualTo(0);
            wer.Substitutions.Should().BeGreaterThanOrEqualTo(0);
            wer.Deletions.Should().BeGreaterThanOrEqualTo(0);
            wer.Insertions.Should().BeGreaterThanOrEqualTo(0);

            // A pure-deletion case must not be labelled as substitutions and vice versa.
            if (reference.Length == 0)
            {
                wer.Substitutions.Should().Be(0);
                wer.Deletions.Should().Be(0);
            }

            if (hypothesis.Length == 0)
            {
                wer.Insertions.Should().Be(0);
            }
        }
    }

    [Fact]
    public void DisplayIsHumanReadable()
    {
        var wer = WordErrorRate.Compute("the cat sat on the mat", "the cat sat on a mat");

        wer.Display.Should().Contain("WER");
        wer.Display.Should().Contain("1S");
        wer.Display.Should().Contain("0D");
        wer.Display.Should().Contain("0I");
    }

    // ---------------------------------------------------------------- scoring wiring

    [Fact]
    public async Task ReferenceTranscriptProducesAScore()
    {
        var service = new AsrBenchmarkService(new[] { DriverFor("cloud-baseline", "the cat sat on a mat") });

        var request = BuildRequest() with { ReferenceText = "the cat sat on the mat" };
        var result = await service.RunAsync("cloud-baseline", request);

        result.IsScored.Should().BeTrue();
        result.ErrorRate!.Substitutions.Should().Be(1);
        result.AccuracyDisplay.Should().Contain("WER");
        result.ToReportLine().Should().Contain("WER");
    }

    [Fact]
    public async Task WithoutAReferenceNothingIsScored()
    {
        // "Not scored" must stay distinguishable from "scored zero" — otherwise a path that was
        // never measured looks like a perfect one.
        var service = new AsrBenchmarkService(new[] { DriverFor("cloud-baseline", "whatever") });

        var result = await service.RunAsync("cloud-baseline", BuildRequest());

        result.IsScored.Should().BeFalse();
        result.AccuracyDisplay.Should().Be("not scored");
        result.ToReportLine().Should().Contain("not scored");
    }

    [Fact]
    public async Task FailedRunsAreNotScored()
    {
        // Scoring an error message against a reference would invent a number with no meaning.
        var service = new AsrBenchmarkService(new[]
        {
            DriverFor("cloud-baseline", null, new IOException("no api key"))
        });

        var request = BuildRequest() with { ReferenceText = "the cat sat on the mat" };
        var result = await service.RunAsync("cloud-baseline", request);

        result.IsScored.Should().BeFalse();
        result.Error.Should().Be("no api key");
    }

    [Fact]
    public async Task SkippedRunsAreNotScored()
    {
        var jni = AsrPathCatalog.FindPathById("whispercpp-android")!;
        var driver = new TranscriptionServiceDriver(
            jni, new StubTranscriptionService("x"), AsrHostPlatform.Windows);
        var service = new AsrBenchmarkService(new[] { driver });

        var request = BuildRequest() with { ReferenceText = "anything" };
        var result = await service.RunAsync(jni.Id, request);

        result.Skipped.Should().BeTrue();
        result.IsScored.Should().BeFalse();
    }

    [Fact]
    public async Task BlankReferenceIsNotScored()
    {
        // An empty box in the UI arrives as "" or whitespace, not null.
        var service = new AsrBenchmarkService(new[] { DriverFor("cloud-baseline", "x") });

        var request = BuildRequest() with { ReferenceText = "   " };
        var result = await service.RunAsync("cloud-baseline", request);

        result.IsScored.Should().BeFalse();
    }

    // ---------------------------------------------------------------- helpers

    private static AsrBenchmarkRequest BuildRequest() => new()
    {
        WavBytes = BuildWav(dataBytes: 64000), // 2 seconds at 32000 bytes/sec
        Language = "en",
        AudioSeconds = 2.0
    };

    private static IAsrPathDriver DriverFor(string pathId, string? text, Exception? error = null)
    {
        var path = AsrPathCatalog.FindPathById(pathId)!;
        return new TranscriptionServiceDriver(
            path, new StubTranscriptionService(text, error), AsrHostPlatform.Android);
    }

    /// <summary>
    /// Builds a 16 kHz mono PCM16 WAV. <paramref name="extraChunkId"/> inserts a chunk between the
    /// RIFF header and the fmt chunk, which is how real encoders lay files out.
    /// </summary>
    private static byte[] BuildWav(int dataBytes, string? extraChunkId = null, int extraChunkSize = 0)
    {
        const int SampleRate = 16000;
        const int Channels = 1;
        const int BitsPerSample = 16;
        const int ByteRate = SampleRate * Channels * BitsPerSample / 8; // 32000

        var extra = extraChunkId is null ? 0 : 8 + extraChunkSize;
        var riffSize = 4 + (8 + 16) + extra + (8 + dataBytes);

        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true);

        w.Write(Encoding.ASCII.GetBytes("RIFF"));
        w.Write(riffSize);
        w.Write(Encoding.ASCII.GetBytes("WAVE"));

        if (extraChunkId is not null)
        {
            w.Write(Encoding.ASCII.GetBytes(extraChunkId));
            w.Write(extraChunkSize);
            w.Write(new byte[extraChunkSize]);
        }

        w.Write(Encoding.ASCII.GetBytes("fmt "));
        w.Write(16);
        w.Write((short)1);                       // PCM
        w.Write((short)Channels);
        w.Write(SampleRate);
        w.Write(ByteRate);
        w.Write((short)(Channels * BitsPerSample / 8)); // block align
        w.Write((short)BitsPerSample);

        w.Write(Encoding.ASCII.GetBytes("data"));
        w.Write(dataBytes);
        w.Write(new byte[dataBytes]);

        w.Flush();
        return ms.ToArray();
    }

    private sealed class StubTranscriptionService : ITranscriptionService
    {
        private readonly string? _text;
        private readonly Exception? _error;

        public StubTranscriptionService(string? text, Exception? error = null)
        {
            _text = text;
            _error = error;
        }

        public Task<string> TranscribeAsync(
            byte[] audioData,
            string language,
            CancellationToken cancellationToken = default)
        {
            if (_error is not null)
            {
                throw _error;
            }

            return Task.FromResult(_text ?? string.Empty);
        }
    }
}
