using System;
using System.IO;
using System.Threading.Tasks;
using ChemCalculationAndManagementApp.Services.Tts;
using FluentAssertions;
using Xunit;

namespace ChemCalculationAndManagementApp.Tests.Services
{
    /// <summary>
    /// The WAV container. This is the one part of the sherpa backend that is testable without a model,
    /// a native library or a speaker, and it is also the part where a mistake is silent: a wrong
    /// length field or a wrong sample rate produces a file that opens and plays at the wrong speed, or
    /// does not open at all, with no exception raised anywhere. So the byte layout is asserted rather
    /// than trusted.
    /// </summary>
    public class WavEncoderTests
    {
        private const int SampleRate = 22050;

        private static float[] Silence(int n) => new float[n];

        [Fact]
        public void Encode_WritesRiffWaveHeader()
        {
            var wav = WavEncoder.Encode(Silence(10), SampleRate);

            System.Text.Encoding.ASCII.GetString(wav, 0, 4).Should().Be("RIFF");
            System.Text.Encoding.ASCII.GetString(wav, 8, 4).Should().Be("WAVE");
            System.Text.Encoding.ASCII.GetString(wav, 12, 4).Should().Be("fmt ");
            System.Text.Encoding.ASCII.GetString(wav, 36, 4).Should().Be("data");
        }

        [Fact]
        public void Encode_DeclaresSizesThatMatchTheActualBuffer()
        {
            const int samples = 1000;
            var wav = WavEncoder.Encode(Silence(samples), SampleRate);

            var dataBytes = samples * 2;                       // 16-bit mono
            wav.Length.Should().Be(44 + dataBytes, "the header is 44 bytes and each sample is 2");

            BitConverter.ToInt32(wav, 4).Should().Be(36 + dataBytes, "RIFF ChunkSize excludes the first 8 bytes");
            BitConverter.ToInt32(wav, 40).Should().Be(dataBytes, "the data subchunk size");
        }

        [Fact]
        public void Encode_DeclaresTheSampleRateAndTheFieldsDerivedFromIt()
        {
            var wav = WavEncoder.Encode(Silence(4), SampleRate);

            BitConverter.ToInt16(wav, 20).Should().Be(1, "AudioFormat 1 is PCM");
            BitConverter.ToInt16(wav, 22).Should().Be(1, "mono");
            BitConverter.ToInt32(wav, 24).Should().Be(SampleRate);
            BitConverter.ToInt32(wav, 28).Should().Be(SampleRate * 2, "ByteRate = rate * channels * bytes/sample");
            BitConverter.ToInt16(wav, 32).Should().Be(2, "BlockAlign = channels * bytes/sample");
            BitConverter.ToInt16(wav, 34).Should().Be(16, "bits per sample");
        }

        [Fact]
        public void Encode_ClampsSamplesBeyondUnitRangeInsteadOfWrapping()
        {
            // A VITS model can emit slightly out-of-range values. An unchecked (short) cast on those
            // is the difference between a loud sample and an audible click from a sign flip.
            var wav = WavEncoder.Encode(new[] { 2.0f, -2.0f, 1.0f, -1.0f }, SampleRate);

            BitConverter.ToInt16(wav, 44).Should().Be(32767, "+2.0 clamps to full scale, not a wrap");
            BitConverter.ToInt16(wav, 46).Should().Be(-32767, "-2.0 clamps to negative full scale");
            BitConverter.ToInt16(wav, 48).Should().Be(32767, "exactly 1.0 must not overflow short");
            BitConverter.ToInt16(wav, 50).Should().Be(-32767);
        }

        [Fact]
        public void Encode_ScalesSamplesLinearlyWithinRange()
        {
            var wav = WavEncoder.Encode(new[] { 0f, 0.5f, -0.5f }, SampleRate);

            BitConverter.ToInt16(wav, 44).Should().Be(0);
            BitConverter.ToInt16(wav, 46).Should().Be(16384, "0.5 * 32767 rounds to 16384");
            BitConverter.ToInt16(wav, 48).Should().Be(-16384);
        }

        [Fact]
        public void Encode_WritesOneSamplePerInputValue()
        {
            var wav = WavEncoder.Encode(Silence(7), SampleRate);

            ((wav.Length - 44) / 2).Should().Be(7);
        }

        [Fact]
        public void Encode_RejectsANonPositiveSampleRate()
        {
            // Zero would produce a WAV no player opens, and the failure would appear at playback with
            // nothing in the log pointing here.
            var act = () => WavEncoder.Encode(Silence(1), 0);

            act.Should().Throw<ArgumentOutOfRangeException>();
        }

        [Fact]
        public void Encode_RejectsNullSamples() =>
            ((Action)(() => WavEncoder.Encode(null!, SampleRate))).Should().Throw<ArgumentNullException>();

        [Fact]
        public void LooksLikeWav_AcceptsItsOwnOutputAndRejectsOtherData()
        {
            WavEncoder.LooksLikeWav(WavEncoder.Encode(Silence(2), SampleRate)).Should().BeTrue();
            WavEncoder.LooksLikeWav(new byte[] { 1, 2, 3 }).Should().BeFalse("too short for a header");
            WavEncoder.LooksLikeWav(new byte[44]).Should().BeFalse("all zeroes is not RIFF");
            WavEncoder.LooksLikeWav(null!).Should().BeFalse();
        }
    }

    /// <summary>
    /// The compile-time half of backend selection. The runtime half — can the chosen backend speak
    /// right now? — belongs to <c>ITtsService.IsAvailable</c> and is asserted in the router tests.
    /// </summary>
    public class TtsBuildOptionsTests
    {
        [Fact]
        public void EffectiveBackend_FallsBackToPlatformForNullOrEmpty()
        {
            TtsBuildOptions.EffectiveBackend(null).Should().Be(TtsBuildOptions.PlatformBackend);
            TtsBuildOptions.EffectiveBackend("").Should().Be(TtsBuildOptions.PlatformBackend);
            TtsBuildOptions.EffectiveBackend("   ").Should().Be(TtsBuildOptions.PlatformBackend);
        }

        [Fact]
        public void EffectiveBackend_NormalisesUnknownValuesToPlatform()
        {
            // One function has to be the single answer to "which backend is selected", or the settings
            // UI can display a value the router would not honour.
            TtsBuildOptions.EffectiveBackend("Nonsense").Should().Be(TtsBuildOptions.PlatformBackend);
            TtsBuildOptions.EffectiveBackend("platform").Should().Be(TtsBuildOptions.PlatformBackend);
        }

        [Fact]
        public void EffectiveBackend_IsCaseInsensitiveAndTrimsForSherpa()
        {
            // Whatever this build's flag says, asking for Sherpa must resolve to a real backend —
            // Sherpa when the flag is on, Platform when it is not. Never the raw string back.
            var resolved = TtsBuildOptions.EffectiveBackend("  sHeRpA  ");

            resolved.Should().Be(TtsBuildOptions.SherpaAvailable
                ? TtsBuildOptions.SherpaBackend
                : TtsBuildOptions.PlatformBackend);
        }

        [Fact]
        public void SherpaAvailable_IsFalseInTheTestBuild()
        {
            // The test project defines no build flags, so this asserts the stub path is what gets
            // compiled. If it ever became true, SherpaTtsService would need sherpa-onnx at test time.
            TtsBuildOptions.SherpaAvailable.Should().BeFalse();
        }
    }

    /// <summary>
    /// Router behaviour on a host with no speaker, no engine and no model. Both backends compile to
    /// described stubs here, which is exactly the situation the router has to handle correctly: it
    /// must not dispatch into a backend that reports unavailable, and it must say something
    /// actionable when nothing can speak.
    /// </summary>
    public class TtsRouterServiceTests
    {
        private static TtsRouterService CreateRouter(string backend)
        {
            var settings = new LlmTestSettings { TtsBackend = backend };
            return new TtsRouterService(settings, new PlatformTtsService(), new SherpaTtsService());
        }

        [Fact]
        public void SelectedBackend_FollowsTheSetting()
        {
            CreateRouter("Platform").SelectedBackend.Should().Be(TtsBuildOptions.PlatformBackend);
            CreateRouter("Sherpa").SelectedBackend.Should().Be(TtsBuildOptions.PlatformBackend,
                "this build has no sherpa flag, so a stored Sherpa maps to the backend that exists");
        }

        [Fact]
        public void StubsReportThemselvesUnavailable()
        {
            // The invariant that makes the router safe: a backend whose real body is not compiled in
            // must never claim to be usable, or the router dispatches into a guaranteed throw.
            new PlatformTtsService().IsAvailable.Should().BeFalse();
            new SherpaTtsService().IsAvailable.Should().BeFalse();
        }

        [Fact]
        public void IsAvailable_IsFalseWhenNothingCanSpeak()
        {
            CreateRouter("Platform").IsAvailable.Should().BeFalse();
        }

        [Fact]
        public async Task SpeakAsync_WithNoUsableBackend_ThrowsAMessageThatSaysWhatToDo()
        {
            var router = CreateRouter("Platform");

            var act = async () => await router.SpeakAsync("hello");

            var ex = await act.Should().ThrowAsync<InvalidOperationException>();
            ex.Which.Message.Should().Contain("No text-to-speech backend is available");
        }

        [Fact]
        public async Task SpeakAsync_IgnoresEmptyTextInsteadOfFailing()
        {
            // The chat surface calls this unconditionally on a finished answer; an empty answer is
            // normal (a tool call that produced no prose) and must not surface as an error.
            var router = CreateRouter("Platform");

            await router.SpeakAsync("");
            await router.SpeakAsync("   ");

            router.LastBackendUsed.Should().BeNull("nothing was spoken");
        }

        [Fact]
        public async Task StopAsync_DoesNotThrowWhenNothingIsSpeaking()
        {
            var router = CreateRouter("Platform");

            // Called from teardown paths; an exception here would mask the real reason for teardown.
            await router.StopAsync();
        }

        [Fact]
        public void BackendName_ReportsTheBackendThatWouldRun()
        {
            CreateRouter("Platform").BackendName.Should().Be("Platform");
            CreateRouter("Sherpa").BackendName.Should().Be("Platform",
                "with no sherpa in this build the OS voice is what would actually speak");
        }
    }
}
