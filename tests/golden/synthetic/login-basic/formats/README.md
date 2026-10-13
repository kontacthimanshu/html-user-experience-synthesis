# login-basic in other input formats

Re-encodings of `../mockup.png` for the US1 input-format acceptance test (tasks.md T060; spec US1 acceptance
scenario 1: "a valid PNG, JPG, JPEG, WEBP … raster mock-up").

| File | Encoding | Why |
| --- | --- | --- |
| `mockup.jpg` | JPEG, quality 92 | A typical high-quality export |
| `mockup.jpeg` | JPEG, quality 80 | Visibly lossier, so the two JPEG fixtures differ |
| `mockup.webp` | WEBP, lossless | Must reproduce the PNG pixel for pixel |

They are produced by `tests/Uxc.Golden.Tests/Goldens/FormatFixtures.cs` with the pinned ImageSharp (3.1.12) that
ingestion decodes with. A test re-encodes `mockup.png` and requires identical bytes, so a changed mock-up or encoder is
noticed. If `mockup.png` is ever re-rendered deliberately, regenerate these files in the same change.
