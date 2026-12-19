# Built-in mapping profiles

These files are data: code numbers, Unicode scalars and notes. They hold no glyphs. The format is described in
[Font mapping profiles](../../../docs/font-mapping-profiles.md).

| ID | For | Source |
|---|---|---|
| `printable-ascii` | a legacy map named `ascii`: codes 20-7E, no controls | RFC 20 |
| `cp852` | a legacy map named `cp852`: 20-7E as ASCII and 80-FF from the code page. The DOS pictures of 00-1F and 7F are not included | [Unicode vendor table](https://www.unicode.org/Public/MAPPINGS/VENDORS/MICSFT/PC/CP852.TXT) |

Neither lists the map `raw`, so neither fits a raw import by default: first make sure that the font really has these
codes.

## Adding one

Copy a file, give it another `id` and the same name with `.tvmap.json`, and edit it. Put it in this folder, or keep it
anywhere and open it with *Browse* or name its path on the command line. No code changes are needed.
