# Construction sample

A synthetic glyph-construction production. Every letter of `construction-base.tvf` (8x10, baseline 8, 34
characters), the digits of `construction-reference.tvf` (6x8) and the bar of `construction-oversized.tvf` (8x14) were
drawn for this project as plain art by `SyntheticConstruction` in the tests; nothing comes from a ROM, a program or
another font. MIT, as the repository.

    svfd --batch construction.batch.json

opens the incomplete base font and the reference, runs `construction.recipes.json` (composition, an accent that
depends on another recipe, transforms, a copy from the reference, a bitmap, an alias, an unmapped alternative, a
shade with a phase, a hand-drawn Ž), transforms two glyphs, generates box drawing, blocks, shades, symbols and the
Czech and Slovak letters, completes `construction-required.txt` from the reference, lists the glyphs most like ø,
validates the 137 required characters, and writes into `out/`: the TVF, its provenance sidecar, a pixel TrueType
font, a PNG atlas with its metadata, specimens at 1x and 4x, and `construction-report.json`. Two runs in different
folders give the same bytes.

The `failures` folder holds one manifest per refusal; each stops with its error code and writes nothing:

| Manifest | Error | Exit |
|---|---|---|
| `missing-source.batch.json` | `missing-source`: a component that the font does not have | 1 |
| `mapping-conflict.batch.json` | `mapping-conflict`: composing a character that is mapped | 3 |
| `incompatible-geometry.batch.json` | `incompatible-geometry`: recipes written for 8x10 on an 8x14 font | 3 |
| `seamed-tile.batch.json` | `incompatible-geometry`: a shade tile that does not divide the cell | 3 |
| `clipping.batch.json` | `clipping`: a transform that would push ink out of the cell | 3 |
| `cyclic-recipe.batch.json` | `cyclic-recipe`: two recipes that need each other | 1 |
| `impossible-dimensions.batch.json` | `incompatible-geometry`: a cell padding beyond 64 pixels | 3 |
