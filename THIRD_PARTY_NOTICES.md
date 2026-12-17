# Third-Party Notices

CursorClip incorporates or depends on the following open-source software and models.
Each component remains subject to its respective license terms.

---

## Vendored Source Code

### Liquid Glass UI Components (`src/CursorClip.Ui/src/components/liquid-glass/`)
- **Project**: [bilalgursen/liquid-glass](https://github.com/bilalgursen/liquid-glass)
- **License**: MIT License (full license text included at `src/CursorClip.Ui/src/components/liquid-glass/LICENSE.MIT`)
- **Copyright**: Copyright (c) 2026 Bilal Abdullah Gürşen
- **Local Modifications**: Added `motion.ts` (`low`/`medium`/`high` motion presets) and minimal dynamic scaling hooks in `glass-layer.tsx`, `glass-popup.tsx`, `controls/RangeSlider.tsx`, and `index.ts`. Unused upstream components were omitted.
- **Upstream Attributions Preserved from `bilalgursen/liquid-glass`**:
  - **Glisse** (bezel refraction optics, `github.com/0kzh/glisse`): MIT License — Copyright (c) 2026 Kelvin Zhang
  - **Glass HQ Liquid Glass** (press light & pull motion constants, `github.com/Glass-HQ/liquid-glass`): MIT License — Copyright (c) 2026 Glass HQ
  - **Liquid Glass Studio** (smooth SDF cohesion union, `github.com/iyinchao/liquid-glass-studio`): MIT License — Copyright (c) 2024 Charles Yin
  - **Lué Studio** (`glass-input.tsx` validation shake/error timing reference): timing parameters referenced in upstream `glass-input.tsx` (CursorClip does not invoke `GlassInputError`).

---

## .NET / NuGet Dependencies

| Package | License | Purpose |
|---|---|---|
| `Microsoft.Web.WebView2` | BSD-3-Clause | Windows WebView2 host for Liquid Glass UI |
| `SkiaSharp` / `SkiaSharp.Views.WPF` | MIT | Cross-platform 2D image editing, thumbnails, OCR preprocessing |
| `RapidOcrNet` | Apache-2.0 | .NET ONNX wrapper for PaddleOCR models (`github.com/BobLd/RapidOcrNet`, bundles PP-OCRv5 orientation classifier/default assets) |
| `Microsoft.ML.OnnxRuntime` | MIT | Local offline ONNX inference runtime |
| `Microsoft.Data.Sqlite.Core` | MIT | SQLite ADO.NET provider |
| `SQLitePCLRaw.bundle_e_sqlcipher` | Apache-2.0 / BSD (SQLCipher) | SQLCipher encrypted SQLite engine with FTS5 |
| `System.Security.Cryptography.ProtectedData` | MIT | Windows DPAPI key protection |
| `xUnit` / `xunit.runner.visualstudio` / `Microsoft.NET.Test.Sdk` | Apache-2.0 / MIT | Unit testing framework (development/test) |

---

## Frontend / npm Dependencies

| Package | License | Purpose |
|---|---|---|
| `react` / `react-dom` | MIT | UI component framework |
| `@ui-sdk/core` / `@ui-sdk/react` (`0.1.0-beta.13`) | **Apache-2.0** | Accessible interaction primitives (`github.com/vercel-labs/ui`) |
| `tailwindcss` / `@tailwindcss/vite` | MIT | Utility CSS styling |
| `vite` / `@vitejs/plugin-react` | MIT | Frontend bundler |
| `lucide-react` | ISC (with Feather Icons derived material under MIT License, Copyright (c) 2013-2023 Cole Bemis) | Vector icon set |
| `cn` | MIT | Class name helper |
| `typescript` / `@types/node` / `@types/react` / `@types/react-dom` | Apache-2.0 / MIT | TypeScript compiler and type definitions (dev) |
| `playwright` (optional, used by `src/CursorClip.Ui/tests/smoke.cjs`) | Apache-2.0 | Optional headless browser smoke testing (dev) |

---

## Optional On-Demand OCR Models & Dictionary (Not Bundled in Repository)

When enabling the **PP-OCRv6 ONNX** engine (or running `scripts/install.ps1`), CursorClip downloads the following files to `%LOCALAPPDATA%\CursorClip\ocr-models\v6\` with SHA-256 verification:

- **PP-OCRv6 Small ONNX Models** (`PP-OCRv6_det_small.onnx`, `PP-OCRv6_rec_small.onnx`) and **PP-OCRv5 Orientation Classifier Fallback** (`ch_PP-LCNet_x0_25_textline_ori_cls_mobile.onnx`, also bundled by `RapidOcrNet`):
  - **Source**: [RapidAI/RapidOCR](https://github.com/RapidAI/RapidOCR) / PaddleOCR
  - **License**: Apache-2.0 License
- **Character Dictionary** (`ppocrv6_small_dict.txt`, fetched from `RapidAI/RapidOCR` `paddle/PP-OCRv6/rec/PP-OCRv6_rec_small/ppocrv6_dict.txt`):
  - **Provenance Note**: Per RapidOCR's `MODEL_LICENSES.md`, character dictionaries are documented separately from the Apache-2.0 model weights and are downloaded on demand solely as the character lookup table matching `PP-OCRv6_rec_small.onnx`.
