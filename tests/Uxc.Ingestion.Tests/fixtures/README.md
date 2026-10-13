# Ingestion fixtures

Small images for `ImageIngestorTests` (tasks.md T025, T027). They were generated once with
SixLabors.ImageSharp `[3.1.12]`, the version pinned by `Cssimg.Decoding`, and each one was checked to
decode back to the intended pixels. They are binary (`.gitattributes`) and are compared by content
and SHA-256 digest, so do not re-encode them.

The source is a 4×3 RGBA pattern, row-major:

| Row | Pixels |
| --- | --- |
| 0 | `#FF0000` `#00FF00` `#0000FF` `#FFFFFF` |
| 1 | `#000000` `#808080` `#F07820` `#204060` |
| 2 | `#FFFF00` `#00FFFF` `#FF00FF` `#C8C8C8` |

The *alpha* variant changes `(3,0)` to `#FFFFFF` with alpha 0 and `(3,1)` to `#204060` with alpha 128.

| File | Contents |
| --- | --- |
| `pattern-4x3.png` | Alpha variant, PNG. |
| `pattern-4x3.jpg` | Opaque pattern, JPEG quality 90. It is lossy, so it is compared with cssimg's decoder output rather than with the pattern. |
| `pattern-4x3.webp` | Alpha variant, lossless WEBP. |
| `pattern-4x3.bmp` | Opaque pattern, 24-bit BMP. |
| `pattern-4x3.tiff` | Opaque pattern, 24-bit uncompressed TIFF. |
| `animated-2frames.gif` | Frame 0 is the opaque pattern and frame 1 is solid black. Only frame 0 is used, and that is reported. |
| `oversize-4097x1.png` | White, 4097×1. It exceeds the default `limits.maxDimension` of 4096 and is refused from its header. |
| `truncated.png` | The first half of `pattern-4x3.png`. |
| `vector.svg` | A 4×3 SVG. SVG is not a supported mock-up format and is refused with exit 2. |
