# Font interchange formats

The [Font Designer](../tools/TSharpVision.FontDesigner/README.md) reads and writes a [TVF v1](tvf-format.md) font in
other formats: a pixel TrueType font, raw bitmap rows, a PNG atlas, PSF1, PSF2 and BDF. Each conversion says what the
other format keeps and what it does not; nothing is dropped silently. The same code serves the editor (File > Import,
File > Export), the [command line](font-designer-cli.md#--export) and batch manifests. TVF v1 itself is unchanged,
and the runtime reads only TVF and TrueType/OpenType.

## Capabilities

| Format | Export | Import | Lossless round trip |
|---|---|---|---|
| `ttf` pixel TrueType | yes | `pixel-ttf`: TrueType files whose outlines lie on a pixel grid, such as these exports | Bitmaps, cell, baseline, Unicode and aliases, glyph IDs (up to 32,510 glyphs), family, description, attribution; not legacy maps, source |
| `outline` TrueType/OpenType | no | rasterizes any font at a chosen cell (unchanged) | no: a rendering, not a conversion |
| `raw` rows | yes | yes, with `--cell` or a sidecar | With the sidecar: everything, byte for byte |
| `atlas` PNG | yes | yes, with `--cell` and the grid, or a sidecar | With the sidecar: everything, byte for byte |
| `specimen` PNG | yes | no: a labeled picture for people | no |
| `psf1` | yes | `psf` reads both | Bitmaps and Unicode, glyphs renumbered by position; no baseline, names, legacy maps |
| `psf2` | yes | `psf` | as PSF1, any width and count |
| `bdf` 2.1 | yes | yes, fixed cell only | Bitmaps, cell, baseline, Unicode, names; glyph IDs and legacy maps are not kept |
| WOFF, OTF export, proportional fonts | no | no | |

### What a conversion report says

Every export and import produces a conversion report: in the command's JSON report under `result.conversion`, as
warnings, and as notes in the editor. Each item has a category:

| Category | Meaning |
|---|---|
| `exact` | Kept as it is |
| `normalized` | Kept, written in the format's own canonical way (for example cell padding) |
| `transformed` | Kept in another form (for example aliases written once per character) |
| `defaulted` | Not in the source; a default was chosen and is named |
| `unsupported` | The format has no place for it and it is not written (for example legacy maps in TrueType) |
| `lost` | Information that the way back cannot recover (for example glyph IDs in BDF) |
| `unresolved` | Something the reader must still supply (for example Unicode for raw rows without a sidecar) |

`lossless` is true when nothing is `unsupported`, `lost` or `unresolved`. With `--strict` (or `"strict": true` in a
manifest) a conversion that is not lossless is refused with exit 3 and writes nothing. PSF has no baseline and no font
names, so a strict PSF export is always refused; it is meant for files that are used without them.

## Pixel TrueType export

`--export font.tvf ttf font.ttf` writes a TrueType font that draws the TVF bitmaps exactly:

* Each glyph is the union of its ink pixels as squares on a grid of `--units-per-pixel` font units (default 128,
  units per em must be 16-16384 and coordinates at most 32767): one outline per region, holes as inner contours, pixels
  that touch only at a corner kept separate, no collinear points, outer contours clockwise.
* Units per em = height × units per pixel. Advance = width; ascent = baseline; descent = height − baseline; line gap 0
  (hhea, OS/2 typo and win metrics agree, `USE_TYPO_METRICS` set). The font is monospaced (`post.isFixedPitch`, PANOSE
  monospaced, every advance equal).
* Tables: `head`, `hhea`, `maxp`, `OS/2` v4, `hmtx`, `cmap`, `loca`, `glyf`, `name`, `post` v2. Offsets 4-byte
  aligned, table checksums and `checkSumAdjustment` set. Created and modified dates are fixed, so the same font and
  options give the same bytes.
* `cmap`: format 4 for the Basic Multilingual Plane, under the Unicode and the Windows platforms; format 12 (all of
  Unicode) as well when there are supplementary characters, U+FFFF, or more BMP entries than format 4 holds. Aliases (several characters on one glyph) map to the same glyph.
* Glyph 0 is `.notdef`: an outlined box (`--notdef box`, default) or blank (`--notdef blank`). Every TVF glyph follows
  in ID order, named `gidN` after its TVF ID. Glyphs without a character are kept unless `--drop-unmapped`.
* Names: `--family` (default the TVF family), `--style` (default Regular), `--version` (default `Version 1.000`),
  `--postscript-name` (default from family and style without spaces and `[](){}<>/%-`), `--unique-id` (default from the names).
  The description and attribution go to the description and copyright records. Names are checked: at most 255
  characters, no control characters; a PostScript name of at most 63 printable ASCII characters without
  `[](){}<>/%`.
* More than 65,535 glyphs with `.notdef` is refused; nothing is truncated.

### Compatibility, and what is not promised

FreeType and SDL3_ttf (as the SDL drivers load fonts, hinting off) draw each glyph pixel for pixel at the cell height and
at 2× and 3×, and the SDL GPU driver accepts the export as a [pixel font](styled-themes.md#pixel-fonts) when the theme declares its grid. Other renderers, sizes that are not whole
multiples of the cell height, hinting, subpixel or gamma settings may anti-alias the edges or round them differently:
the outlines are exact, but no renderer-independent pixel identity is claimed. Legacy maps and the source text have no
place in TrueType and are reported as unsupported. Glyph IDs live in the `post` glyph names `gidN`; post format 2 can
name 32,510 glyphs, so a larger font is written with post format 3, and the export reports its glyph IDs as lost.

### Reading TrueType back

`--import pixel-ttf font.ttf font.tvf` accepts a TrueType font only when every outline is axis-aligned on a common
pixel grid, all advances are equal and the vertical metrics fit whole pixels; it then reads the bitmaps exactly,
keeps every glyph (`gidN` names give back the TVF IDs, other names number in glyph order), every Unicode mapping and
the names. The pixel size is the one the export declares (`head.lowestRecPPEM` holds the cell height); a font
without it gets the coarsest grid that every coordinate lies on, and the report says so, because ink that happens to
lie on every second pixel would then give a smaller cell. Curves, off-grid points, composite glyphs, CFF (OpenType `OTTO`) and collections are refused with a reason;
use `--import outline` to rasterize those.

## RAW layout contract

A raw export holds bitmaps only, glyph after glyph, with no header:

| Option | Values | Meaning |
|---|---|---|
| `--layout` | `rows` (default), `scanline` | `rows`: all rows of a glyph, then the next glyph. `scanline`: row 0 of every glyph, then row 1 of every glyph, ... |
| `--bit-order` | `msb` (default), `lsb` | Which bit of a byte is the leftmost pixel |
| `--pad` | `byte` (default), `word` | Each row padded to whole bytes, or to whole 16-bit words |
| `--order` | `glyphs` (default), `map:NAME`, `unicode` | Which glyphs and in which order; `--repertoire FILE` uses its scalars in order |
| `--missing` | `fail` (default), `blank` | An empty slot (a code without a glyph) is refused or written blank |

A row is `ceil(width / 8)` bytes, or with `word` padding `2 × ceil(width / 16)`. A glyph is `height` rows. Ink is a set
bit. With the defaults the bytes are the ones `--import rows` reads. Reading raw
back needs the cell (`--cell WxH`) and, for `scanline`, the glyph count (`--count`); `--offset` skips a header.
Without a sidecar the result has bitmaps only: Unicode is `unresolved` and the baseline `defaulted`.

## PNG atlas contract

An atlas is a grid of cells read by machines: `--columns` per row (default 16), each pixel drawn as a `--scale`
square (1 to 16), cells `--spacing` pixels apart (0 to 64) and `--margin` pixels from the edge, ink `--ink RRGGBB`
(default black) on `--paper RRGGBB` or `transparent` (default white). Cells are filled left to right, top to bottom in
the chosen order. The PNG is 8-bit RGB (RGBA when the paper is transparent), written by the Font Designer's own encoder (no image library), with no time or
text chunks.

Reading an atlas back needs `--cell WxH` and the grid (`--columns`, `--origin X,Y` of the first cell, `--spacing`,
`--scale`), or a sidecar. Each pixel is classified as ink or paper: `--ink auto` (default) accepts only images with two
colors or fully opaque against fully transparent; `dark`, `light` and `alpha` with `--threshold 1-255` classify
anything else. An image with shades and no explicit choice is refused, so antialiasing never turns into guessed
pixels. A scaled cell must be uniform within each square. PNG files are limited to 64 MiB and 16384 pixels a side,
and are decoded with checked chunk CRCs, zlib checksum and a bounded inflate.

A `specimen` is a labeled picture for people: a heading, scalar labels and a grid. It is not an atlas and cannot be
imported.

## The interchange sidecar

RAW and atlas exports write `--metadata FILE` (by convention the data file name plus `.json`) describing exactly what
the bytes hold. Read with the data, it gives back the TVF byte for byte.

```json
{
  "format": "tsharpvision-bitmap-interchange",
  "version": 1,
  "container": { "kind": "raw", "layout": "rows", "bitOrder": "msb", "pad": "byte", "offset": 0 },
  "dataSha256": "…",
  "font": { "width": 8, "height": 12, "baseline": 10, "sourceWidth": 8, "sourceHeight": 12,
            "family": "…", "description": "…", "source": "…", "attribution": "…" },
  "order": "glyphs",
  "slots": [ 0, 1, 2 ],
  "unicode": [ { "scalar": "U+0041", "glyph": 33 } ],
  "legacyMaps": [ { "name": "raw", "inverse": "none", "entries": [ { "code": "41", "glyph": 33 } ] } ]
}
```

| Field | Meaning |
|---|---|
| `container` | `raw`: layout, bit order, padding, offset. `atlas`: `columns`, `cellWidth`, `cellHeight`, `scale`, `spacing`, `margin`, `ink`, `paper` |
| `dataSha256` | The data file's SHA-256. A sidecar that does not match its data is refused |
| `font` | The cell, baseline, source cell and metadata of TVF v1 |
| `slots` | The glyph ID in each slot of the data, in order; `null` for a blank slot |
| `unicode`, `legacyMaps` | Every mapping, by glyph ID |

The reader is strict: unknown or duplicate properties, another `format` or a higher `version`, values out of range,
more than 262,144 slots or a file over 32 MiB are refused. The editor reads `NAME.json` beside a RAW or PNG file
automatically and offers the exact import first.

## PSF and BDF

`psf1` writes 8-pixel-wide fonts of 256 or 512 glyphs (`--fill-count` pads with blank glyphs, otherwise another count
is refused); `psf2` any width and count. Both write the Unicode table (with aliases as sequences of one) unless
`--no-unicode-table`. Glyphs are written in ID order and become positions; PSF has no baseline (an import uses
`--baseline` or a default near the bottom), no names and no legacy maps. On import, a character that the Unicode table
lists for two glyphs stays with the first (`duplicate-scalar`, unresolved); one listed twice for the same glyph is
simply mapped once (`repeated-scalar`, normalized), which loses nothing.

`bdf` writes BDF 2.1 with one fixed cell: `DWIDTH` is the width, `FONT_ASCENT` the baseline, each glyph's `BBX` its
ink box (`--bbox tight`, default) or the whole cell (`--bbox cell`). Unicode goes to `ENCODING` with
`CHARSET_REGISTRY "ISO10646"`; glyphs without a character are `ENCODING -1`; a glyph with several characters is
written once per character. Family, description, source and attribution are properties. An import reads fixed-cell
BDF only (every `DWIDTH` equal), accepts UTF-8 or Latin-1 text, merges glyphs with identical bitmaps
again and numbers glyphs in file order; proportional BDF is refused.

## Input safety

Every reader works on bytes already read under a size limit (TrueType 32 MiB, PNG 64 MiB, others 16 MiB, sidecars
32 MiB) and checks every count, offset and length against the data before using it. Work and memory are bounded too:
TrueType outlines at most 4 Mi points in all, cmap ranges at most 4 × 1,114,112 codes in all, BDF boxes at most 4096
pixels a side (rows are allocated only as they are read), PNG at most 16384 pixels a side and 64 Mi pixels, the TVF
glyph limit before glyphs are allocated. Text in JSON is checked for lone surrogates. A damaged or hostile file is
refused with a message naming the problem; it never produces a partial font.

The PNG decoder checks, before it allocates anything of the image's size: the file (and so the compressed data, which
is copied once) is at most 64 MiB; a side at most 16384 pixels and the image at most 64 Mi pixels; the inflated image
data at most 256 MiB plus one filter byte a row (so 8-bit RGBA reaches the pixel limit, 16-bit RGBA half of it); and no
more inflated data than deflate's maximum ratio (about 1032:1) allows for the compressed size, so a large header over a
small stream is refused as truncated at once. The data is inflated one row at a time and never more than one byte past
the expected size, so a zlib bomb stops there. A first pass proves that the stream is complete, not too long and has
valid row filters, using two row buffers; only then are the pixels allocated (at most 256 MiB, 4 bytes a pixel) and
decoded in a second pass. The largest atlas this program exports (also 64 Mi pixels) therefore still reads back: a
16 × 16 grid of 64 × 64 cells at scale 4 is a 4096 × 4096 image of 16 Mi pixels, well inside the limits. The
sidecar limit (32 MiB, 262,144 slots) is checked before it is parsed.

## Not in this version

* OpenType (CFF) and WOFF export or import, collections, color and bitmap-strike (`EBDT`, `sbix`) tables.
* Proportional fonts, kerning, hinting instructions.
