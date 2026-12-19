# Built-in mapping profiles: basis and open entries

These files are data: code numbers, Unicode scalars and notes. There is no glyph, ROM or font data in this folder, and
none was used to write them. The format is [docs/font-mapping-profiles.md](../../../docs/font-mapping-profiles.md).

## Sources

| | Source | Used for |
|---|---|---|
| K | R. G. Bettencourt, [ATASCII to Unicode Mapping](https://www.kreativekorp.com/charset/map/atascii/) | standard set, alternatives, control pictures |
| W | [Wikipedia, ATASCII](https://en.wikipedia.org/wiki/ATASCII), whose tables cite ATARI8IG.TXT and ATARI8II.TXT of Unicode L2/19-025 | both sets |
| M | Atari, *65XE Owner's Manual*, [pp. 17 and 19](https://archive.org/details/Atari65XEOwnersManual/page/n24/mode/1up): the keyboard legends of both sets | international set |
| C | Atariki, [charts of both sets](https://atariki.krap.pl/index.php/ATASCII) | a cross-check of the positions |
| B | B. Wilkinson, [*Atari Character Codes*](https://www.atarimagazines.com/compute/issue70/113_1_INSIGHT_Atari.php), COMPUTE! 70, 1986 | screen codes against ATASCII |

Read on 2026-11-22. The two vendor text files inside L2/19-025 were not downloaded: their values are the ones W
tabulates, and for the standard set K, by the same author as those files, agrees.

## `atari8-standard`

Written in ATASCII, with the declared transform to screen-code order:

| ATASCII | Screen code, glyph of a raw import | Content |
|---|---|---|
| 00-1F | 40-5F | 27 graphics and 5 controls |
| 20-5F | 00-3F | space, punctuation, digits, capitals |
| 60-7F | 60-7F | lowercase, 3 graphics or punctuation, 3 controls |
| 80-FF | bit 7 | inverse video, and controls: no Unicode |

* **Complete for the 120 printable characters.** ATASCII has 91 of the 95 printable ASCII characters: it has no
  `` ` ``, `{`, `}` or `~`, so this profile does not map those four.
* **Six aliases, off by default.** K gives two characters for codes 02, 0D, 0E, 14, 16 and 7C, depending on the use.
  The profile maps the one W tabulates and offers the other.
* **Eight control pictures, off by default:** 1B-1F and 7D-7F. Those glyphs are what Escape followed by the code
  prints. The codes themselves are controls.
* The assignment says what a position means in the original set. A redrawn font can show something else there.

## `atari8-international`

It extends the standard profile and replaces its 29 graphics positions. The manual names keys; Control and a letter
give the letter's code minus 40, and Control with comma, period and semicolon give 00, 60 and 7B.

| ATASCII | Screen | Key | Unicode | Evidence |
|---|---|---|---|---|
| 00 | 40 | , | U+00E1 á | M, W, C |
| 01 | 41 | A | U+00F9 ù | M, W, C |
| 02 | 42 | B | U+00D1 Ñ | M, W, C |
| 03 | 43 | C | U+00C9 É | M, W, C |
| **04** | 44 | D | **unmapped** | M prints a capital Ç (U+00C7); W gives a small ç (U+00E7), and C looks small |
| 05 | 45 | E | U+00F4 ô | M, W, C |
| 06 | 46 | F | U+00F2 ò | M, W, C |
| 07 | 47 | G | U+00EC ì | M, W, C |
| 08 | 48 | H | U+00A3 £ | M, W, C |
| 09 | 49 | I | U+00EF ï | M, W, C |
| 0A | 4A | J | U+00FC ü | M, W, C |
| 0B | 4B | K | U+00E4 ä | M, W, C |
| 0C | 4C | L | U+00D6 Ö | M, W |
| 0D | 4D | M | U+00FA ú | M, W, C |
| 0E | 4E | N | U+00F3 ó | M, W, C |
| 0F | 4F | O | U+00F6 ö | M, W, C |
| 10 | 50 | P | U+00DC Ü | M, W |
| 11 | 51 | Q | U+00E2 â | M, W, C |
| 12 | 52 | R | U+00FB û | M, W, C |
| 13 | 53 | S | U+00EE î | M, W, C |
| 14 | 54 | T | U+00E9 é | M, W, C |
| 15 | 55 | U | U+00E8 è | M, W, C |
| 16 | 56 | V | U+00F1 ñ | M, W, C |
| 17 | 57 | W | U+00EA ê | M, W, C |
| 18 | 58 | X | U+00E5 å | M, W, C |
| 19 | 59 | Y | U+00E0 à | M, W, C |
| 1A | 5A | Z | U+00C5 Å | M, W |
| **60** | 60 | . | **unmapped** | M prints a sign that looks like `i`; W gives U+00A1 ¡. The print does not settle which |
| 7B | 7B | ; | U+00C4 Ä | M, W, C |

C is a small picture, so it only cross-checks where a shape is unambiguous: it is not cited for the case of Ö, Ü
and Å. A pixel shape was never the reason for an assignment.

* **Partial: 27 of 29.** To decide 04 or 60 for your font use Ctrl+U, or a profile of your own that extends this one
  (the format document has that example).
* This set has no Czech-specific letter (č, ď, ě, ň, ř, š, ť, ů, ž), and national variants of it, such as the Polish
  one, are other character sets. This profile is not for them.

## `printable-ascii` and `cp852`

Small interoperability examples for maps that are known to hold those codes. Neither lists `raw`, so neither fits a
raw import by default.

* ASCII: RFC 20. 20-7E, no controls.
* CP852: 20-7E as ASCII and 80-FF from the code page
  ([vendor table](https://www.unicode.org/Public/MAPPINGS/VENDORS/MICSFT/PC/CP852.TXT)). It was written with Python's
  `cp852` codec and a test compares every code with .NET's code page 852. The DOS pictures of 00-1F and 7F are not
  included.

## Adding one

Copy a file, give it another `id` and the same name with `.tvmap.json`, and edit it, or keep it anywhere and use
*Browse*. No code changes are needed.
