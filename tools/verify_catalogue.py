"""Verify every catalogued model against Hugging Face, from the dev machine.

Run this whenever a catalogue entry changes, and before any on-device run.

Why it exists: the unit tests pin `FileName` + `Sha256` but cannot check the
*live* server (they must stay offline), and they only assert the download URL's
*shape*. So nothing else catches the two failure modes that cost the most:

  1. A repo drops, renames or re-uploads a file -> the on-device download 404s or
     fails its hash check, which surfaces as an app-level error and reads like an
     app bug. It is not.
  2. A `FileNameSuffix` starts matching more than one file -> the app's
     resolution rule becomes ambiguous, and which one wins is an accident of
     listing order.

Checks, per entry:
  - the repo's tree lists a file the app's resolution rule will actually pick
    (exact `FileName` when pinned, else unique `FileNameSuffix` match)
  - its `lfs.oid` matches the pinned `Sha256`  (NOT the `oid` beside it in the
    blobs API, which is the git blob SHA-1 -- see the catalogue trap)
  - its size matches the pinned `ApproxSizeBytes`

Usage:  python tools/verify_catalogue.py

Entries are mirrored from `LocalModelCatalog.cs` and `AsrPathCatalog.cs` by hand
-- if you add a model there, add it here too. (Parsing the C# would break the
moment the initialiser syntax changed; a loud hand-copy is the safer failure.)
"""
import json
import urllib.request
import urllib.error

# (id, repo, FileName-or-None, FileNameSuffix, sha256, approx_size, kind)
ENTRIES = [
    # --- LocalModelCatalog.cs (FileName is pinned) ---
    ("bonsai-1.7b-q1", "prism-ml/Bonsai-1.7B-gguf", "Bonsai-1.7B-Q1_0.gguf",
     "Q1_0.gguf", "3d7c6c90dd98717a203adb22d5eacd2581850e40aa5327e144b97766cae5f7e3",
     248_302_272, "llm"),
    ("ternary-bonsai-1.7b", "prism-ml/Ternary-Bonsai-1.7B-gguf",
     "Ternary-Bonsai-1.7B-Q2_0_g64.gguf", "Q2_0_g64.gguf",
     "6d0ecb3d9055969b5cde332b6fdb60e67ed3599e9f73e56b977731e1467e5c91",
     490_163_968, "llm"),
    ("qwen3.5-0.8b-q4", "unsloth/Qwen3.5-0.8B-GGUF", "Qwen3.5-0.8B-Q4_K_M.gguf",
     "Q4_K_M.gguf", "bd258782e35f7f458f8aced1adc053e6e92e89bc735ba3be89d38a06121dc517",
     532_517_120, "llm"),
    ("qwen3-1.7b-q4", "unsloth/Qwen3-1.7B-GGUF", "Qwen3-1.7B-Q4_K_M.gguf",
     "Q4_K_M.gguf", "b139949c5bd74937ad8ed8c8cf3d9ffb1e99c866c823204dc42c0d91fa181897",
     1_107_409_472, "llm"),
    ("minicpm5-2b-q4", "openbmb/MiniCPM5-2B-GGUF", "MiniCPM5-2B-Q4_K_M.gguf",
     "Q4_K_M.gguf", "ec2d5801640099e97d8d7e8003ad4d81f336e757811f03a26173dddf386602fd",
     1_561_318_368, "llm"),
    # --- AsrPathCatalog.cs (FileName null -> resolved by suffix) ---
    ("whisper-tiny-en-q5_1", "ggerganov/whisper.cpp", None, "ggml-tiny.en-q5_1.bin",
     "c77c5766f1cef09b6b7d47f21b546cbddd4157886b3b5d6d4f709e91e66c7c2b",
     32_166_155, "asr"),
    ("whisper-tiny-en", "ggerganov/whisper.cpp", None, "ggml-tiny.en.bin",
     "921e4cf8686fdd993dcd081a5da5b6c365bfde1162e72b08d75ac75289920b1f",
     77_704_715, "asr"),
    ("whisper-tiny-multi", "ggerganov/whisper.cpp", None, "ggml-tiny.bin",
     "be07e048e1e599ad46341c8d2a135645097a538221678b7acdd1b1919c6e1b21",
     77_691_713, "asr"),
    ("whisper-base-en", "ggerganov/whisper.cpp", None, "ggml-base.en.bin",
     "a03779c86df3323075f5e796cb2ce5029f00ec8869eee3fdfb897afe36c6d002",
     147_964_211, "asr"),
    ("whisper-small-en-q5_1", "ggerganov/whisper.cpp", None, "ggml-small.en-q5_1.bin",
     "bfdff4894dcb76bbf647d56263ea2a96645423f1669176f4844a1bf8e478ad30",
     190_098_681, "asr"),
    ("whisper-small-en", "ggerganov/whisper.cpp", None, "ggml-small.en.bin",
     "c6138d6d58ecc8322097e0f987c32f1be8bb0a18532a3f88f734d1bbf9c41e5d",
     487_614_201, "asr"),
]

TREE = "https://huggingface.co/api/models/{repo}/tree/main?recursive=true"


def fetch_tree(repo):
    req = urllib.request.Request(
        TREE.format(repo=repo), headers={"User-Agent": "catalogue-verify/1.0"}
    )
    with urllib.request.urlopen(req, timeout=45) as r:
        return json.load(r)


def main():
    cache = {}
    ok = bad = 0
    for mid, repo, fname, suffix, sha, size, kind in ENTRIES:
        print(f"\n=== {mid}  ({repo})")
        if repo not in cache:
            try:
                cache[repo] = fetch_tree(repo)
            except urllib.error.HTTPError as e:
                print(f"  !! repo query failed: HTTP {e.code} {e.reason}")
                bad += 1
                continue
            except Exception as e:
                print(f"  !! repo query failed: {type(e).__name__}: {e}")
                bad += 1
                continue
        tree = cache[repo]

        # Reproduce the app's resolution rule: exact FileName if pinned, else suffix match.
        if fname:
            matches = [e for e in tree if e.get("path") == fname]
            rule = f"exact FileName = {fname}"
        else:
            matches = [e for e in tree
                       if e.get("type") == "file" and e.get("path", "").endswith(suffix)]
            rule = f"FileNameSuffix ends-with = {suffix}"

        if not matches:
            print(f"  !! NO MATCH for {rule}")
            bad += 1
            continue
        if len(matches) > 1:
            print(f"  !! AMBIGUOUS ({len(matches)}) for {rule}: "
                  f"{[m['path'] for m in matches]}")
            bad += 1
            continue

        e = matches[0]
        path = e["path"]
        lfs = e.get("lfs") or {}
        oid = lfs.get("oid")
        actual_size = e.get("size")

        print(f"  resolved: {path}  ({rule})")
        problems = []
        if oid is None:
            problems.append("no lfs.oid -> this file is not LFS; the app's hash check "
                            "would fail (memory: 'oid' beside it is the git blob SHA-1)")
        elif oid != sha:
            problems.append(f"sha256 mismatch\n      pinned: {sha}\n      server: {oid}")
        if actual_size != size:
            problems.append(f"size mismatch  pinned={size:,}  server={actual_size:,}  "
                            f"(delta {actual_size - size:+,})")

        if problems:
            for p in problems:
                print(f"  !! {p}")
            bad += 1
        else:
            print(f"  OK  sha256 matches, size {actual_size:,} matches")
            ok += 1

    print(f"\n{'='*60}\n  verified OK : {ok}\n  problems    : {bad}\n{'='*60}")


main()
