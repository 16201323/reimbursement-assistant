"""Generate synthetic PDF fixtures only; no Python dependency in the product."""
import json
import sys

import pymupdf


def main():
    pages = json.load(sys.stdin)
    with pymupdf.open() as document:
        for entries in pages:
            page = document.new_page(width=842, height=595)
            for value, x, y, *sizes in entries:
                page.insert_text((x, 595 - y), value, fontname="china-s", fontsize=sizes[0] if sizes else 10)
        document.save(sys.argv[1])


if __name__ == "__main__":
    main()
