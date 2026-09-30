using ChemCalculationAndManagementApp.Services.Llm.Models;

namespace ChemCalculationAndManagementApp.Services.Asr;

/// <summary>
/// Bridges the ASR catalogue onto the existing model downloader.
///
/// The LLM side already has a resumable, hash-verifying, space-checking downloader with an atomic
/// promote step. Rather than write a second one, ASR models are projected into the descriptor type
/// that downloader already accepts.
/// </summary>
public static class AsrModelDownloads
{
    /// <summary>
    /// Projects an ASR model into a downloadable descriptor.
    ///
    /// <para><b>Why the file name is pinned.</b> The downloader resolves an unpinned name by
    /// filtering the Hugging Face listing to <c>.gguf</c> files, which would exclude every model
    /// here — whisper.cpp publishes <c>.bin</c>. Pinning the canonical upstream name skips that
    /// resolution entirely and needs no change to the LLM-side downloader. The names
    /// (<c>ggml-tiny.en.bin</c> and friends) are the canonical whisper.cpp artefacts and have been
    /// stable for years, so the usual objection to hardcoded names does not really apply.</para>
    ///
    /// <para><b>Why the tier is meaningless here.</b> <see cref="LocalModelTier"/> exists to warn
    /// that quantisation damages tool calling — a chat concern with no ASR equivalent. The value
    /// below is never read by the ASR lab; it only exists because the descriptor requires one.</para>
    /// </summary>
    public static LocalModelDescriptor ToDownloadDescriptor(this AsrModelDescriptor model) => new()
    {
        Id = model.Id,
        DisplayName = model.DisplayName,
        RepoId = model.RepoId,
        FileName = model.FileName ?? model.FileNameSuffix,
        FileNameSuffix = model.FileNameSuffix,
        ApproxSizeBytes = model.ApproxSizeBytes,
        Tier = LocalModelTier.Fastest,
        Sha256 = model.Sha256
    };

    /// <summary>
    /// Reads the duration of a 16 kHz mono PCM16 WAV, which is what every engine here consumes.
    /// Returns 0 when the header is not understood — the real-time factor then degrades to "—"
    /// rather than to a wrong number.
    /// </summary>
    public static double GetWavDurationSeconds(byte[] wav)
    {
        if (wav is null || wav.Length < 44)
        {
            return 0;
        }

        // Walk the chunk list rather than assuming the canonical 44-byte layout: encoders
        // routinely insert LIST/fact chunks before the data chunk.
        var offset = 12; // past "RIFF" + size + "WAVE"
        while (offset + 8 <= wav.Length)
        {
            var chunkId = System.Text.Encoding.ASCII.GetString(wav, offset, 4);
            var chunkSize = System.BitConverter.ToInt32(wav, offset + 4);

            if (chunkSize < 0)
            {
                return 0;
            }

            if (chunkId == "fmt ")
            {
                if (offset + 8 + 16 > wav.Length)
                {
                    return 0;
                }

                var byteRate = System.BitConverter.ToInt32(wav, offset + 8 + 8);
                if (byteRate <= 0)
                {
                    return 0;
                }

                // The data chunk follows, but its position varies, so keep walking and divide
                // when it is found.
                var dataOffset = offset + 8 + chunkSize + (chunkSize % 2);
                if (dataOffset + 8 <= wav.Length)
                {
                    var dataId = System.Text.Encoding.ASCII.GetString(wav, dataOffset, 4);
                    if (dataId == "data")
                    {
                        var dataSize = System.BitConverter.ToInt32(wav, dataOffset + 4);
                        return dataSize > 0 ? (double)dataSize / byteRate : 0;
                    }
                }

                return 0;
            }

            offset += 8 + chunkSize + (chunkSize % 2);
        }

        return 0;
    }
}
