"""Blanks the validity texts of the new certificate design (run once; the output is committed).

    python -I backend/tools/blank_certificate_validity.py <ZED-blank-format>/html [chrome.exe]

Rewrites backend/src/Zed.Portal/Assets/Documents/Certificate{Bronze,Silver,Gold,ZEDX}.jpg (the 2026-12-03 design,
"ZED-blank-format"; the originals stay in git history before 2026-12-17).

The artwork printed "Certificate Validity : Five (5) years from the date of issue" and the footer "Surveillance: This
certificate is valid for five (5) years from the date of issue and is subject to two (2) surveillance audits ...", while the
portal prints "Valid up to" from the level's validity (Administration -> Certification Levels, 36 months by default) and
Bronze has one surveillance. The two texts are taken out here and the portal writes them (AssessmentDocuments.RenderNewDesign,
layout fields "ArtworkValidity" and "ValidityNote" of ZedCertificate.json) in the artwork's font (Tinos = Times New Roman),
size and colour. "Certificate Validity :" stays in the artwork.

How: the designer's HTML of each level (the folder given) is drawn by headless Chrome at 300 dpi (A4, 2481 x 3509 px) with
the two texts hidden (their space kept, so nothing moves); only the two strips where the texts were are copied from that
picture into the artwork, with soft edges, so the line drawings behind the texts are whole and everything else is the
artwork's own pixels. A level whose artwork is already blank is left alone.
"""
import os
import shutil
import subprocess
import sys
import tempfile

import numpy as np
from PIL import Image, ImageFilter, JpegImagePlugin

HERE = os.path.dirname(os.path.abspath(__file__))
DOCS = os.path.join(HERE, '..', 'src', 'Zed.Portal', 'Assets', 'Documents')
LEVELS = {'Bronze': 'bronze', 'Silver': 'silver', 'Gold': 'gold', 'ZEDX': 'zedx'}

# Template pixels (2481 x 3509, 300 dpi), the same in the four levels' artwork.
# Each box is taken whole; the edge blends into the artwork over GROW pixels outside it.
VALIDITY_LINE = (258, 3082, 716, 3117)   # "Five (5) years from the date of issue" (text 266-708 x 3084-3112)
FOOTER = (198, 3237, 2282, 3321)         # "Surveillance: This certificate is valid ..." (2 lines, 208-2272 x 3242-3315)
GROW = 8
KEEP = (350, 3040, 625, 3077)            # "Certificate Validity :" just above (text 364-610 x 3044-3072): the artwork's own

VALIDITY_HTML = 'Certificate Validity :<br>Five (5) years from the date of issue'
FOOTER_HTML = '<p class="survline" data-edit>'
# The placeholders ({{issued_on}} ...) hidden, the page at the top left without the screen's margin and shadow.
PAGE_CSS = ('<style>[data-field]{visibility:hidden} body{padding:0 !important;margin:0 !important}'
            ' .page{box-shadow:none !important;margin:0 !important}</style></head>')


def chrome_path(given):
    for path in [given, r'C:\Program Files\Google\Chrome\Application\chrome.exe',
                 r'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe', shutil.which('chrome'), shutil.which('msedge')]:
        if path and os.path.exists(path):
            return path
    sys.exit('Chrome or Edge not found: give its path as the second argument.')


def render_clean(html_dir, level, chrome, work):
    src = open(os.path.join(html_dir, f'blank-{level}.html'), encoding='utf-8').read()
    if VALIDITY_HTML not in src or FOOTER_HTML not in src:
        sys.exit(f'blank-{level}.html: the validity texts are not where expected.')
    src = src.replace('</head>', PAGE_CSS, 1)
    src = src.replace(VALIDITY_HTML, VALIDITY_HTML.replace('Five', '<span style="visibility:hidden">Five') + '</span>')
    src = src.replace(FOOTER_HTML, FOOTER_HTML[:-1] + ' style="visibility:hidden">')
    # A copy of the folder (fonts, css, pictures) in the work folder: the designer's files stay as they are.
    copy = os.path.join(work, 'html')
    if not os.path.isdir(copy):
        shutil.copytree(html_dir, copy)
    page = os.path.join(copy, f'clean-{level}.html')
    shot = os.path.join(work, f'clean-{level}.png')
    open(page, 'w', encoding='utf-8').write(src)
    subprocess.run([chrome, '--headless=new', '--disable-gpu', '--hide-scrollbars', '--force-device-scale-factor=3.125',
                    '--window-size=794,1123', f'--screenshot={shot}', 'file:///' + page.replace('\\', '/')],
                   check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=120)
    return Image.open(shot).convert('RGB')


def has_text(img, box):
    grey = np.asarray(img.convert('L').crop(box))
    return int((grey < 120).sum()) > 500


def blank(path, clean):
    source = Image.open(path)
    # Saved as the artwork was (its quantisation and chroma subsampling): the same size and look outside the two strips.
    keep = {'dpi': source.info.get('dpi', (300, 300)), 'qtables': source.quantization,
            'subsampling': JpegImagePlugin.get_sampling(source)}
    art = source.convert('RGB')
    if clean.size != art.size:
        sys.exit(f'{path}: the drawing is {clean.size}, the artwork {art.size}.')
    if not has_text(art, VALIDITY_LINE) and not has_text(art, FOOTER):
        print('already blank:', path, file=sys.stderr)
        return
    mask = Image.new('L', art.size, 0)
    for x0, y0, x1, y1 in (VALIDITY_LINE, FOOTER):
        mask.paste(255, (x0 - GROW, y0 - GROW, x1 + GROW, y1 + GROW))
    mask = mask.filter(ImageFilter.GaussianBlur(GROW / 2.5))
    for box in (VALIDITY_LINE, FOOTER):
        mask.paste(255, box)
    mask.paste(0, KEEP)
    art.paste(clean, (0, 0), mask)
    art.save(path, **keep)
    print('blanked:', path, file=sys.stderr)


if __name__ == '__main__':
    if len(sys.argv) < 2:
        sys.exit(__doc__)
    html_dir = os.path.abspath(sys.argv[1])
    chrome = chrome_path(sys.argv[2] if len(sys.argv) > 2 else None)
    with tempfile.TemporaryDirectory() as work:
        for name, level in LEVELS.items():
            blank(os.path.join(DOCS, 'Certificate' + name + '.jpg'), render_clean(html_dir, level, chrome, work))
