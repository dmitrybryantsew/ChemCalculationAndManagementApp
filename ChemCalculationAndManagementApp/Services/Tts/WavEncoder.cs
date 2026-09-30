using System;
using System.IO;

namespace ChemCalculationAndManagementApp.Services.Tts
{
    /// <summary>
    /// Turns the float samples sherpa-onnx produces into a WAV container that a platform audio
    /// player will accept.
    ///
    /// This is a separate, pure class rather than a few lines inside the sherpa backend for one
    /// reason: it is the only part of that backend that can be tested without a model file, a native
    /// library or a speaker. sherpa hands back <c>float[]</c> in [-1, 1] at a model-specific sample
    /// rate, and both mistakes available here — a wrong header length and a wrong sample-rate field —
    /// produce a file that plays at the wrong speed or not at all, with no exception anywhere. So the
    /// arithmetic is pinned by tests instead of trusted.
    /// </summary>
    public static class WavEncoder
    {
        private const int BitsPerSample = 16;
        private const int Channels = 1;
        private const int HeaderBytes = 44;

        /// <summary>
        /// Encode mono float samples as a 16-bit PCM WAV.
        ///
        /// Samples are clamped before conversion: a model's output can exceed [-1, 1] slightly, and
        /// <c>(short)</c> on an out-of-range float is an unchecked conversion whose result is
        /// implementation-defined. Clamping makes the loudest possible input produce the loudest
        /// possible sample rather than a wrap-around click.
        /// </summary>
        public static byte[] Encode(float[] samples, int sampleRate)
        {
            if (samples is null)
            {
                throw new ArgumentNullException(nameof(samples));
            }

            if (sampleRate <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(sampleRate), sampleRate,
                    "Sample rate must be positive; a zero here produces a WAV no player will open.");
            }

            var dataBytes = samples.Length * sizeof(short);
            var buffer = new byte[HeaderBytes + dataBytes];
            var stream = new MemoryStream(buffer);
            var writer = new BinaryWriter(stream);

            // RIFF chunk
            writer.Write(new[] { 'R', 'I', 'F', 'F' });
            writer.Write(36 + dataBytes);            // ChunkSize = 36 + Subchunk2Size
            writer.Write(new[] { 'W', 'A', 'V', 'E' });

            // fmt subchunk
            writer.Write(new[] { 'f', 'm', 't', ' ' });
            writer.Write(16);                        // Subchunk1Size for PCM
            writer.Write((short)1);                  // AudioFormat 1 = PCM
            writer.Write((short)Channels);
            writer.Write(sampleRate);
            writer.Write(sampleRate * Channels * BitsPerSample / 8);   // ByteRate
            writer.Write((short)(Channels * BitsPerSample / 8));       // BlockAlign
            writer.Write((short)BitsPerSample);

            // data subchunk
            writer.Write(new[] { 'd', 'a', 't', 'a' });
            writer.Write(dataBytes);

            foreach (var sample in samples)
            {
                var clamped = sample > 1f ? 1f : sample < -1f ? -1f : sample;
                // 32767 rather than 32768: the latter overflows short at exactly 1.0f.
                writer.Write((short)Math.Round(clamped * 32767f));
            }

            writer.Flush();
            return buffer;
        }

        /// <summary>
        /// True when <paramref name="bytes"/> begins with a RIFF/WAVE header of the shape
        /// <see cref="Encode"/> produces. Used by tests and by diagnostics on device, where the
        /// alternative is a silent no-play with no error to read.
        /// </summary>
        public static bool LooksLikeWav(byte[] bytes)
        {
            if (bytes is null || bytes.Length < HeaderBytes)
            {
                return false;
            }

            return bytes[0] == 'R' && bytes[1] == 'I' && bytes[2] == 'F' && bytes[3] == 'F'
                   && bytes[8] == 'W' && bytes[9] == 'A' && bytes[10] == 'V' && bytes[11] == 'E';
        }
    }
}
