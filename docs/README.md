# TSharpVision documentation

These pages cover framework behavior and application development. Member signatures and parameter contracts belong in the XML API documentation.

- [Getting started](getting-started.md), [drivers](drivers.md), [platform support](platform-support.md) and [troubleshooting](troubleshooting.md).
- [Configuration files](drivers.md#configuration-files) and [environment variables](environment-variables.md): driver selection, fonts and themes, input trace, SDL diagnostics and Unicode output options.
- Testing an application without a screen: [`NullDriver`](drivers.md#headless) with [UI automation](architecture/automation.md).
- Architecture: [views, focus and drawing](architecture/overview.md), [input and event routing](architecture/event-model.md), [lifecycle and ownership](architecture/lifecycle-and-ownership.md), [asynchronous work and the UI thread](architecture/async-ui.md), [UI automation: semantic snapshots and actions](architecture/automation.md), [streaming and Awaken](architecture/streaming-and-awaken.md), [group data transfer](architecture/data-transfer.md), and [Unicode text and screen cells](architecture/unicode-text.md).
- [Migrating from 1.5 to 2.0](migration-1.5-to-2.0.md), with a list of the [preview APIs](migration-1.5-to-2.0.md#preview-apis).
- [Turbo Vision compatibility](compatibility/turbo-vision-compatibility.md).
- [Dialogs and controls](dialogs-and-controls.md).
- Themes of the SDL GPU driver, new in 2.0: [styled GPU themes](styled-themes.md), [custom views in them](views/custom-surfaces.md), [theme deployment](theme-deployment.md) and the [Theme Designer](theme-designer.md).
- Bitmap fonts, new in 2.0: [TVF bitmap fonts](tvf-format.md) (the format and its .NET API; also as [base font](drivers.md#bitmap-tvf-base-fonts) of both SDL drivers), [font mapping profiles](font-mapping-profiles.md), the [Font Designer command line](font-designer-cli.md), [font interchange formats](font-interchange.md) (pixel TrueType, RAW, PNG atlas, PSF, BDF) and [glyph construction](font-glyph-construction.md) (transforms, composition, accents, box drawing, blocks, shades, recipes, repertoire completion), with a [Font Designer tutorial](font-designer-tutorial.md).
- [Files dragged to and from other applications](drag-and-drop.md) and [the icon of an application](application-icon.md).
- [Editors](editors/editor-architecture.md), [terminal widget and child sessions](terminal/terminal-widget.md), [outline views](views/outline.md), [combo boxes](views/combo-box.md), [progress bars](views/progress-bar.md), [group boxes](views/group-box.md), [paged byte and table views](views/paged-views.md), [palette modes](views/palette-modes.md), [physical palettes and display effects](views/display-presets.md), [the color dialog](views/color-dialog.md), [help collections and search](views/help-search.md), and [TVDemo desktop state](views/tvdemo-desktop-state.md).
- [Showing an image in a window](graphics/image-preview.md): pixel graphics under the SDL drivers, `PixelImage` from decoded RGBA, `GImage` fit, nearest/linear, fallback on text drivers.
- [Command-line tools](tools.md): installing `svrc`, `svhc`, `svres`, `svdlgdsn`, `svtd` and `svfd` as .NET tools; compiling, inspecting and designing resources and help.
- [Localization](localization.md): built-in framework translations (cs, de, en, es, fr, it, pl, sk), `[localization] language`, switching at run time with `TSharpVisionIntl.UseBuiltInLanguage`, precedence, overrides and adding a translation.
- [Contributing](contributing.md).
- [Diagnostics tools](diagnostics.md).
