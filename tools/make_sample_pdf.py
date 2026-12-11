"""Generates samples/sample.pdf: a multi-page test document (no dependencies).

Pages are mostly US Letter portrait, with one landscape page and one A4 page,
so fit, zoom, paging and printing can be checked against mixed page sizes.
"""
import os
import sys


def page_stream(n, total, w, h):
    ops = []
    # header band
    ops.append("0 0.55 0.65 rg 0 %d %d 60 re f" % (h - 60, w))
    ops.append("BT /F1 22 Tf 1 1 1 rg 36 %d Td (PDF Power test document) Tj ET" % (h - 40))
    # big page number
    ops.append("BT /F1 160 Tf 0.1 0.1 0.1 rg %d %d Td (%d) Tj ET" % (w / 2 - 50 * len(str(n)), h / 2, n))
    ops.append("BT /F1 18 Tf 0.3 0.3 0.3 rg %d %d Td (Page %d of %d   -   %d x %d pt) Tj ET"
               % (w / 2 - 130, h / 2 - 40, n, total, w, h))
    # fine grid to judge sharpness when zoomed
    ops.append("0.75 0.75 0.75 RG 0.25 w")
    for x in range(36, w - 35, 18):
        ops.append("%d 36 m %d 216 l S" % (x, x))
    for y in range(36, 217, 18):
        ops.append("36 %d m %d %d l S" % (y, w - 36, y))
    # small text lines
    for i in range(8):
        ops.append("BT /F1 7 Tf 0 0 0 rg 40 %d Td (Fine print line %d on page %d - the quick brown fox jumps over the lazy dog 0123456789) Tj ET"
                   % (240 + i * 10, i + 1, n))
    # corner markers
    ops.append("0.9 0.2 0.2 rg 0 0 20 20 re f %d %d 20 20 re f" % (w - 20, h - 80))
    return "\n".join(ops).encode("latin-1")


def build(path):
    sizes = []
    total = 12
    for n in range(1, total + 1):
        if n == 5:
            sizes.append((792, 612))   # landscape letter
        elif n == 9:
            sizes.append((595, 842))   # A4
        else:
            sizes.append((612, 792))   # letter

    objs = {}
    font_id = 3
    objs[font_id] = b"<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"
    kids = []
    next_id = 4
    for n, (w, h) in enumerate(sizes, 1):
        page_id, content_id = next_id, next_id + 1
        next_id += 2
        data = page_stream(n, total, w, h)
        objs[content_id] = b"<< /Length %d >>\nstream\n" % len(data) + data + b"\nendstream"
        objs[page_id] = ("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 %d %d] "
                         "/Resources << /Font << /F1 %d 0 R >> >> /Contents %d 0 R >>"
                         % (w, h, font_id, content_id)).encode()
        kids.append(page_id)
    objs[1] = b"<< /Type /Catalog /Pages 2 0 R >>"
    objs[2] = ("<< /Type /Pages /Kids [%s] /Count %d >>"
               % (" ".join("%d 0 R" % k for k in kids), len(kids))).encode()

    out = bytearray(b"%PDF-1.4\n%\xe2\xe3\xcf\xd3\n")
    offsets = {}
    for i in sorted(objs):
        offsets[i] = len(out)
        out += b"%d 0 obj\n" % i + objs[i] + b"\nendobj\n"
    xref = len(out)
    count = max(objs) + 1
    out += b"xref\n0 %d\n0000000000 65535 f \n" % count
    for i in range(1, count):
        out += b"%010d 00000 n \n" % offsets[i]
    out += b"trailer\n<< /Size %d /Root 1 0 R >>\nstartxref\n%d\n%%%%EOF\n" % (count, xref)
    with open(path, "wb") as f:
        f.write(out)


if __name__ == "__main__":
    here = os.path.dirname(os.path.abspath(__file__))
    target = sys.argv[1] if len(sys.argv) > 1 else os.path.join(here, "..", "samples", "sample.pdf")
    os.makedirs(os.path.dirname(os.path.abspath(target)), exist_ok=True)
    build(target)
    print("wrote", os.path.abspath(target))
