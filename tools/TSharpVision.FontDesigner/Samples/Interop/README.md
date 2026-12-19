# Interchange sample

A synthetic round trip through every interchange format, made from the repository's own sample font
(`../tsharpvision-sample.tvf`, original pixel art, MIT). Run from this folder:

    svfd --batch interop.export.batch.json
    svfd --batch interop.reimport.batch.json

The first writes `out/` (TTF, RAW and atlas with their metadata sidecars, a specimen, PSF2, BDF) and
`out/export-report.json`. The second reads each file back, requires RAW and atlas to be lossless (`strict`) and
identical to the source, compares the others, checks printable ASCII coverage, and writes `back/` and
`out/reimport-report.json`. Both are deterministic: two runs in different folders give the same bytes.
