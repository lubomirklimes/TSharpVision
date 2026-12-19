# Font Designer glyph construction

Font Designer 2.0 can make glyphs from other glyphs and from parameters: transforms, composition, accented letters,
box drawing, block elements, shades, arrows and simple geometric symbols, declarative recipes, and the completion of a
repertoire. The same operations serve the editor (Tools menu), the command line and batch manifests. They change
only the TVF document in memory; the format (TVF v1), the runtime and the renderer are unchanged.

None of this is automatic font design. Every operation is deterministic and explicit, shows or reports what it did,
and leaves a glyph that it cannot make well unmade rather than drawn badly. Generated and composed glyphs still need a
person's visual review.

* [Operations](#operations)
* [Transforms](#transforms)
* [Composition](#composition)
* [Accented letters](#accented-letters)
* [Graphic glyphs](#graphic-glyphs)
* [Recipes](#recipes)
* [Repertoire completion](#repertoire-completion)
* [Similarity](#similarity)
* [Provenance](#provenance)
* [Limits](#limits)

## Operations

Every operation takes the font and returns a new font with a record of what changed: each glyph changed (with the
pixels it lost to clipping), each glyph added, each mapping made, and findings (`clipped`, `approximate`,
`not-generated`, `kept-existing`, `check`, `structure`, `refused`, `blocked`, `incomplete`, `conflicting`). Nothing
is written until the whole operation has succeeded; a refusal changes nothing.

Common policies:

| Policy | Values | Meaning |
|---|---|---|
| overflow | `reject` (default), `clip` | When ink would leave the cell: refuse (exit 3), or clip it and count the lost pixels |
| on existing | `skip`, `fail`, `replace` | When the target character is mapped already: keep it (generators' default), refuse (composition's default) or replace the glyph in place |
| alternative | | Add the glyph without a mapping; the existing character stays |

The cell changes only by an explicit cell operation (`--cell-pad`, or *Cell size* in the editor), and that is
refused when the cell would leave 1-64 pixels.

## Transforms

A transform is a step `NAME` or `NAME:ARGS`. Steps apply in order to each selected glyph in its own cell; glyph IDs
and mappings stay. A selection is a comma-separated list of `all`, `#ID`, `#ID-#ID`, `U+XXXX`, `U+XXXX-U+YYYY`, a
single character, `czech-slovak`, or `chars:TEXT` (which must come last).

| Step | Does |
|---|---|
| `translate:DX,DY` | Moves the ink |
| `flip-h[:cell\|ink]`, `flip-v[:cell\|ink]` | Mirrors across the cell (default) or within the ink box |
| `rotate:90\|180\|270` | Turns the ink box clockwise about its own center. The cell does not turn: a non-square cell keeps its shape, and ink that no longer fits is overflow |
| `scale:K[,bottom\|center\|top]` | Enlarges the ink box K times (1-8), nearest neighbor |
| `resample:W,H[,anchor]` | Resamples the ink box to W x H, nearest neighbor |
| `shear:STEP[,PIVOT]` | Slants: each STEP rows above PIVOT (default the baseline row) move one pixel |
| `invert` | Exchanges ink and paper over the whole cell |
| `align:H,V[,MARGIN]` | Places the ink box: H `left\|center\|right\|keep`, V `top\|middle\|bottom\|baseline\|keep` |
| `baseline[:OFFSET]` | Stands the ink on the baseline |
| `crop:X,Y,W,H`, `clear:X,Y,W,H` | Keeps or erases a rectangle; erased ink is counted |
| `keep-rows:A,B`, `clear-rows:A,B` | Keeps or erases a band of rows, for example to take a mark off a letter |
| `delete-row:Y`, `insert-row:Y` | Removes a row (rows above move down) or doubles it (rows above move up) |
| `elide:N` | Shortens by N rows, each taken from a run of identical rows, so stroke weight stays |
| `thicken-h:N[,right\|left\|both]`, `thicken-v:N[,down\|up\|both]` | Widens vertical or horizontal strokes |
| `dilate:cross\|square\|h\|v[,N]` | Grows the ink |
| `erode:cross\|square\|h\|v[,N[,paper\|extend]]` | Shrinks the ink; the cell edge counts as paper or as its edge pixel |
| `outline[:outer\|inner[,cross\|square]]` | The ring around the ink, or the edge of the ink |

Morphology reports what it did to the topology: the number of connected parts and holes before and after, so a
dilation that closes a counter or an erosion that breaks a stroke is visible.

## Composition

A glyph is composed from components in order. A component is

    SOURCE[;font=NAME][;dx=N][;dy=N][;mode=or|and|xor|subtract|replace][;t=STEP]...

`SOURCE` is a character, `U+XXXX` or `#ID` of the document, or of a reference font named with `font=`, or
`art=ROW/ROW/...` with `#` for ink and `.` for paper. A component from a font of another cell is first placed on the
baseline, centered across; `t=` applies a transform step to it in its own cell; `dx`, `dy` move it. Modes combine it
with what is there: `or` (union, default), `and`, `xor`, `subtract` (its ink becomes paper), `replace` (its whole
rectangle replaces what was there).

Refused, with nothing changed: a missing source or reference (`missing-source`, exit 1), a target that is mapped
(`mapping-conflict`, exit 3, unless replace or alternative), ink outside the cell (`clipping`, exit 3, unless clip).
A component that touches existing ink is reported.

## Accented letters

Twelve marks: acute, grave, caron, circumflex, diaeresis, ring, tilde, macron, breve, dot above, cedilla and ogonek.
A letter is decomposed by Unicode (`Č` = `C` + caron); its base must be mapped. The mark comes, in order, from:

1. the font's own accented letters (the acute of `é`, the caron of `Š`) or spacing accents (`´` `ˇ` `¨`);
2. a reference font named as the mark font;
3. built-in templates, scaled to the cell.

The mark is placed above, below or beside the letter. Upper and lower case use the room above their own ink. The
carons of `d`, `t`, `l` and `L` go beside the letter as an apostrophe-like stroke (configurable).

The room policy says what may happen to the letter to make room: `reject` never changes it, `shift` (default) may move
it down into free rows, and `elide` may also remove repeated rows (each from a run of identical rows, so the stroke
weight stays). A letter is never clipped or silently shortened: a proposal that changed the letter or touches it is
marked *check*, and a letter that cannot be made is refused with what would help (`elide`, a smaller mark as art, a
transform of the base, or drawing it). Recipes can give a mark as art (`markArt`).

`czech-slovak` is the set Á Ä Č Ď É Ě Í Ĺ Ľ Ň Ó Ô Ŕ Ř Š Ť Ú Ů Ý Ž and their lower-case letters.

## Graphic glyphs

### Box drawing

U+2500-U+2503 and U+250C-U+254B (dashed lines are not generated), the double and mixed pieces U+2550-U+256C and the half lines U+2574-U+257F are generated from their
topology: each character is four arms (left, right, up, down), each none, light, heavy or double. The geometry is the
rows and columns of the light, heavy and double lines; it is measured from the font's own `─ │ ═ ║ ━ ┃` when it has
them (or from another font with `--geometry-from`), and otherwise centered: light lines `max(1, H/16)` rows and
`max(1, W/8)` columns, double lines one gap apart, heavy lines twice light.

A double line that crosses a double line is broken inside the junction; corners of two doubles nest. Each generated
glyph is checked at its four edges (its edge profile must be its arms'), and the frames of every style (single, double,
mixed, heavy) are assembled and checked at every seam. A cell too small for a style reports the characters it cannot
draw (`not-generated`) instead of drawing them. Existing characters are kept unless replaced.

### Block elements

Halves, eighths and quadrants (U+2580-U+2590, U+2594-U+259F) are exact integer masks. An eighth boundary at `n·k/8`
pixels is `floor(n·k/8)`, one more when the remainder exceeds 4; a boundary that does not fall on a whole pixel is
reported as `approximate`, never claimed exact. The set is checked for complementary pairs (▀ and ▄ cover the cell
exactly once) and equal neighbors.

### Shades

`░ ▒ ▓` are a tile repeated from a phase. The defaults are 25%, 50% and 75% patterns; `--tile ART` and `--phase X,Y`
choose others. A tile that does not divide the cell would show a seam between cells and is refused
(`incompatible-geometry`) unless `--allow-seam`. The density of each shade is reported, and the set is checked for
order and for light and dark being complementary.

### Arrows and symbols

`← ↑ → ↓ ↔ ↕ ■ □ ▪ ▫ ▬ ▭ ▲ ► ▼ ◄` are drawn on the light line's axis, so they line up with box drawing, with
`--margin`, `--stroke` and `--head`. A shape the cell cannot hold is reported.

## Recipes

A recipe file is JSON, at most 1 MiB and 4096 recipes, read strictly:

```json
{
  "format": "tsharpvision-glyph-recipes",
  "version": 1,
  "expect": { "cell": "8x10", "baseline": 8 },
  "defaults": { "onExisting": "fail", "overflow": "reject" },
  "recipes": [
    { "id": "o-slash", "target": "U+00F8", "op": "compose", "components": ["o", "art=..#/.#./#..;dx=2;dy=4"] },
    { "id": "o-slash-acute", "target": "U+01FF", "op": "accent", "source": "U+00F8", "marks": ["acute"] },
    { "id": "turned-a", "target": "U+0250", "op": "transform", "source": "a", "transforms": ["rotate:180", "baseline"] },
    { "id": "exclamation", "target": "!", "op": "copy", "source": "!", "font": "ref" },
    { "id": "degree", "target": "U+00B0", "op": "bitmap", "art": ["........", "..##....", ".#..#...", "..##....", "........",
      "........", "........", "........", "........", "........"] },
    { "id": "hyphen", "target": "U+2010", "op": "alias", "source": "-" },
    { "id": "bold-z", "target": "Z", "op": "transform", "source": "Z", "transforms": ["thicken-h:1"], "mode": "alternative" },
    { "id": "light-shade", "target": "U+2591", "op": "generate", "tile": "#.../..#.", "phase": ["1", "0"] }
  ]
}
```

| Property | Meaning |
|---|---|
| `id` | 1-64 characters `a-z A-Z 0-9 - _ .`, unique |
| `target` | The character made; two recipes for one target are a `mapping-conflict` |
| `op` | `copy` or `transform` (`source`, `font`?, `transforms`?), `compose` (`components`), `accent` (`source`?, `marks` such as `caron` or `caron:beside`, `room`, `gap`, `allowTouch`, `besideLetters`, `markFont`, `markArt`, `templates`), `generate` (the generator's options), `bitmap` (`art`: the whole cell), `alias` (`source`) |
| `mode` | `map` (default) or `alternative` (an unmapped glyph; the target's glyph stays) |
| `onExisting`, `overflow` | As above; `defaults` sets them for every recipe |
| `expect` | The cell and baseline the recipes were written for; another font is refused (`incompatible-geometry`) |
| `note` | Up to 500 characters, kept in the provenance |

Recipes are data. Nothing in a file is executed: there are no expressions, loops, includes or plug-ins. A recipe
that reads a character another recipe makes runs after it, whatever the file order; ties keep file order, so a run is
deterministic. A cycle is refused before anything runs (`cyclic-recipe`). A recipe may read its own target (an edit of
an existing glyph). By default a run is all or nothing; `--keep-going` writes what could be made and reports refused
recipes and those blocked by them (exit 3).

The recipe format has its own version, independent of TVF v1.

## Repertoire completion

`--complete FONT REPERTOIRE --plan` sorts every required character of a repertoire file (the format of
`--coverage`):

| Class | Meaning |
|---|---|
| `present` | Mapped as the repertoire expects |
| `recipe` | A recipe in `--recipes` makes it |
| `reference` | A reference font has it (references are tried in order) and its cell fits |
| `alias` | `--alias A=B` maps it to an existing glyph |
| `blank` | Expected blank (a space), made as a blank glyph |
| `accent` | An accented letter whose base and mark are available |
| `generator` | A graphic generator draws it |
| `manual` | Nothing above: someone has to draw it |
| `unsupported` | A control or noncharacter, or a character a generator was asked for but this cell cannot draw |
| `conflicting` | Mapped, but to a glyph the repertoire does not expect (ink where blank is required, or the replacement glyph); left alone |

The plan changes nothing. Applying it (`--complete FONT REPERTOIRE OUT`, or the editor's preview) makes the safe
proposals in one operation, in a fixed order (references, blanks, generators, recipes, accents, aliases); `--select`
or `--accept-unsafe` choose others. Existing glyphs and mappings never change, and a character is never mapped to a
blank or unrelated glyph to look covered. The result is structural: coverage is not appearance.

## Similarity

`--similar FONT GLYPH` ranks the glyphs most like one glyph by identical bitmaps, differing pixels (Hamming), shared
ink (IoU), ink box, and the best translation within `--shift` pixels (0-4). It is bounded (at most 4,000,000 pixel
comparisons; the shift radius is reduced and reported beyond that) and deterministic. It is a suggestion only: no
mapping is ever made from similarity.

## Provenance

Commands with `--provenance FILE`, and batch `save` steps with `provenance`, write a provenance sidecar
(`tsharpvision-font-provenance` version 1). A constructed glyph gets the origin `generated` (drawn from parameters),
`constructed` (composed, accented, made by a recipe) or `modified` (transformed in place), and a `construction` object:

```json
{ "id": 41, "origin": "constructed", "input": "font", "operation": "steps[3] recipes",
  "construction": { "kind": "composed", "algorithm": "compose", "recipe": "o-slash",
                    "parameters": { "component01": "o", "component02": "art=..#/.#./#..;dx=2;dy=4" },
                    "sources": [ { "font": "document", "glyph": 22, "scalar": "U+006F" } ] } }
```

Readers should ignore properties that they do not know. The editor
does not keep provenance: a font changed in the editor and saved has no sidecar.

## Limits

* Monospaced bitmap cells of TVF v1 only; no proportional fonts, kerning or shaping.
* Generators draw the listed families only; arbitrary characters are not generated.
* Composed and accented letters follow simple placement rules; a small cell often needs a person.
* Shades and symbols follow generic patterns; a font's own historical patterns differ and are kept unless replaced.
* No scripting, no AI, no outline (vector) construction.
