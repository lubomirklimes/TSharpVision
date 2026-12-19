# Font Designer tutorial: from a sample font to a themed cell font

This walk-through takes the repository's own sample font (`tools/TSharpVision.FontDesigner/Samples/tsharpvision-sample.tvf`,
original pixel art, MIT) through the main Font Designer workflows: inspection, coverage, interchange, construction and
a repeatable batch. Every input is synthetic or project-authored; no third-party font is needed. The commands are the
[Font Designer command line](font-designer-cli.md); the same operations exist in the editor (see the notes at each
step).

Work in an empty folder of your own, never in the repository's `Samples` folder:

```text
mkdir font-tutorial
cd font-tutorial
copy <repo>\tools\TSharpVision.FontDesigner\Samples\tsharpvision-sample.tvf .
```

`svfd` is the Font Designer, a [.NET tool](tools.md#theme-designer-and-font-designer):
`dotnet tool install --global TSharpVision.FontDesigner --version 2.0.0-preview.1`. `<repo>` is a clone of the repository;
the [sample font](../tools/TSharpVision.FontDesigner/Samples/tsharpvision-sample.tvf) can also be downloaded alone. Exit code `0` means success; `3` means the
command ran and found what you asked it to check missing (see [Exit codes](font-designer-cli.md#exit-codes)).

## 1. Look at the font

```text
svfd --inspect tsharpvision-sample.tvf
```

prints `TSharpVision Sample: 8x12, baseline 10, 125 glyphs, 125 Unicode mappings`. In the editor: **File > Open TVF**
(F3) shows the same font; **File > Properties** shows its metadata.

## 2. Say which characters you need

Create `needed.txt`, a [repertoire file](font-designer-cli.md#--coverage-and-repertoire-files):

```text
# Printable ASCII and a few Slovak letters
U+0020..U+007E
chars:ÄÔĹĽŔ
```

## 3. Check coverage

```text
svfd --validate tsharpvision-sample.tvf --require needed.txt
```

reports `95 of 100 required characters covered` and lists the five missing letters, with exit code 3.
`--coverage` gives the same list without the structural validation.

## 4. Convert to another format and back

```text
svfd --export tsharpvision-sample.tvf bdf sample.bdf
svfd --import bdf sample.bdf from-bdf.tvf
svfd --compare tsharpvision-sample.tvf from-bdf.tvf
```

The export prints what is exact and what is lost (BDF has no glyph IDs). The comparison confirms that every Unicode
character has the same bitmap; only glyph numbering differs. In the editor: **File > Export** (with an overwrite
confirmation and the same loss report) and **File > Import Font** (F9), whose four pages show the interpretation,
a preview and the destination. See [Font interchange](font-interchange.md) for TTF, RAW, PNG atlas and PSF.

## 5. Transform several glyphs at once

```text
svfd --transform tsharpvision-sample.tvf bold.tvf --glyphs "chars:ABC" --op dilate:h
```

changes three glyphs. In the editor: **Tools > Transform glyphs** previews every changed glyph (original, result,
difference) before **Apply**; one **Edit > Undo** (Ctrl+Z) reverts all of them.

## 6. Build the missing accented letters

```text
svfd --generate tsharpvision-sample.tvf accented.tvf --kind accents --chars czech-slovak
```

adds the ten Slovak letters the font lacks and keeps every letter it already has (each kept letter is a warning).
In the editor: **Tools > Accented letters**. Small cells often need a person to adjust a mark afterwards.

## 7. Add box drawing

```text
svfd --generate accented.tvf boxed.tvf --kind box
```

draws the 109 box-drawing characters from the cell geometry. **Tools > Graphic glyphs** offers the same with a
preview and Cancel. See [Glyph construction](font-glyph-construction.md) for blocks, shades and symbols.

## 8. Plan what is still missing

```text
svfd --complete boxed.tvf needed.txt --plan
```

prints `100 present`: nothing is left to construct. With missing characters it lists, per character, the recipe or
generator it would use, without writing anything.

## 9. Validate the result

```text
svfd --validate boxed.tvf --require needed.txt
```

now reports `100 of 100 required characters covered` with exit code 0.

## 10. Make it repeatable with a batch

Save the steps as `tutorial.batch.json`:

```json
{
  "format": "tsharpvision-font-batch",
  "version": 1,
  "report": "out/tutorial-report.json",
  "steps": [
    { "op": "open", "name": "font", "input": "tsharpvision-sample.tvf" },
    { "op": "transform", "font": "font", "glyphs": "chars:ABC", "steps": ["dilate:h"] },
    { "op": "generate", "font": "font", "kind": "accents", "chars": "czech-slovak" },
    { "op": "generate", "font": "font", "kind": "box" },
    { "op": "validate", "font": "font", "require": "needed.txt" },
    { "op": "edit", "font": "font", "family": "Tutorial Pixels",
      "description": "Made by the Font Designer tutorial from the repository's sample font." },
    { "op": "save", "font": "font", "output": "out/tutorial.tvf", "provenance": "out/tutorial.provenance.json" },
    { "op": "export", "font": "font", "format": "ttf", "output": "out/tutorial.ttf", "family": "Tutorial Pixels" },
    { "op": "export", "font": "font", "format": "specimen", "output": "out/tutorial-specimen.png", "order": "unicode", "scale": 2 }
  ]
}
```

and run it:

```text
svfd --batch tutorial.batch.json
```

It writes `out/` (the font, its provenance sidecar, a pixel TrueType font, a specimen and a JSON report) only when
every step succeeded. Two runs in two folders give byte-identical outputs. Run it again with `--overwrite` after a
change; outputs are written through temporary files and renamed into place
([Output safety](font-designer-cli.md#output-safety)).

## Using the font in a theme

Put `out/tutorial.tvf` beside a theme and name it as the cell font; `cellGrid: "font"` lets it own the cell:

```json
"typography": { "cellFont": "tutorial.tvf", "cellGrid": "font", "pixelScaling": "uniform", "graphicGlyphs": "fontPreferred" }
```

See [Styled themes](styled-themes.md#font-owned-cell-grid). The pixel TrueType export (`out/tutorial.ttf`) can be
used the same way with `pixelGridWidth: 8` and `pixelGridHeight: 12`.
