"""Probe each PDF for a usable text layer.

Retrieval over a book is impossible without extractable text, so this decides
whether the books folder can be a corpus at all -- and which files can.
Scanned PDFs (image-only) would need OCR, which is a completely different project.
"""
import os
import sys

from pypdf import PdfReader

BOOKS = r"E:\Games\Books\C#"
# Sample pages spread through the book rather than only the front matter,
# which is often cover/contents and unrepresentative.
SAMPLE = 6


def probe(path):
    reader = PdfReader(path)
    n = len(reader.pages)
    if n == 0:
        return n, 0, 0.0, []

    idxs = sorted({int(i * (n - 1) / (SAMPLE - 1)) for i in range(SAMPLE)}) if n > 1 else [0]
    counts = []
    for i in idxs:
        try:
            t = reader.pages[i].extract_text() or ""
        except Exception as e:
            t = ""
            counts.append(("ERR", str(e)[:40]))
            continue
        counts.append((i, len(t.strip())))

    numeric = [c for c in counts if isinstance(c[1], int)]
    total = sum(c[1] for c in numeric)
    avg = total / len(numeric) if numeric else 0.0
    return n, total, avg, counts


def main():
    files = sorted(f for f in os.listdir(BOOKS) if f.lower().endswith(".pdf"))
    print(f"{'pages':>6}  {'avg chars/page':>14}  {'size MB':>8}  verdict  file")
    print("-" * 110)
    for f in files:
        p = os.path.join(BOOKS, f)
        mb = os.path.getsize(p) / (1024 * 1024)
        try:
            n, total, avg, counts = probe(p)
        except Exception as e:
            print(f"{'?':>6}  {'?':>14}  {mb:>8.1f}  ERROR    {f}  ({type(e).__name__}: {e})")
            continue

        if avg >= 800:
            verdict = "TEXT"
        elif avg >= 200:
            verdict = "sparse"
        else:
            verdict = "SCAN?"
        print(f"{n:>6}  {avg:>14.0f}  {mb:>8.1f}  {verdict:<8} {f[:78]}")
        if verdict != "TEXT":
            print(f"        per-page sample: {counts}")

    print("\nTEXT = a real text layer, safe for retrieval. SCAN? = image-only, would need OCR.")


main()
