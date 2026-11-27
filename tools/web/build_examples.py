"""Builds the web portal's Examples page data from golden mock-ups.

Converts each chosen golden with the real uxc, exactly as the portal does (--threshold set to the portal's configured
bar, Conversion:FidelityThreshold in web/Uxc.Web/appsettings.json), and writes
web/Uxc.Web/wwwroot/examples/:

    examples.json             the catalog read by ExampleCatalog (measured numbers only)
    <slug>/mockup.png         the golden mock-up
    <slug>/render.png         Chrome's screenshot of the generated page
    <slug>/live/...           the generated page itself (examples that met the guarantee)

Usage (from the repository root, after building the CLI in Release):

    python -I tools/web/build_examples.py [path/to/uxc(.exe)]

Never edit the output by hand; change EXAMPLES below and run the script again.
"""

import json
import pathlib
import re
import shutil
import subprocess
import sys
import tempfile

REPO = pathlib.Path(__file__).resolve().parents[2]
GOLDENS = REPO / "tests" / "golden" / "synthetic"
TARGET = REPO / "web" / "Uxc.Web" / "wwwroot" / "examples"


def portal_bar() -> float:
    """The portal's charging bar, Conversion:FidelityThreshold in web/Uxc.Web/appsettings.json (0.95 to 0.999)."""
    settings = json.loads((REPO / "web" / "Uxc.Web" / "appsettings.json").read_text(encoding="utf-8-sig"))
    return float(settings["Conversion"]["FidelityThreshold"])


def bar_label(threshold: float) -> str:
    """As ConversionOptions.Label: 0.95 -> 95%, 0.985 -> 98.5%, 0.999 -> 99.9%."""
    return f"{round(threshold * 1000) / 10:g}%"


THRESHOLD = portal_bar()

# slug: (golden folder, title, summary). The page lists conversions that met the guarantee first, then the rest.
EXAMPLES = {
    "sales-dashboard": ("dashboard", "Sales dashboard",
                        "Filter fields above a grid of metric cards, with a highlighted progress card."),
    "orders-table": ("data-table", "Orders table",
                     "A striped data table with a header row and right-aligned amounts."),
    "registration-form": ("registration-form", "Registration form",
                          "A sign-up card with paired name fields, email, passwords, a terms checkbox and a link."),
    "settings-panel": ("settings-panel", "Settings panel",
                       "A list of settings, each with a description and an on/off switch."),
    "shipping-options": ("radio-form", "Shipping options",
                         "Grouped radio buttons, stacked and inline, with Back and Continue buttons."),
    "sign-in": ("login-basic", "Sign-in page",
                "A compact sign-in card with email and password fields."),
    "media-card": ("mixed-media-card", "Media card",
                   "A card with a photograph, an avatar, an icon button, text and a call to action."),
    "typography": ("typography", "Typography specimen",
                   "Headings, body text and text styles at several sizes and weights."),
    "contact-form": ("responsive-two-column", "Contact form",
                     "Two columns of fields, a multi-line message and a button."),
    "activity-feed": ("overlay-heavy", "Activity feed with overlays",
                      "A header with badges, a featured banner with a ribbon, a floating tooltip and a floating action button."),
}

PERCENT = lambda ratio: f"{int(ratio * 10000) / 100:.2f}%"   # rounded down, as FidelityAssessor.Percent


def mockup_of(folder: pathlib.Path) -> pathlib.Path:
    for name in ("mockup.png", "mockup1.png"):
        if (folder / name).exists():
            return folder / name
    raise FileNotFoundError(f"no mock-up in {folder}")


def png_size(path: pathlib.Path) -> tuple[int, int]:
    head = path.read_bytes()[:24]
    assert head[:8] == b"\x89PNG\r\n\x1a\n", path
    return int.from_bytes(head[16:20], "big"), int.from_bytes(head[20:24], "big")


def reason(report: dict, similarity: float) -> str:
    gates = report.get("hardGateFailures") or []
    if gates and similarity >= THRESHOLD:
        r = gates[0]["region"]
        more = f" (and {len(gates) - 1} more)" if len(gates) > 1 else ""
        return (f"the similarity is {PERCENT(similarity)}, but part of the mock-up ({r['width']} × {r['height']} px at "
                f"x {r['x']}, y {r['y']}){more} is missing from the generated page, and the guarantee requires every "
                f"meaningful part to be there.")
    counts: dict[str, int] = {}
    for d in report.get("unresolvedDifferences") or []:
        counts[d.get("category", "Other")] = counts.get(d.get("category", "Other"), 0) + 1
    words = {"Position": "position", "Size": "size", "Color": "colour", "Boundary": "borders or corners",
             "Text": "text", "MissingRegion": "missing content", "UnexpectedRegion": "unexpected content"}
    listed = ", ".join(f"{words.get(k, k.lower())} ({v})" for k, v in sorted(counts.items(), key=lambda kv: -kv[1])[:4])
    text = f"the measured similarity is {PERCENT(similarity)}, below {bar_label(THRESHOLD)}."
    return text + (f" Remaining differences: {listed}." if listed else "")


def copy_live(output: pathlib.Path, live: pathlib.Path) -> None:
    live.mkdir(parents=True)
    html = (output / "index.html").read_text(encoding="utf-8")
    # The portal serves the same Bootstrap file (identical bytes, so the integrity hash still holds).
    html = html.replace('href="vendor/bootstrap/bootstrap.min.css"', 'href="/lib/bootstrap/bootstrap.min.css"')
    html = re.sub(r'(<meta charset="utf-8">)', r'\1\n    <meta name="robots" content="noindex">', html, count=1)
    (live / "index.html").write_text(html, encoding="utf-8", newline="\n")
    for sub in ("styles", "fonts", "assets"):
        if (output / sub).is_dir():
            shutil.copytree(output / sub, live / sub)


def main() -> int:
    uxc = pathlib.Path(sys.argv[1]) if len(sys.argv) > 1 else REPO / "src" / "Uxc.Cli" / "bin" / "Release" / "net10.0" / (
        "uxc.exe" if sys.platform == "win32" else "uxc")
    if not uxc.exists():
        print(f"uxc not found at {uxc}; build src/Uxc.Cli in Release first", file=sys.stderr)
        return 2

    if TARGET.exists():
        shutil.rmtree(TARGET)
    TARGET.mkdir(parents=True)
    catalog = []
    with tempfile.TemporaryDirectory(prefix="uxc-examples-") as work:
        for slug, (golden, title, summary) in EXAMPLES.items():
            source = mockup_of(GOLDENS / golden)
            output = pathlib.Path(work) / slug
            run = subprocess.run([str(uxc), "generate", str(source), "--out", str(output), "--threshold", str(THRESHOLD), "--json"],
                                 capture_output=True, text=True, encoding="utf-8", check=False)
            data = json.loads(run.stdout)["data"]
            similarity = float(data["visualSimilarity"])
            report = json.loads((output / "artifacts" / "validation-report.json").read_text(encoding="utf-8"))["payload"]
            # The portal's rule (FidelityAssessor): the score decides; parts missing from the page are shown as notes.
            passed = run.returncode in (0, 1) and bool(data.get("validated")) and similarity >= THRESHOLD \
                and (output / "index.html").exists()

            folder = TARGET / slug
            folder.mkdir()
            shutil.copyfile(source, folder / "mockup.png")
            shutil.copyfile(output / "artifacts" / "render" / "page-at-source-width.png", folder / "render.png")
            if passed:
                copy_live(output, folder / "live")
            width, height = png_size(source)
            catalog.append({
                "slug": slug, "title": title, "summary": summary, "width": width, "height": height,
                "similarity": similarity, "passed": passed, "live": passed,
                "reason": None if passed else reason(report, similarity)[0].upper() + reason(report, similarity)[1:],
            })
            print(f"{slug:20} {PERCENT(similarity):>8} {'met' if passed else 'fell short'}")

    (TARGET / "examples.json").write_text(json.dumps(catalog, indent=2, ensure_ascii=False) + "\n", encoding="utf-8", newline="\n")
    return 0


if __name__ == "__main__":
    sys.exit(main())
