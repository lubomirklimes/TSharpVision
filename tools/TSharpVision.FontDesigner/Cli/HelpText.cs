namespace TSharpVision.FontDesigner.Cli;

/// <summary>The help of the command line: one general page and one page per command.</summary>
internal static class HelpText
{
    public const string General = """
        Usage: svfd [font.tvf]
               svfd --import <profile> <input> <output.tvf> [--shape WxHxCOUNT] [--baseline N]
               svfd --inspect <font.tvf> [--json] [--mappings]
               svfd --validate <font.tvf> [--require <repertoire.txt>] [--strict] [--json]
               svfd --coverage <font.tvf> <repertoire.txt> [--json]
               svfd --profile <profile> [--json]
               svfd --map <font.tvf> <profile> (<output.tvf> | --dry-run) [options]
               svfd --edit <font.tvf> <output.tvf> [--family T] [--baseline N] [options]
               svfd --merge <output.tvf> <first.tvf> <next.tvf>... [--conflicts fail|keep]
               svfd --compare <first.tvf> <second.tvf> [--json] [--fail-on-difference]
               svfd --batch <manifest.json> [--overwrite] [--json] [--timings]
               svfd --export <font.tvf> <format> <output> [options]
               svfd --import <format> <input> <output.tvf> [options]
               svfd --transform <font.tvf> <output.tvf> --op STEP... --glyphs SEL [options]
               svfd --compose <font.tvf> <output.tvf> --target CHAR --component SPEC... [options]
               svfd --generate <font.tvf> <output.tvf> --kind box|blocks|shades|symbols|accents [options]
               svfd --recipes <font.tvf> <recipes.json> <output.tvf> [--reference NAME=FONT]...
               svfd --complete <font.tvf> <repertoire.txt> (<output.tvf> | --plan) [options]
               svfd --similar <font.tvf> <glyph> [--in other.tvf] [--shift N] [--top N]
               svfd --help [command]
               svfd --version

        Profiles: rows, outline
          --shape     measures (outline ignores COUNT)
          --baseline  rows above the baseline
        An import never overwrites a file.
        Interchange formats, read and written with conversion reports (see --help import, --help export):
          import: pixel-ttf, raw, atlas, psf, bdf    export: ttf, raw, atlas, specimen, psf1, psf2, bdf

        Without a command the editor opens. Every command is noninteractive and never opens a window.
        --json writes one JSON report to standard output; --report FILE writes it to a file. Messages go to
        standard error. Exit codes: 0 done, 1 an input or operation failed, 2 malformed command or manifest,
        3 valid inputs that do not satisfy the request (missing characters, conflicts, differences).
        An output that exists is replaced only with --overwrite. --help <command> describes a command.
        """;

    private const string Common = """

        Common options:
          --json         the report as JSON on standard output, and nothing else there
          --report FILE  the report as JSON in a file (with --overwrite where it exists)
        """;

    public static string? For(string command) => command.TrimStart('-') switch
    {
        "import" => """
            --import <profile> <input> <output.tvf> [--shape WxHxCOUNT] [--baseline N]

            Converts a bitmap or outline font file to TVF with an import profile. The profiles are rows, for
            raw glyph rows, and outline, for TrueType and OpenType. No raw import creates Unicode entries: apply a
            mapping profile with --map afterwards. An import never overwrites a file.

            Example:
              svfd --import rows glyphs.bin glyphs.tvf --shape 8x8x96 --baseline 7

            --import <format> <input> <output.tvf> [options]

            Interchange formats. Each import reports what it preserved, normalized, defaulted or could not keep;
            --strict refuses (exit 3) when anything would be lost, unsupported or unresolved. An existing output is
            replaced only with --overwrite.

              pixel-ttf   a TrueType font whose outlines are whole pixels on one grid (as --export ttf writes):
                          cell, baseline, bitmaps, glyph IDs (from gidN names) and every Unicode entry, exactly.
                          Curves, off-grid points or several advances are refused: use the outline profile.
              raw         glyph rows without a header. With --metadata FILE (the sidecar of --export raw) every
                          measure, ID, mapping and map comes from the sidecar and the data is checked against it.
                          Without it: --cell WxH --baseline N, and --count N (required for --layout scanline),
                          --layout rows|scanline, --bit-order msb|lsb, --pad byte|word, --offset BYTES.
              atlas       a PNG grid of glyph cells. With --metadata FILE everything comes from the sidecar.
                          Without it: --cell WxH --baseline N, --count N, --columns N, --origin X,Y,
                          --spacing N, --scale N, --ink auto|dark|light|alpha. Images with more than two colors,
                          or partial alpha, are refused unless --threshold 1-255 says where ink starts.
              psf         PSF1 or PSF2 (the header tells which), with the Unicode table. Sequences are reported,
                          never mapped. --baseline N, since PSF has none (default: the height less an eighth).
              bdf         a fixed-cell BDF 2.1: every glyph the same advance; proportional fonts are refused.

            Example:
              svfd --import atlas glyphs.png glyphs.tvf --metadata glyphs.png.json --json
            """ + Common,
        "inspect" => """
            --inspect <font.tvf> [--json] [--mappings] [--report FILE]

            Prints the family, the cell, the counts and the legacy maps. With --json the report also has the
            metadata and mapping statistics (aliases, unmapped and unreachable glyphs); --mappings adds every Unicode
            entry, every alias group and every legacy map entry.

            Example:
              svfd --inspect font.tvf --json --mappings
            """ + Common,
        "validate" => """
            --validate <font.tvf> [--require <repertoire.txt>] [--strict] [--json] [--report FILE]

            Reads the file with the strict TVF reader (signature, version, CRC, cell, glyph data, references, map
            integrity, limits) and reports warnings that do not make it invalid: no Unicode entries, unreachable
            glyphs, non-space characters on blank glyphs, mapped controls or noncharacters.

            Exit 0: valid, perhaps with warnings. Exit 1: invalid, unreadable, not a TVF, or an unsupported version;
            the report's error code says which. Exit 3: --require found characters missing, or --strict found warnings.

            Example:
              svfd --validate font.tvf --require required.txt --json
            """ + Common,
        "coverage" => """
            --coverage <font.tvf> <repertoire.txt> [--json] [--report FILE]

            Checks a font against a repertoire file. Each required scalar is covered (mapped to a glyph with ink,
            or to a blank glyph where blank is expected), missing, blank-glyph (mapped to a glyph without ink),
            unexpected-ink (white space or a blank: entry with ink) or replacement (mapped to the glyph of U+FFFD).
            Coverage is structural: it does not judge how a glyph looks. Exit 3 when anything is not covered.

            Repertoire file (UTF-8, '#' starts a comment):
              U+0041            one scalar
              U+0041-U+005A     a range (also U+0041..U+005A)
              chars: ABC        every character after the colon; white space ignored, no comments
              blank: U+0020     required, and expected without ink (white space always is)
            """ + Common,
        "profile" => """
            --profile <profile> [--json] [--report FILE]

            Loads a mapping profile strictly and summarizes it: slots, mapped, aliases, unresolved, control,
            inverse and reserved positions, and scalars that several codes claim. A profile is a .tvmap.json file
            (any path with a separator or a .json ending) or the ID of a built-in profile.
            """ + Common,
        "map" => """
            --map <font.tvf> <profile> (<output.tvf> | --dry-run) [options]

            Applies a mapping profile as the Shift+F8 wizard does, with its choices made by options. Only the
            Unicode map changes: glyph IDs, bitmaps, legacy maps and metadata stay.

              --source glyphs|map:NAME    where positions are looked up (default: what the profile declares)
              --conflicts fail|keep|replace
                                          a key that shows another glyph: stop (default), keep it, or repoint it.
                                          Several glyphs claiming one key always stop unless keep.
              --aliases                   also the profile's optional aliases
              --control-pictures          also the optional pictures of control codes
              --suspects                  also glyphs whose ink the profile does not expect
              --allow-mismatch            go on when the cell, glyph count or map is not what the profile expects
              --dry-run                   report what would happen and write nothing
              --details                   list positions the profile does not describe
              --overwrite                 replace an existing output

            Exit 3 when a conflict or mismatch stops it; nothing is written then.

            Example:
              svfd --map raw.tvf my-layout.tvmap.json mapped.tvf --source map:raw --aliases
            """ + Common,
        "edit" => """
            --edit <font.tvf> <output.tvf> [options]

            Changes metadata and structure with the editor's own operations, in this order:
              --family T, --description T, --source T, --attribution T
                                          descriptive metadata (one line each; a batch manifest allows line breaks)
              --baseline N                rows above the baseline; in the same cell no pixel moves
              --cell WxH                  a new cell; glyphs are padded on the baseline, never cropped or scaled
              --remove-map NAME           remove a legacy map (repeatable)
              --add-map NAME[:inverse]    add an empty legacy map (repeatable)
              --inverse NAME:on|off       codes 80-FF of a map derived by inversion (repeatable)
              --overwrite                 replace an existing output

            TVF v1 stores family, description, source and attribution; it has no author or version field.

            Example:
              svfd --edit in.tvf out.tvf --family "My Font" --attribution "Drawn by me"
            """ + Common,
        "merge" => """
            --merge <output.tvf> <first.tvf> <next.tvf>... [--conflicts fail|keep] [--allow-padding] [--overwrite]

            Merges fonts into the first, one after the other, as Compare / Merge's Copy Missing by Unicode does,
            then carries their legacy maps. The first font's glyphs, IDs and entries never change. A missing
            character is added; one whose other names already show an identical glyph becomes an alias of it. New
            glyphs get the IDs after the last. The report lists where every source glyph went.

            Conflicts: a character or a legacy code that both fonts have with other bitmaps, an ambiguous alias, a
            map whose codes 80-FF are derived differently. --conflicts fail (default) stops with exit 3 and writes
            nothing; keep leaves the earlier font's entry and reports the conflict.
            Fonts of another cell or baseline are refused unless --allow-padding pads them on the baseline; ink is
            never cropped or scaled.

            Example:
              svfd --merge merged.tvf base.tvf extra.tvf --conflicts keep --json
            """ + Common,
        "compare" => """
            --compare <first.tvf> <second.tvf> [--json] [--details] [--fail-on-difference] [--report FILE]

            Compares cell and baseline, metadata, counts, the Unicode map by scalar, each legacy map by code within
            the same-named map, and, separately and without character meaning, the glyphs by ID. A key is same,
            same-bitmap-other-id (only the numbering differs), changed, added (only second) or removed (only first).
            Bitmaps are never matched by appearance across keys. Another cell is compared after the merge's
            lossless alignment. --details also lists the keys that are the same. Exit 3 with --fail-on-difference
            when the fonts are not identical.
            """ + Common,
        "batch" => """
            --batch <manifest.json> [--overwrite] [--json] [--report FILE] [--timings]

            Runs a versioned JSON manifest of ordered steps (open, import, map, edit, merge, validate, coverage,
            compare, save, export, and the glyph construction steps transform, compose, generate, recipes,
            complete and similar) on named documents in memory, fail-fast. Relative paths are relative to the manifest.
            Nothing is written until every step has succeeded; then every output is checked and written whole. An
            existing output is replaced only with --overwrite or "overwrite": true. --timings writes step times to
            standard error; reports never hold times. See docs/font-designer-cli.md for the format.
            """ + Common,
        "export" => """
            --export <font.tvf> <format> <output> [options]

            Writes a font in another format and reports what that format keeps. The font is not changed. Formats:

              ttf        a pixel-preserving TrueType font: one square contour set per glyph from the bitmap, on a
                         grid of --units-per-pixel units (default 128; units per em = height x units). Advance
                         = width, ascent = baseline, descent = height - baseline. Glyph 0 is .notdef
                         (--notdef box|blank); every TVF glyph follows, named gidN; unmapped glyphs are kept
                         unless --drop-unmapped. Names: --family, --style, --version "Version 1.000",
                         --postscript-name, --unique-id. Deterministic, with fixed timestamps.
              raw        glyph rows without a header: --layout rows|scanline, --bit-order msb|lsb, --pad byte|word.
              atlas      a PNG grid for machines: --columns N, --scale N, --spacing N, --margin N, --ink RRGGBB,
                         --paper RRGGBB|transparent.
              specimen   a labeled PNG for people: --columns N, --scale N. Not meant to be imported.
              psf1       PSF1 (256 or 512 glyphs of width 8; --fill-count pads with blank glyphs).
              psf2       PSF2. Both write the Unicode table unless --no-unicode-table.
              bdf        BDF 2.1, fixed cell: --bbox tight|cell.

            RAW, atlas and specimen choose glyphs and order with --order glyphs|map:NAME|unicode or
            --repertoire FILE (its scalars, in order); --missing fail|blank says what an empty slot does.
            --metadata FILE (RAW and atlas) writes the sidecar that makes the way back lossless.
            --strict refuses (exit 3) when anything would be lost or unsupported. --overwrite replaces existing
            outputs; the output and the sidecar are written together or not at all.

            Example:
              svfd --export font.tvf ttf font.ttf --family "My Pixels"
              svfd --export font.tvf atlas font.png --metadata font.png.json --scale 2
            """ + Common,
        "transform" => """
            --transform <font.tvf> (<output.tvf> | --dry-run) --op STEP [--op STEP]... --glyphs SEL [options]

            Applies geometric and morphological steps, in order, to each selected glyph in its own cell. Glyph IDs
            and every mapping stay; the cell does not change, except with --cell-pad. All or nothing: when a step
            would push ink out of a glyph's cell, nothing is written (exit 3) unless --overflow clip, and then the
            lost pixels are counted in the report.

              --glyphs SEL      all, #ID, #ID-#ID, U+XXXX, U+XXXX-U+YYYY, a character, chars:TEXT (last), comma-separated
              --overflow reject|clip
              --cell-pad L,T,R,B
                                pixels added (negative: removed) at each edge of the cell of every glyph, before any
                                --op; the baseline moves with the top. The only way to change the cell here.
              --provenance FILE the provenance sidecar (.json) of the output, with how each glyph was made
              --dry-run         report what would happen and write nothing

            Steps (STEP is NAME or NAME:ARGS):
            """ + Steps + """

            Example:
              svfd --transform in.tvf out.tvf --glyphs chars:<> --op flip-h --op translate:0,-1
            """ + Common,
        "compose" => """
            --compose <font.tvf> (<output.tvf> | --dry-run) --target CHAR --component SPEC [--component SPEC]... [options]

            Builds one glyph from components, in order, and maps it to --target. A component is
              SOURCE[;font=NAME][;dx=N][;dy=N][;mode=or|and|xor|subtract|replace][;t=STEP]...
            where SOURCE is a character, U+XXXX or #ID of the document (or of --reference NAME=FONT.tvf with font=),
            or art=ROW/ROW with # for ink and . for paper, placed at dx,dy. A component from a font of another cell is
            placed centered on the baseline first. t= applies a transform step to the component in its own cell.
            Modes: or (union), and (intersection), xor, subtract (its ink becomes paper), replace (its whole cell
            rectangle replaces what was there). Sources are read, never changed.

              --on-existing fail|skip|replace   when --target is mapped already (default fail)
              --alternative     add the glyph unmapped, as an alternative; never replaces
              --overflow reject|clip, --reference NAME=FONT.tvf (repeatable), --provenance FILE, --dry-run

            Exit 3 on clipping under reject, a mapping conflict, or a component of incompatible geometry; exit 1
            when a source is missing.

            Example:
              svfd --compose in.tvf out.tvf --target U+00F8 --component o --component "art=..#/.#./#..;dx=2;dy=3"
            """ + Common,
        "generate" => """
            --generate <font.tvf> (<output.tvf> | --dry-run) --kind KIND [--chars SEL] [options]

            Draws characters from parameters for the font's cell. Characters the font maps already are kept
            (--on-existing skip|fail|replace). With --chars only those are drawn and one the cell cannot draw is an
            error; without, the whole family is drawn and what the cell cannot draw is reported, not drawn badly.

              box       U+2500-254B and the CP437 doubles U+2550-256C, half lines U+2574-257F, from each glyph's
                        arms (left, right, up, down; none, light, heavy, double). Lines run where the font's own
                        ─ │ ═ ║ ━ ┃ run (or --geometry-from FONT's), else centered: --line ROW,COL of the light
                        lines, --thickness ROWS,COLS, --gap N between double lines, --heavy N times light. Every
                        glyph and every frame of corners, junctions and crossings is checked at its seams.
              blocks    U+2580-2590, 2594-259F: halves, eighths and quadrants as exact integer masks. A fraction
                        that does not divide the cell rounds (n*k/8, up when the remainder exceeds 4) and is reported.
              shades    ░ ▒ ▓ by a tile repeated from a phase: --tile ART (one shade, with --chars), --phase X,Y.
                        A tile that does not divide the cell is refused unless --allow-seam.
              symbols   ← ↑ → ↓ ↔ ↕ ■ □ ▪ ▫ ▬ ▭ ▲ ► ▼ ◄ on the light line's axis: --margin N, --stroke N, --head N.
              accents   accented letters from base letters and marks (--chars czech-slovak, or chars:TEXT). Marks
                        come from the font's own accented letters or spacing accents, a --mark-font reference, or
                        built-in templates. --room reject|shift|elide: what may happen to the letter to make room
                        (default shift: move down into free rows; elide may remove repeated rows and needs
                        --accept-unsafe). A letter that cannot be made is refused with alternatives and nothing is
                        written (exit 3), unless --skip-refused. Carons of d, t, l, L go beside the letter.

            Example:
              svfd --generate in.tvf out.tvf --kind box --json
              svfd --generate in.tvf out.tvf --kind accents --chars czech-slovak --skip-refused
            """ + Common,
        "recipes" => """
            --recipes <font.tvf> <recipes.json> (<output.tvf> | --dry-run) [--reference NAME=FONT.tvf]... [options]

            Runs a recipe file ("format": "tsharpvision-glyph-recipes", "version": 1): declarative steps, each
            making one target character by copy/transform, compose, accent, generate, bitmap or alias. A recipe
            that reads a character another recipe makes runs after it; a cycle is refused before anything runs.
            Nothing in a recipe is executed as code. See docs/font-glyph-construction.md for the format.

              --only ID         run only this recipe (repeatable)
              --keep-going      write what could be made, report refused and blocked recipes (exit 3)
              --provenance FILE, --dry-run, --overwrite
            """ + Common,
        "complete" => """
            --complete <font.tvf> <repertoire.txt> (<output.tvf> | --plan | --dry-run) [options]

            Classifies every required character: present, recipe, reference, alias, blank, accent, generator,
            manual, unsupported or conflicting (mapped to a glyph the repertoire does not expect; left alone).
            --plan only reports. Otherwise the safe proposals (or --select SEL) are applied in one operation:
            reference copies, blanks, generators, recipes, accents, aliases. Existing glyphs and mappings never
            change, and nothing is mapped to a blank or unrelated glyph. The result is structural; the glyphs still
            need a visual review.

              --reference NAME=FONT.tvf (repeatable, in order of preference), --recipes FILE,
              --alias CHAR=CHAR (repeatable), --select SEL, --accept-unsafe, --room reject|shift|elide,
              --no-references, --no-accents, --no-generators, --require-complete (exit 3 when still incomplete)
            """ + Common,
        "similar" => """
            --similar <font.tvf> <glyph> [--in other.tvf] [--shift N] [--top N] [--json] [--report FILE]

            Lists the glyphs most like one glyph, by differing pixels (Hamming), shared ink (IoU), ink box and the
            best translation within --shift N pixels (0-4, default 1). Deterministic and bounded. A suggestion only:
            no mapping is ever assigned from it.
            """ + Common,
        "help" => General,
        _ => null,
    };
    /// <summary>The transform steps, one per line, for the help pages.</summary>
    private static string Steps => "\n" + string.Join("\n",
        Glyphs.GlyphTransform.Catalog.Select(c => $"  {c.Syntax,-42} {c.Meaning}")) + "\n\n";
}
