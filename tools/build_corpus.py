"""Extract a searchable corpus from the PDFs in E:\\Games\\Books\\C#.

Produces one JSON file per book under tools/corpus/. The app ingests that JSON rather than the PDF,
which is the "pre-extract here, then ingest" split: it isolates the hard part (chunking and ranking)
from the plumbing (PDF parsing), and it means the retrieval test does not depend on a PDF library
being correct on a phone.

Chunking rules, all of them deliberate:

  * Never cross a page boundary. A chunk that spans pages 41-42 cannot be cited honestly, and a
    citation the user cannot check is worse than no citation.
  * Target ~1200 characters with ~200 of overlap. Long enough to hold a complete argument, short
    enough that BM25's term statistics are not diluted by an entire chapter.
  * Overlap matters at the seams: a sentence split across two chunks would otherwise be findable by
    neither, because half its terms sit in each.
  * Drop pages with almost no text (covers, blank versos, full-page figures) rather than emitting
    chunks of noise that can outrank real prose on a rare token.

Usage:  python tools/build_corpus.py [book-substring ...]
        (no arguments = the default set)
"""
import json
import os
import re
import sys
from datetime import date

from pypdf import PdfReader

BOOKS_DIR = r"E:\Games\Books\C#"
OUT_DIR = os.path.join(os.path.dirname(os.path.abspath(__file__)), "corpus")

TARGET_CHARS = 1200
OVERLAP_CHARS = 200
MIN_PAGE_CHARS = 200

# The default set: the small on-topic book the retrieval test targets, plus the canonical C#
# reference. Add more by passing a substring on the command line.
DEFAULT_BOOKS = [
    "Enterprise-Application-Patterns-Using-.NET-MAUI.pdf",
    "C_12_in_a_Nutshell_-_Joseph_Albahari.pdf",
]


def slugify(name):
    base = os.path.splitext(name)[0]
    return re.sub(r"[^a-z0-9]+", "-", base.lower()).strip("-")


def normalise(text):
    """Collapse the whitespace PDF extraction produces, without touching the words.

    Hyphenated line breaks are rejoined: a PDF wraps "configur-\\nation" across lines, and leaving it
    split makes the term unfindable by a query that spells it correctly.
    """
    text = text.replace("\r\n", "\n")
    text = re.sub(r"(\w)-\n(\w)", r"\1\2", text)      # configur-\nation -> configuration
    text = re.sub(r"[ \t]+", " ", text)
    text = re.sub(r"\n{2,}", "\n", text)
    return text.strip()


def chunk_page(text):
    """Split one page's text into overlapping chunks, on paragraph breaks where possible."""
    if len(text) <= TARGET_CHARS:
        return [text]

    chunks = []
    start = 0
    while start < len(text):
        end = min(start + TARGET_CHARS, len(text))

        if end < len(text):
            # Prefer a paragraph break, then a sentence end, then any space - in that order, and
            # only in the last 40% of the window so chunks do not collapse to fragments.
            window_start = start + int(TARGET_CHARS * 0.6)
            for pattern in ("\n", ". ", " "):
                cut = text.rfind(pattern, window_start, end)
                if cut != -1:
                    end = cut + len(pattern)
                    break

        piece = text[start:end].strip()
        if piece:
            chunks.append(piece)

        if end >= len(text):
            break
        start = max(end - OVERLAP_CHARS, start + 1)

    return chunks


def extract(path):
    reader = PdfReader(path)
    page_count = len(reader.pages)
    chunks = []
    ordinal = 0
    skipped_pages = 0

    for i, page in enumerate(reader.pages, start=1):
        try:
            raw = page.extract_text() or ""
        except Exception:
            raw = ""
        text = normalise(raw)

        if len(text) < MIN_PAGE_CHARS:
            skipped_pages += 1
            continue

        for piece in chunk_page(text):
            chunks.append({"page": i, "ordinal": ordinal, "text": piece})
            ordinal += 1

    return page_count, chunks, skipped_pages


def main():
    wanted = sys.argv[1:] or DEFAULT_BOOKS
    available = sorted(f for f in os.listdir(BOOKS_DIR) if f.lower().endswith(".pdf"))
    os.makedirs(OUT_DIR, exist_ok=True)

    for want in wanted:
        matches = [f for f in available if want.lower() in f.lower()]
        if not matches:
            print(f"!! no PDF matches '{want}'")
            continue

        for fname in matches:
            path = os.path.join(BOOKS_DIR, fname)
            print(f"--- {fname}")
            pages, chunks, skipped = extract(path)
            chars = sum(len(c["text"]) for c in chunks)

            doc = {
                "version": 1,
                "generated": date.today().isoformat(),
                "sourceFile": fname,
                "sourcePath": path,
                "id": slugify(fname),
                "title": os.path.splitext(fname)[0],
                "pageCount": pages,
                "chunkCount": len(chunks),
                "chars": chars,
                "chunks": chunks,
            }

            out = os.path.join(OUT_DIR, f"{doc['id']}.json")
            with open(out, "w", encoding="utf-8") as fh:
                json.dump(doc, fh, ensure_ascii=False, separators=(",", ":"))

            print(f"    pages={pages}  chunks={len(chunks)}  chars={chars:,}  "
                  f"skipped_pages={skipped}  -> {os.path.basename(out)} "
                  f"({os.path.getsize(out)/1024:.0f} KB)")


main()
