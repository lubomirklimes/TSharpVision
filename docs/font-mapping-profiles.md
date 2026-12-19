# Font mapping profiles, version 1

A mapping profile is a text file that says which position of a bitmap font is which Unicode character. The
[Font Designer](../tools/TSharpVision.FontDesigner/README.md) applies one with *Map > Apply Unicode Mapping Profile*
(Shift+F8). A profile holds numbers and text, never a bitmap. The [TVF format](tvf-format.md) is not affected: applying
a profile writes ordinary entries of the Unicode map, and a TVF does not remember the profile.

## Why a font can show bytes and no text

A raw import gives a font glyphs and a legacy map of their positions. Text uses only the Unicode map, which such an
import leaves empty, so every character is a crossed box while the byte preview looks right. Four kinds of number are
involved, and none is another:

| Number | The letter A in a screen-code layout |
|---|---|
| Glyph ID | 33 (0x21) |
| Screen code, the position in the imported file | 21 |
| The character code of the source encoding | 41 |
| Unicode scalar | U+0041 |

## File

* UTF-8 JSON, at most 1 MiB. A byte order mark is allowed. Comments and trailing commas are not.
* The canonical name is `<id>.tvmap.json`. The program lists the files of that name in its `MappingProfiles` folder,
  which is found beside the program, whatever the working directory is. *Browse* opens a JSON file of any name from
  anywhere, for the rest of the session.
* [`mapping-profile.schema.json`](../tools/TSharpVision.FontDesigner/MappingProfiles/mapping-profile.schema.json) gives
  editors completion and checks. The loader checks more, and it is the authority.
* An unknown property, a duplicate property and an unknown `schemaVersion` are errors. A mistyped key cannot silently
  drop a rule.

## Top level

| Key | Required | Meaning |
|---|---|---|
| `schemaVersion` | yes | the integer `1` |
| `id` | yes | 1-40 characters `a-z 0-9 - .`, stable |
| `name` | yes | the name in the list, up to 48 characters |
| `description` | yes | what it is for, up to 200 |
| `entries` | yes | the rules, see below |
| `source` | unless inherited | the positions of the font that it counts in |
| `extends` | no | the ID of a profile whose data it starts with |
| `transform` | no | a conversion from the profile's codes to positions |
| `expected` | no | `width`, `height` and `glyphs` of a usual font. Another one gets a warning that can be confirmed |
| `completeness` | no | `status` (`complete` or `partial`) and a `note` of up to 120 characters |
| `layout` | no | the layout in words, up to 60 |
| `language`, `encoding`, `attribution` | no | metadata, up to 400 each |
| `references` | no | where the assignments come from, a list of strings |
| `$schema` | no | for editors |

Codes are hexadecimal strings of 1-6 digits without a prefix: `"41"`, `"20-5F"`. A scalar is `U+` and at least four
hexadecimal digits: `"U+0041"`, `"U+1FB87"`.

### `source`: the address space is explicit

```json
"source": { "space": "glyphId" }
```

```json
"source": { "space": "legacyCode", "maps": ["raw"] }
```

`glyphId` counts the font's glyph IDs. `legacyCode` counts the codes of a named legacy map, and `maps` names the maps
whose codes the profile knows, in the order of preference. Nothing is inferred: a code is not ASCII and a glyph ID is
not a character. The user can choose another map or the glyph IDs, and has to confirm that mismatch.

A code that a map derives by inversion (80-FF with the inverse policy) is never a target: inverse video is a property
of that map and no character.

### `transform`: codes to positions

A profile may be written in the codes of a character set while the font is in another order. The conversion is
declared as segments, and each moves a range as a whole:

```json
"transform": {
  "name": "character code to screen position",
  "segments": [
    { "codes": "00-1F", "to": "40" },
    { "codes": "20-5F", "to": "00" },
    { "codes": "60-7F", "to": "60" }
  ]
}
```

Code 41 (A) is thereby position 21. Segments may overlap neither in codes nor in positions, and a mapped code needs
a segment. Without a transform a code is its position. There are no scripts and no formulas.

### `entries`

Each code occurs once.

| Key | Meaning |
|---|---|
| `codes` | a code or a range |
| `unicode` | its scalar. For a range it is the scalar of the first code and the others follow in order |
| `except` | codes and ranges inside `codes` that the rule leaves out, for another entry to give |
| `blank` | `true`: the glyph is expected without ink, as a space is |
| `aliases` | further scalars of the same glyph, each with an `intent`. Only for a single code. Never applied unless chosen |
| `status` | `unresolved`, `control`, `inverse` or `reserved`, instead of a character |
| `reason` | required with a status, up to 160 characters. The review shows it |
| `replaces` | `true`: required, and only allowed, to change an inherited code |

| Status | Unicode | In the review |
|---|---|---|
| `unresolved` | none | listed near the top: the profile is incomplete there |
| `control` | none, or `unicode` as the code's picture | the picture is optional and starts off |
| `inverse` | none | one excluded row for the range |
| `reserved` | none | one excluded row for the range |

U+0000-001F and U+007F-009F are never assigned, also not as a picture: a picture of a control is a printable
character such as U+2191.

Two entries may claim one scalar. If that leads to two different glyphs the review shows a collision and takes
neither until one is chosen. An alias may not be a scalar of another position.

### Inheritance

`extends` takes an ID, never a path. Its file `<id>.tvmap.json` is looked for beside the profile and then among the
built-in ones; up to four levels, without loops. A child inherits the entries, `source`, `expected` and the metadata
it does not give, except the name, the description and the completeness. It cannot change the transform, because the
inherited entries are written in those codes.

A complete profile that changes one position for a font of which you know better:

```json
{
  "schemaVersion": 1,
  "id": "my-cp852",
  "name": "CP852 with the euro sign",
  "description": "Code page 852, for a font that has the euro sign instead of the currency sign.",
  "extends": "cp852",
  "entries": [
    { "codes": "CF", "unicode": "U+20AC", "replaces": true }
  ]
}
```

## An example from nothing

A font that has capitals at glyphs 00-19, digits after them, and a space. The file
[`illustrative.tvmap.json`](../tools/TSharpVision.FontDesigner/Samples/illustrative.tvmap.json) is a longer one.

```json
{
  "schemaVersion": 1,
  "id": "capitals-and-digits",
  "name": "Capitals, then digits",
  "description": "Glyphs 00-19 are A-Z, 1A-23 are 0-9, 24 is a space.",
  "completeness": { "status": "partial", "note": "Glyph 25 is not known." },
  "source": { "space": "glyphId" },
  "expected": { "glyphs": 38 },
  "entries": [
    { "codes": "00-19", "unicode": "U+0041" },
    { "codes": "1A-23", "unicode": "U+0030" },
    { "codes": "24", "unicode": "U+0020", "blank": true },
    { "codes": "25", "status": "unresolved", "reason": "Not described by the font's author." }
  ]
}
```

A code page is written in its own codes, for a map that really has them:

```json
{
  "schemaVersion": 1,
  "id": "cp437-excerpt",
  "name": "CP437, an excerpt",
  "description": "Printable ASCII and three codes of IBM code page 437, to show the form.",
  "extends": "printable-ascii",
  "source": { "space": "legacyCode", "maps": ["cp437"] },
  "entries": [
    { "codes": "80", "unicode": "U+00C7" },
    { "codes": "81", "unicode": "U+00FC" },
    { "codes": "82", "unicode": "U+00E9" }
  ]
}
```

## What applying does

1. The profile expands into rows in a fixed order, each with the profile, entry and line it comes from.
2. A free key is proposed. An existing key is kept unless its row is chosen, and a repoint asks once more.
3. A glyph that is blank where ink is expected, or the reverse, starts off: a mapped blank glyph would hide the
   fallback character.
4. *Finish* writes one font as one Undo step. Only the Unicode map differs: bitmaps, glyph IDs and legacy maps stay.

A position that the profile does not mention is listed as *not listed*, and a position that the profile knows and the
font lacks as *not in font*.

The command line applies a profile the same way, with each choice made by an option:
`svfd --map <font.tvf> <profile> <output.tvf>`, and `--profile <profile>` checks and summarizes a
profile. See the [command-line reference](font-designer-cli.md).

## Limits and errors

| Limit | Value |
|---|---:|
| file | 1 MiB |
| JSON depth | 16 |
| expanded codes and aliases, inherited ones included | 65536 |
| inheritance | 4 levels |
| legacy position | 00-FF |
| glyph position | 0-FFFFFF |
| items of `except`, `aliases`, `references` | 256 each |
| transform segments | 64 |

An error names the file and, as far as they are known, the profile, the entry and the line. A file with an error is
listed as unusable and changes nothing; the other profiles still work.

## The profiles that are shipped

Their sources are in
[MappingProfiles/README.md](../tools/TSharpVision.FontDesigner/MappingProfiles/README.md).

| ID | Counts in | State |
|---|---|---|
| `printable-ascii` | a map named `ascii` | 95 characters |
| `cp852` | a map named `cp852` | 223 characters |

A profile for any other layout is a file of your own: open it with *Browse*, name it on the command line, or put it in
the `MappingProfiles` folder beside the program.

## In themes

The themed renderer reads the Unicode map and never a legacy map. In screen cells it draws U+2500-259F itself,
so that borders join, unless the theme sets [`graphicGlyphs`](styled-themes.md#tvf-bitmap-fonts) otherwise, and it takes characters above U+FFFF from the built-in font. A profile may map those; the Font
Designer's preview shows the font's glyphs for them, and a theme's cells do not.
