# TSharpVision Font (TVF) format, version 1

TVF stands for **TSharpVision Font**. A `.tvf` file is a bitmap-font resource: fixed-cell, one bit per pixel, with
explicit character maps. It is not an outline font and it does no text shaping.

A TVF file keeps three kinds of number apart:

| Number | Meaning |
|---|---|
| Glyph ID | The stable identity of one bitmap. It says nothing about a character. |
| Unicode scalar | A character of text. It shows a glyph only through the Unicode map. |
| Legacy code | A byte 0-255 of a historical character set. It shows a glyph only through a named legacy map. |

The [Font Designer](../tools/TSharpVision.FontDesigner/README.md) edits TVF files, and a program can read and write them
with the [package TSharpVision.Graphics](#using-a-tvf-font-from-net). Both SDL drivers read it as the
[base font](drivers.md#bitmap-tvf-base-fonts), and [styled themes](styled-themes.md#tvf-bitmap-fonts) of the SDL GPU driver
read it as cell font and UI font. The text drivers use no fonts.

## Conventions

* All integers are unsigned and little-endian.
* Sections follow each other with no padding and in the order below.
* There is exactly one valid encoding of a font. A reader rejects any other, so loading and saving a valid file
  gives the same bytes.

## Layout

| Section | Size |
|---|---|
| Header | 48 bytes |
| Metadata | `metadataLength` bytes |
| Glyph records | `glyphCount * (4 + rowBytes * height)` bytes |
| Unicode map | `unicodeCount * 8` bytes |
| Legacy maps | the rest of the file |

`rowBytes = (width + 7) / 8`, rounded down.

### Header

| Offset | Size | Field | Rule |
|---:|---:|---|---|
| 0 | 4 | `magic` | `54 56 46 1A` ("TVF" and 0x1A) |
| 4 | 2 | `version` | 1. A reader rejects 0 and every newer version. |
| 6 | 2 | `headerSize` | 48 |
| 8 | 4 | `fileLength` | the exact length of the file |
| 12 | 4 | `crc32` | CRC-32 of the whole file, computed with these four bytes as zero |
| 16 | 2 | `width` | 1-64 pixels |
| 18 | 2 | `height` | 1-64 pixels |
| 20 | 2 | `baseline` | 1-`height`: the number of rows above the baseline |
| 22 | 2 | `flags` | 0 |
| 24 | 4 | `glyphCount` | 1-65536 |
| 28 | 4 | `unicodeCount` | 0-131072 |
| 32 | 2 | `legacyMapCount` | 0-16 |
| 34 | 2 | `reserved` | 0 |
| 36 | 4 | `metadataLength` | the exact length of the metadata section |
| 40 | 2 | `sourceWidth` | 0-65535, the glyph width the font was imported from. 0 is unknown. |
| 42 | 2 | `sourceHeight` | 0-65535, as above |
| 44 | 4 | `reserved` | 0 |

The CRC is the one of zlib and PNG (reflected polynomial 0xEDB88320, initial value and final XOR 0xFFFFFFFF). It is
there because a changed bit in a bitmap or a map would otherwise be a valid, wrong font.

### Metadata

Four strings, always present, in this order:

| String | Largest UTF-8 length | Rule |
|---|---:|---|
| family | 256 | not empty |
| description | 4096 | may be empty |
| source | 4096 | may be empty |
| attribution | 1024 | may be empty |

Each is a 2-byte length and that many bytes of UTF-8, without a byte order mark or terminator. Control characters are
not allowed, except line feed in the last three.

### Glyph record

| Size | Field | Rule |
|---:|---|---|
| 4 | `glyphId` | 0-16777215, strictly ascending |
| `rowBytes * height` | `rows` | top row first; in each byte bit 7 is the leftmost pixel |

A set bit is ink. Unused bits at the right end of a row are zero. Glyph IDs need not be contiguous.

A glyph without ink is a real, blank glyph. A character that maps to it is drawn blank and takes no fallback.

### Unicode map

| Size | Field | Rule |
|---:|---|---|
| 4 | `scalar` | U+0000-U+10FFFF without U+D800-U+DFFF, strictly ascending |
| 4 | `glyphId` | an existing glyph |

A scalar occurs once. Several scalars may name one glyph (aliases). A scalar that is absent is *unmapped*, which is
not the same as mapped to a blank glyph. There is no implicit map: glyph 65 is not `A` unless an entry says so.

### Legacy map

The maps are sorted by name, byte by byte, and a name occurs once.

| Size | Field | Rule |
|---:|---|---|
| 1 | `nameLength` | 1-32 |
| `nameLength` | `name` | ASCII: `a-z`, `0-9`, `-` and `.`, starting with a letter or digit |
| 1 | `inversePolicy` | 0 or 1, see below |
| 2 | `entryCount` | 0-256, and at most 128 with policy 1 |
| `entryCount * 5` | entries | a 1-byte code, strictly ascending, then a 4-byte existing glyph ID |

A code that has no entry is an empty slot.

| `inversePolicy` | Meaning |
|---:|---|
| 0, none | Every code has its own entry or none. |
| 1, high-bit inverse | Entries are for codes 0-127 only. Code `128 + n` is the glyph of code `n` with ink and paper exchanged over the whole cell. |

Policy 1 describes computers that show inverse video with the high bit of a character code. It is a property of one map. It adds no glyphs and has no effect
on Unicode text.

Map names are labels. These are the conventional ones:

| Name | Use |
|---|---|
| `ascii` | ASCII |
| `cp437`, `cp852` | IBM code pages 437 and 852 |
| `raw` | Positions in an imported file, when nothing is known of their meaning |

## Reading safely

`TvfFont.Load` does this. For a reader of your own:

1. Read no more than 16 MiB, and reject a larger file.
2. Check the magic, then the version, then the header size, the length and the CRC.
3. Check each count against its limit and against the bytes that remain **before** allocating for it, in arithmetic
   that cannot overflow.
4. Reject bytes after the last legacy map.

## Version policy

- Version 1 is frozen. Its layout, limits and meaning do not change during TSharpVision 2.x, so a file that is valid today
  stays valid, and a version 1 file written by any 2.x tool can be read by the SDL drivers of every 2.x version.
- Version 1 has no optional sections. Its reserved fields stay zero, and a reader rejects anything else.
- A change of the format gets a new version number. Readers of version 1 reject a newer file and say so; they never read a
  part of it. A driver that learns a newer version keeps reading version 1.
- The same holds for the .NET API below and for a `.tvf` file as the [base font](drivers.md#bitmap-tvf-base-fonts) of the SDL drivers
  (`[graphics] fontName`, or `GraphicsDriverConfiguration.FontName` in code). A theme of the SDL GPU driver can name one as well; the
  format of themes is still a [preview](migration-1.5-to-2.0.md#preview-apis), and so is `StyledThemeDocument.ImportFont`, which copies a font into a theme and checks it.
- The names of legacy maps are not reserved by the format. A new name is no format change.

## Using a TVF font from .NET

The package `TSharpVision.Graphics` reads and writes TVF files with the types of the namespace `TSharpVision.Tvf`. It
works in any .NET 10 or later program, also under Native AOT, and needs no SDL and no TSharpVision application:

```shell
dotnet add package TSharpVision.Graphics --prerelease
```

| Type | Use |
|---|---|
| `TvfFont` | A valid font that does not change: size, baseline, texts, glyphs and maps. `Load` and `Save` take a path or a stream, `Load` also the bytes, and `ToArray` gives them. |
| `TvfFontBuilder` | Makes a font, a new one or from `TvfFont.ToBuilder()`. It refuses at once what the format does not allow. |
| `TvfGlyph` | One bitmap, unchangeable. |
| `TvfLegacyMap` | A named map from old character codes to glyph IDs. |
| `TvfMetadata` | Family, description, source and attribution. |
| `TvfFormat` | The limits of the format, and `HasSignature` to recognize a file. |
| `TvfException` | The file or the value is no valid TVF; the message is the reason. A file that cannot be opened gives the usual `IOException` or `UnauthorizedAccessException`. |

The examples need `using TSharpVision.Tvf;` and a `string path`.

Create and save a font:

```csharp
// 8x8 pixels with 7 rows above the baseline.
var builder = new TvfFontBuilder(8, 8, 7, new TvfMetadata("Box Demo", Attribution: "Public domain"));

// A glyph from its rows, bit 7 on the left, or from a function of x and y.
int box = builder.AddGlyph(TvfGlyph.FromRows(8, 8, [0xFF, 0x81, 0x81, 0x81, 0x81, 0x81, 0x81, 0xFF]));
int dot = builder.AddGlyph(TvfGlyph.Create(8, 8, (x, y) => x is 3 or 4 && y is 3 or 4));

// Only this map decides what a text shows.
builder.MapUnicode('\u25A1', box);
builder.MapUnicode('\u00B7', dot);
builder.MapUnicode(' ', builder.AddGlyph(TvfGlyph.Blank(8, 8)));

// The codes of an old character set are apart from it.
builder.SetLegacyMap(new TvfLegacyMap("raw", entries: [new(0, box), new(1, dot)]));

TvfFont font = builder.Build();
font.Save(path);
```

Read a font and look at a glyph:

```csharp
TvfFont font;
try
{
    font = TvfFont.Load(path);
}
catch (TvfException ex)
{
    Console.WriteLine($"Not a valid TVF font: {ex.Message}.");
    return;
}

Console.WriteLine($"{font.Metadata.Family}: {font.Width}x{font.Height}, baseline {font.Baseline}, {font.Glyphs.Count} glyphs");
if (font.GetGlyph('\u25A1') is { } glyph) // null: the font does not have this character
{
    for (int y = 0; y < glyph.Height; y++)
        Console.WriteLine(string.Concat(Enumerable.Range(0, glyph.Width).Select(x => glyph[x, y] ? '#' : '.')));
}
```

Change a copy of a font. Glyphs keep their IDs:

```csharp
TvfFont font = TvfFont.Load(path);

TvfFontBuilder builder = font.ToBuilder();
builder.Metadata = font.Metadata with { Description = "With a filled box." };
builder.MapUnicode('\u25A0', builder.AddGlyph(TvfGlyph.Create(8, 8, (_, _) => true)));

using FileStream stream = File.Create(newPath); // or any other stream
builder.Build().Save(stream);
```

`GetGlyph` returns null for a character that the font does not have, and a glyph with `IsBlank` for one that is drawn
blank. `GetLegacyGlyph` takes the name of a legacy map and a code, and applies the inverse policy of the map.

### Data and drawing

These types hold the data of a font. They draw nothing: size on the screen, scaling, fallback characters, borders and
colors belong to the SDL drivers, which read a `.tvf` file by its name:

* as the [base font](drivers.md#bitmap-tvf-base-fonts) of both SDL drivers, in the configuration or in code;
* as cell font or UI font of a [theme](styled-themes.md#tvf-bitmap-fonts) of the SDL GPU driver.

A view of an application can draw a glyph itself, pixel by pixel with `TvfGlyph[x, y]`. Text drivers use no fonts.
The [Font Designer](../tools/TSharpVision.FontDesigner/README.md) is the editor for TVF files, the
[.NET tool](tools.md#theme-designer-and-font-designer) `svfd`.

## Example

A complete font of 91 bytes: one 8x8 glyph with ID 7, a box, baseline 7, family `Box`, mapped from U+25A1 and from
code 1 of the map `raw`.

```text
0000  54 56 46 1A 01 00 30 00  5B 00 00 00 2E 42 F9 EB   header, with its CRC
0010  08 00 08 00 07 00 00 00  01 00 00 00 01 00 00 00
0020  01 00 00 00 0B 00 00 00  00 00 00 00 00 00 00 00
0030  03 00 42 6F 78 00 00 00  00 00 00                  metadata: "Box" and three empty strings
003B  07 00 00 00 FF 81 81 81  81 81 81 FF               glyph 7
0047  A1 25 00 00 07 00 00 00                            U+25A1 is glyph 7
004F  03 72 61 77 00 01 00 01  07 00 00 00               map "raw", no inverse, code 1 is glyph 7
```

A reader in Python, for the header and the bitmaps:

```python
import struct, zlib

data = open("font.tvf", "rb").read()
magic, version, size, length, crc = struct.unpack_from("<4sHHII", data)
assert magic == b"TVF\x1a" and version == 1 and length == len(data)
assert zlib.crc32(data[:12] + bytes(4) + data[16:]) == crc
width, height, baseline, _, glyphs = struct.unpack_from("<HHHHI", data, 16)
metadata, = struct.unpack_from("<I", data, 36)
stride, at = (width + 7) // 8, size + metadata
for _ in range(glyphs):
    glyph_id, = struct.unpack_from("<I", data, at)
    rows = [data[at + 4 + y * stride:at + 4 + (y + 1) * stride] for y in range(height)]
    at += 4 + stride * height
```
