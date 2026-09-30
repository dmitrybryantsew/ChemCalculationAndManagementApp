#if LLAMA_LOCAL
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using LLama;
using LLama.Abstractions;
using LLama.Common;
using LLama.Exceptions;
using LLama.Native;
using LLama.Sampling;

namespace ChemCalculationAndManagementApp.Services.Llm
{
    /// <summary>
    /// A stateless single-shot completion loop that runs against a context the <b>caller</b> owns.
    ///
    /// <para>
    /// This exists to replace LLamaSharp's <c>StatelessExecutor</c> for the local backend, and the
    /// reason is a crash rather than a preference. On 2026-09-30 the app died three times
    /// (04:22:51, 04:30:14, 04:37:32 — once per long chat, ~7 min apart) with an identical tombstone:
    /// </para>
    ///
    /// <code>
    /// signal 11 (SIGSEGV), code 1 (SEGV_MAPERR), fault addr 0x8
    /// Cause: null pointer dereference
    /// x0  0000000000000000
    /// #00 pc 0x135350  lib/arm64/libllama.so (llama_n_ctx)
    /// #01 pc 0x006198  &lt;anonymous&gt;            &lt;- JIT'd managed caller, via a P/Invoke stub
    /// thread: .NET TP Worker
    /// </code>
    ///
    /// <para>
    /// <c>x0</c> is the first argument — the <c>llama_context*</c> — and it is zero. A released
    /// <c>SafeHandle</c> marshals as NULL, so this is a call on an <b>already-disposed context</b>,
    /// and <c>llama_n_ctx</c> does not check for NULL: it dereferences it. That is why the process
    /// died instead of throwing.
    /// </para>
    ///
    /// <para>
    /// <c>StatelessExecutor</c> makes that state reachable by design. It creates a <b>private</b>
    /// context per inference (<c>LLamaStatelessExecutor.cs:79</c>, inside a <c>using</c>), publishes it
    /// through a <b>mutable property</b> (<c>Context</c>, <c>:39</c>), and re-reads
    /// <c>Context.ContextSize</c> on <b>every generated token</b> (<c>:147</c>). The app's service, in
    /// parallel, owns its own <c>_weights</c>/<c>_context</c> and disposes both on reload
    /// (<c>LocalLlamaService.DisposeModel</c>). Two independent owners of one native lifetime, and the
    /// per-token read turns any lifetime mistake into a segfault rather than an exception.
    /// </para>
    ///
    /// <para>
    /// So this loop takes the context as an argument and <b>never disposes it</b>, and it reads
    /// <c>ContextSize</c> <b>once</b> into a local before the loop. Both of those are deliberate:
    /// together they make the crash structurally impossible for the local path, instead of merely
    /// unlikely. It is otherwise a faithful port of <c>LLamaStatelessExecutor.InferAsync</c>, so the
    /// generated text, the anti-prompt handling and the context-overflow behaviour are unchanged.
    /// </para>
    /// </summary>
    internal static class LocalStatelessInference
    {
        /// <summary>
        /// Streams a completion for <paramref name="prompt"/>. The context is borrowed, not owned:
        /// it must outlive the enumeration, and the caller is responsible for serialising access to
        /// it (see <c>LocalLlamaService._inferenceLock</c>).
        /// </summary>
        public static async IAsyncEnumerable<string> InferAsync(
            LLamaContext context,
            string prompt,
            InferenceParams inferenceParams,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(context);
            ArgumentNullException.ThrowIfNull(inferenceParams);

            // Fail loudly rather than segfaulting. If the handle is already released, every call
            // below would marshal NULL into native code and take the process down with no managed
            // exception, no log and no tombstone frame that names the caller.
            if (context.NativeHandle.IsClosed || context.NativeHandle.IsInvalid)
            {
                throw new InvalidOperationException(
                    "The llama context has already been released; refusing to call into native code.");
            }

            // Read ONCE. This single line is the difference from LLamaSharp's executor, which reads
            // it per token (LLamaStatelessExecutor.cs:147) — the read that produced the tombstones.
            var contextSize = context.ContextSize;

            // The context is cached and reused across requests, whereas the executor this replaces
            // allocated a *fresh* one per call — which is exactly what made it "stateless". Reusing
            // the cached context therefore has to reproduce that empty-KV-cache starting state
            // explicitly, and forgetting to was a real bug rather than a theoretical one: measured
            // on device 2026-09-30, the first chat after a model load answered correctly and the
            // second failed with `llama_decode failed: 'InvalidInputBatch'`, because position 0 was
            // being decoded into a sequence still holding the previous request's tokens.
            context.NativeHandle.MemoryClear();

            ISamplingPipeline pipeline = inferenceParams.SamplingPipeline;
            if (pipeline is null)
            {
                pipeline = new DefaultSamplingPipeline();
            }

            pipeline.Reset();

            var batch = new LLamaBatch();
            var decoder = new StreamingTokenDecoder(context)
            {
                DecodeSpecialTokens = inferenceParams.DecodeSpecialTokens,
            };
            var antiprocessor = new AntipromptProcessor(inferenceParams.AntiPrompts);

            var tokens = context.Tokenize(prompt, addBos: true, special: true).ToList();
            var initialPromptLength = tokens.Count;

            // The whole session's tokens, so the context can be re-prefilled if it overflows.
            var allTokens = new List<LLamaToken>(tokens);

            // Prompt processing. LLamaContext.DecodeAsync chunks this internally at the context's
            // batch size (SafeLLamaContextHandle.cs:715), so a prompt larger than n_batch is fine.
            var nPast = 0;
            var (result, _, past) = await context
                .DecodeAsync(tokens, LLamaSeqId.Zero, batch, nPast, cancellationToken)
                .ConfigureAwait(false);
            nPast = past;

            if (result != DecodeResult.Ok)
            {
                throw new LLamaDecodeError(result);
            }

            var maxTokens = inferenceParams.MaxTokens < 0 ? int.MaxValue : inferenceParams.MaxTokens;

            for (var i = 0; i < maxTokens && !cancellationToken.IsCancellationRequested; i++)
            {
                var id = pipeline.Sample(context.NativeHandle, batch.TokenCount - 1);

                if (id.IsEndOfGeneration(context.Vocab))
                {
                    break;
                }

                decoder.Add(id);
                var decoded = decoder.Read();
                yield return decoded;

                // Yield first, then test: this is the order the executor used, and the anti-prompt
                // text is therefore part of the stream. Changing it would change what the chat
                // view sees, which is not what this port is for.
                if (antiprocessor.Add(decoded))
                {
                    break;
                }

                tokens.Clear();
                tokens.Add(id);

                if (nPast + tokens.Count >= contextSize)
                {
                    if (inferenceParams.OverflowStrategy == ContextOverflowStrategy.ThrowException)
                    {
                        throw new ContextOverflowException();
                    }

                    var canAddBos = context.Vocab.ShouldAddBOS;
                    var tokensKeep = inferenceParams.TokensKeep;

                    if (tokensKeep < 0 || tokensKeep > initialPromptLength)
                    {
                        tokensKeep = initialPromptLength;
                    }
                    else
                    {
                        tokensKeep += Convert.ToInt32(canAddBos);
                    }

                    var nLeft = nPast - tokensKeep;
                    if (nLeft <= 0)
                    {
                        throw new ArgumentOutOfRangeException(
                            nameof(inferenceParams),
                            "Cannot truncate context: TokensKeep exceeds or equals the current context size.");
                    }

                    var percentage = Math.Max(0.01f, Math.Min(0.99f, inferenceParams.ContextTruncationPercentage));
                    var nDiscard = Math.Max(1, Math.Min((int)(nLeft * percentage), nLeft));

                    if (context.NativeHandle.MemoryCanShift)
                    {
                        // Fast path: shift the KV cache in place. Works for standard models.
                        context.NativeHandle.MemorySequenceRemove(
                            LLamaSeqId.Zero, tokensKeep, tokensKeep + nDiscard);
                        context.NativeHandle.MemorySequenceAdd(
                            LLamaSeqId.Zero, tokensKeep + nDiscard, nPast, -nDiscard);

                        nPast -= nDiscard;
                        allTokens.RemoveRange(tokensKeep, nDiscard);
                    }
                    else
                    {
                        // Fallback for models that cannot shift (e.g. 2D RoPE): clear and re-prefill.
                        allTokens.RemoveRange(tokensKeep, nDiscard);

                        batch.Clear();
                        context.NativeHandle.MemoryClear();

                        var (reprefill, _, repast) = await context
                            .DecodeAsync(allTokens, LLamaSeqId.Zero, batch, 0, cancellationToken)
                            .ConfigureAwait(false);

                        if (reprefill != DecodeResult.Ok)
                        {
                            throw new LLamaDecodeError(reprefill);
                        }

                        nPast = repast;
                    }
                }

                allTokens.Add(id);

                batch.Clear();
                batch.Add(id, nPast++, LLamaSeqId.Zero, logits: true);

                var returnCode = await context.DecodeAsync(batch, cancellationToken).ConfigureAwait(false);
                if (returnCode != DecodeResult.Ok)
                {
                    throw new LLamaDecodeError(returnCode);
                }
            }
        }
    }
}
#endif
