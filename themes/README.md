# Themes

TSharpVision distributes three themes, and all of them are built into the SDL GPU driver:

| Id | Theme |
|---|---|
| `classic` | Classic Turbo Vision (default) |
| `modern-light` | Modern Light |
| `modern-dark` | Modern Dark |

This folder holds only `theme.schema.json`, a JSON Schema of the `theme.json` format for editors. The driver validates
themes itself and is stricter. Every other theme is external data that an application deploys in its own `themes/`
folder: see [Theme deployment](../docs/theme-deployment.md) and [Styled GPU themes](../docs/styled-themes.md). To create or
edit one, use the [Theme Designer](../docs/theme-designer.md).

Themes and fonts are not added to this repository. The themes of the automated tests are in `tests/Fixtures`.
