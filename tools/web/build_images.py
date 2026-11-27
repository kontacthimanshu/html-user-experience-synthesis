"""Renders the web portal's icons and social card with uxc's pinned Chrome.

    web/Uxc.Web/wwwroot/favicon.ico                    48 px (a PNG inside an ICO container)
    web/Uxc.Web/wwwroot/img/apple-touch-icon.png       180 px
    web/Uxc.Web/wwwroot/img/icon-192.png, icon-512.png for the web manifest and the Organization logo
    web/Uxc.Web/wwwroot/img/og-card.png                1200 x 630, from tools/web/og-card.html

The icons come from wwwroot/favicon.svg, drawn full-bleed (platforms round the corners themselves). The card shows
one example, so run build_examples.py first. From the repository root:

    python -I tools/web/build_images.py

The screenshots are taken by RenderPages.cs (a .NET file-based program that reuses uxc's CdpBrowser):
Chrome's own --screenshot switch hangs on some Windows machines.
"""

import json
import os
import pathlib
import shutil
import struct
import subprocess
import sys
import tempfile

REPO = pathlib.Path(__file__).resolve().parents[2]
WWWROOT = REPO / "web" / "Uxc.Web" / "wwwroot"
HERE = REPO / "tools" / "web"


def portal_bar() -> float:
    """The portal's charging bar, Conversion:FidelityThreshold in web/Uxc.Web/appsettings.json (0.95 to 0.999)."""
    settings = json.loads((REPO / "web" / "Uxc.Web" / "appsettings.json").read_text(encoding="utf-8-sig"))
    return float(settings["Conversion"]["FidelityThreshold"])


def bar_label(threshold: float) -> str:
    """As ConversionOptions.Label: 0.95 -> 95%, 0.985 -> 98.5%, 0.999 -> 99.9%."""
    return f"{round(threshold * 1000) / 10:g}%"


def png_size(path: pathlib.Path) -> tuple[int, int]:
    head = path.read_bytes()[:24]
    return int.from_bytes(head[16:20], "big"), int.from_bytes(head[20:24], "big")


def ico(png: bytes, size: int) -> bytes:
    """An ICO file holding one PNG image (supported by every current browser)."""
    header = struct.pack("<HHH", 0, 1, 1)
    entry = struct.pack("<BBBBHHII", size % 256, size % 256, 0, 0, 1, 32, len(png), 6 + 16)
    return header + entry + png


def main() -> int:
    svg = (WWWROOT / "favicon.svg").read_text(encoding="utf-8").replace('rx="14"', 'rx="0"')
    img = WWWROOT / "img"
    img.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="uxc-images-") as tmp:
        work = pathlib.Path(tmp)
        jobs: list[tuple[pathlib.Path, int, int, pathlib.Path]] = []
        for size, out in ((180, img / "apple-touch-icon.png"), (192, img / "icon-192.png"),
                          (512, img / "icon-512.png"), (48, work / "favicon-48.png")):
            folder = work / f"icon-{size}"
            folder.mkdir()
            page = folder / "index.html"
            page.write_text(f"<!doctype html><html><head><style>html,body{{margin:0}}"
                            f"svg{{display:block;width:{size}px;height:{size}px}}</style></head><body>{svg}</body></html>",
                            encoding="utf-8")
            jobs.append((page, size, size, out))

        # The card's page is served from its own folder, so the example image goes next to it.
        card = work / "og-card"
        card.mkdir()
        shutil.copyfile(WWWROOT / "examples" / "sales-dashboard" / "mockup.png", card / "mockup.png")
        html = (HERE / "og-card.html").read_text(encoding="utf-8").replace("{{BAR}}", bar_label(portal_bar()))
        (card / "index.html").write_text(html.replace("../../web/Uxc.Web/wwwroot/examples/sales-dashboard/mockup.png", "mockup.png"),
                                         encoding="utf-8")
        jobs.append((card / "index.html", 1200, 630, img / "og-card.png"))

        # The ImageSharp advisories break a fresh restore of the referenced projects (see the README).
        args = ["dotnet", "run", "-p:WarningsNotAsErrors=NU1902%3BNU1903", str(HERE / "RenderPages.cs"), "--"]
        for page, width, height, out in jobs:
            args += [str(page), str(width), str(height), str(out)]
        # A file-based program runs from a temporary folder, so it cannot find the pinned Chrome by walking up.
        env = dict(os.environ)
        env.setdefault("CSSIMG_CHROME", str(REPO / "external" / "cssimg" / "tools" / "chrome" / "chrome-win64" / "chrome.exe"))
        subprocess.run(args, check=True, cwd=REPO, env=env, timeout=600)

        for page, width, height, out in jobs:
            assert png_size(out) == (width, height), f"{out}: {png_size(out)} instead of {(width, height)}"
        (WWWROOT / "favicon.ico").write_bytes(ico((work / "favicon-48.png").read_bytes(), 48))

    for f in [WWWROOT / "favicon.ico", *sorted(img.iterdir())]:
        print(f"{f.name:24} {f.stat().st_size:>8} bytes")
    return 0


if __name__ == "__main__":
    sys.exit(main())
