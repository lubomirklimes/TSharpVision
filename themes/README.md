# Themes (experimental)

External, data-only themes for the SDL GPU driver's styled presentation. The driver itself has only Classic, Modern
Light and Modern Dark built in (TV20e-7); everything here is optional data. TVDemo copies this folder next to its
executable (build and publish); an application ships the folders it wants in its own `themes/` folder the same way.
Format, rules and deployment: [docs/styled-themes.md](../docs/styled-themes.md). To create or edit a theme:
[Theme Designer](../docs/theme-designer.md).

## Optional data themes (TV20e-7)

The former built-in families, value-for-value identical to their TV20e-6b C# definitions (except the Atari ST GEM UI
font, a bundled file since TV20e-8b-2, and its cell font since TV20e-8d-3), and Atari 8-bit. Copy a whole folder, fonts included, to deploy it; delete it
to remove it.

| Folder | Group | Base | What it is |
|---|---|---|---|
| `windows-31` | Retro | `modern-light` | Windows 3.1-inspired: grey 3D bevels, navy title bars, sizing frames, crisp Microsoft Sans Serif (fallbacks Arial, Liberation Sans, DejaVu Sans). |
| `atari-st-gem` | Retro | `modern-light` | Atari ST GEM-inspired: black outlines, striped title bars, crisp `SF Atarian System.ttf` UI text and cell letters (in the folder; digits and signs in cells are the built-in font's). |
| `atari-8` | Retro | `modern-dark` | Atari 8-bit-inspired: deep navy, cyan lines and selection bands, square edges, no shadows, crisp `atarcc__.ttf` UI text and cell font (in the folder). |
| `macos-light` | macOS | `modern-light` | macOS-inspired light: traffic-light window controls on the left, soft shadows, blue accent. |
| `macos-dark` | macOS | `modern-dark` | macOS-inspired dark: graphite surfaces, traffic-light window controls on the left. |

## Examples and engine fixtures

| Folder | Needs | What it shows |
|---|---|---|
| `acme-example` | — | Company branding over `modern-light`: brand colours, `system:` Verdana UI font, a desktop logo. The logo is original artwork made for this example (geometric shapes only), free to reuse. |
| `square-bevel-fixture` | — | Engine fixture: square corners, bevel buttons, hard shadows, boxed window buttons, cross check marks, left titles, all from data. Not a finished visual family. |
| `win31-teal-example` | `windows-31` | TV20e-2: branding over the `windows-31` family. It changes only colours and `typography.titleSizeScale`; everything else (bevels, sizing frames, crisp Microsoft Sans Serif, title placement) is inherited. |
| `scrollbar-thickness-fixture` | `windows-31` | TV20e-2b engine fixture: per-axis scroll-bar thickness and frame-anchored window gadgets. |

A theme whose base folder is not deployed is listed as invalid with the reason; nothing else is affected.

`theme.schema.json` is a JSON Schema of the format for editors; the driver validates themes itself and is stricter.

Bitmap fonts: the font keys also take a `.tvf` from `tools/TSharpVision.FontDesigner` (see
`docs/styled-themes.md`, *TVF bitmap fonts*). No theme here ships one. Fonts extracted from ROMs or programs are
usually not redistributable: keep them in local theme folders.
