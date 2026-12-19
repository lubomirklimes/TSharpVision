using TSharpVision.Constants;

namespace TSharpVision;

/// <summary>Flags choosing file-dialog buttons, initial directory loading, and encoding controls.</summary>
public static class FileDialogOptions
{
    /// <summary>Includes an OK acceptance button.</summary>
    public const ushort fdOKButton      = 0x0001;
    /// <summary>Includes an Open action button.</summary>
    public const ushort fdOpenButton    = 0x0002;
    /// <summary>Includes a Replace action button.</summary>
    public const ushort fdReplaceButton = 0x0004;
    /// <summary>Includes a Clear action button.</summary>
    public const ushort fdClearButton   = 0x0008;
    /// <summary>Includes a Help action button.</summary>
    public const ushort fdHelpButton    = 0x0010;
    /// <summary>Includes a Select action button.</summary>
    public const ushort fdSelectButton  = 0x0020;
    /// <summary>Labels the dismissal button Done instead of Cancel.</summary>
    public const ushort fdDoneButton    = 0x0040;
    /// <summary>Includes an Add action button.</summary>
    public const ushort fdAddButton     = 0x0080;
    /// <summary>Defers initial directory enumeration.</summary>
    public const ushort fdNoLoadDir     = 0x0100;
    /// <summary>Includes a choice of editor text encodings.</summary>
    public const ushort fdEncodingSelector = 0x0200;
}

/// <summary>File chooser with wildcard filtering, input history, file metadata, and optional text-encoding selection.</summary>
public class TFileDialog : TDialog, IFileDialogContext
{
    /// <summary>Type identifier used to register and restore this object in a stream.</summary>
    public new static readonly string Name = "TFileDialog";

    /// <summary>Current filename wildcard used to filter directory entries.</summary>
    public string? wildCard;
    /// <summary>Owned filename input control.</summary>
    public TFileInputLine? fileName;
    /// <summary>Owned list of matching files and navigable directories.</summary>
    public TFileList? fileList;
    /// <summary>Optional owned encoding-choice control; null when omitted by dialog options.</summary>
    public TRadioButtons?  encodingSelector;
    /// <summary>Current directory used to resolve relative input paths.</summary>
    public string? directory;

    /// <summary>Most recent directory or filename error message; empty when none is recorded.</summary>
    public string LastError = string.Empty;

    /// <summary>Current directory path, returning an empty string when the backing field is null.</summary>
    public string Directory => directory ?? string.Empty;
    /// <summary>Current wildcard filter, returning an empty string when the backing field is null.</summary>
    public string WildCard  => wildCard  ?? string.Empty;
    /// <summary>Encoding selected by the optional control, or the first built-in choice when absent or invalid.</summary>
    public EditorTextEncoding SelectedEncoding =>
        EncodingAt(encodingSelector == null ? 0 : (int)encodingSelector.value);

    private static EditorTextEncoding EncodingAt(int index)
    {
        if (index < 0 || index >= EditorEncodingChoices.BuiltIn.Count)
            index = 0;
        return EditorEncodingChoices.BuiltIn[index].Encoding;
    }

    /// <summary>Creates a centered file chooser with an initial wildcard, title, input label, option flags, and history ID.</summary>
    public TFileDialog(string aWildCard,
                       string aTitle,
                       string inputName,
                       ushort aOptions,
                       byte   histId)
        : base(DialogBounds(aOptions), aTitle)
    {
        int infoTop = InfoPaneTop(aOptions);
        _minHeight = infoTop + InfoPaneHeight + 1;
        options |= Views.ofCentered;
        growMode = Views.gfGrowAll;
        flags    = (byte)(flags | Views.wfGrow | Views.wfZoom);
        wildCard = aWildCard ?? "*";

        fileName = new TFileInputLine(
            new TRect(3, 2, 31, 3),
            FileDialogConstants.MaxPathLen);
        fileName.SetData(wildCard);
        fileName.growMode = Views.gfGrowHiX;
        Insert(fileName);

        Insert(new TLabel(new TRect(2, 1, 17, 2), inputName ?? string.Empty, fileName));
        var his = new THistory(new TRect(31, 2, 34, 3), fileName, histId);
        his.growMode = (byte)(Views.gfGrowLoX | Views.gfGrowHiX);
        Insert(his);

        // .NET always supports long file names; we mirror upstream's
        // longNames=1 layout (vertical scroll bar at column 34).
        var sb = new TScrollBar(new TRect(34, 5, 35, infoTop));
        Insert(sb);
        fileList = new TFileList(new TRect(3, 5, 34, infoTop), sb);
        fileList.growMode = (byte)(Views.gfGrowHiX | Views.gfGrowHiY);
        Insert(fileList);
        Insert(new TLabel(new TRect(2, 4, 17, 5), TSharpVisionIntl.Get("File_Label_Files", "~F~iles"), fileList));

        ushort opt = ButtonConstants.bfDefault;
        TRect r = new TRect(35, 2, 46, 4);

        TButton bt;
        // local helper as anonymous lambda — cannot use #define here.
        void AddButton(ushort flag, string name, ushort command)
        {
            if ((aOptions & flag) == 0) return;
            bt = new TButton(r, name, command, (ushort)opt);
            bt.growMode = (byte)(Views.gfGrowLoX | Views.gfGrowHiX);
            Insert(bt);
            opt = ButtonConstants.bfNormal;
            r = new TRect(r.a.x, r.a.y + 2, r.b.x, r.b.y + 2);
        }

        AddButton(FileDialogOptions.fdOpenButton,    TSharpVisionIntl.Get("File_Btn_Open",    "~O~pen"),    Views.cmFileOpen);
        AddButton(FileDialogOptions.fdOKButton,      TSharpVisionIntl.Get("Btn_OK",           "~O~K"),      Views.cmFileOpen);
        AddButton(FileDialogOptions.fdAddButton,     TSharpVisionIntl.Get("File_Btn_Add",     "~A~dd"),     Views.cmFileOpen);
        AddButton(FileDialogOptions.fdSelectButton,  TSharpVisionIntl.Get("File_Btn_Select",  "~S~elect"),  Views.cmFileSelect);
        AddButton(FileDialogOptions.fdReplaceButton, TSharpVisionIntl.Get("File_Btn_Replace", "~R~eplace"), Views.cmFileReplace);
        AddButton(FileDialogOptions.fdClearButton,   TSharpVisionIntl.Get("File_Btn_Clear",   "C~l~ear"),   Views.cmFileClear);

        bt = new TButton(r,
            (aOptions & FileDialogOptions.fdDoneButton) != 0
                ? TSharpVisionIntl.Get("Btn_Done", "Done")
                : TSharpVisionIntl.Get("Btn_Cancel", "~C~ancel"),
            Views.cmCancel, ButtonConstants.bfNormal);
        bt.growMode = (byte)(Views.gfGrowLoX | Views.gfGrowHiX);
        Insert(bt);
        r = new TRect(r.a.x, r.a.y + 2, r.b.x, r.b.y + 2);

        if ((aOptions & FileDialogOptions.fdHelpButton) != 0)
        {
            bt = new TButton(r, TSharpVisionIntl.Get("Btn_Help", "~H~elp"), Views.cmHelp, ButtonConstants.bfNormal);
            bt.growMode = (byte)(Views.gfGrowLoX | Views.gfGrowHiX);
            Insert(bt);
            r = new TRect(r.a.x, r.a.y + 2, r.b.x, r.b.y + 2);
        }

        if ((aOptions & FileDialogOptions.fdEncodingSelector) != 0)
        {
            // The choices start on the row after the last button (row 6 for the usual two buttons), so an optional
            // Help or action button never sits under them. They start one blank column right of the list's
            // scroll bar and reach the frame.
            int labelY = EncodingLabelRow(aOptions);
            encodingSelector = new TRadioButtons(
                new TRect(EncodingLeft, labelY + 1, size.x - 1, labelY + 1 + EditorEncodingChoices.BuiltIn.Count),
                EncodingChoiceItems());
            encodingSelector.growMode = (byte)(Views.gfGrowLoX | Views.gfGrowHiX);
            encodingSelector.SetData((ushort)0);
            Insert(new TLabel(
                new TRect(EncodingLeft, labelY, EncodingLeft + 14, labelY + 1),
                TSharpVisionIntl.Get("File_Label_Encoding", "~E~ncoding"),
                encodingSelector) { growMode = (byte)(Views.gfGrowLoX | Views.gfGrowHiX) });
            Insert(encodingSelector);
        }

        // The info pane spans the inner width; gfGrowHiX keeps it there when the dialog is resized.
        var fip = new TFileInfoPane(new TRect(1, infoTop, size.x - 1, infoTop + InfoPaneHeight));
        fip.growMode = (byte)(Views.gfGrowHiX | Views.gfGrowHiY | Views.gfGrowLoY);
        Insert(fip);

        SelectNext(false);
        if ((aOptions & FileDialogOptions.fdNoLoadDir) == 0)
            ReadDirectory();
        else
        {
            SetUpCurDir();
            MoveToWildCardDirectory();
        }

        _dialogOptions = aOptions;
        // A wildcard with a directory part is an explicit start location.
        _explicitStart = aWildCard != null && (aWildCard.IndexOf('/') >= 0 || aWildCard.IndexOf('\\') >= 0);
        _constructedDirectory = directory;
        _sessionDirectoryPending = true;
    }

    // ── Session directory ───────────────────────────────────────
    // An Open dialog that ends with an accepted file name records that file's directory on its TProgram. A later file
    // dialog of the same program starts there, unless its caller chose a start location: a wildcard or SetData value
    // with a directory part, or a directory assigned before the dialog is shown. In memory only, per program.

    private ushort _dialogOptions;
    private bool _explicitStart;
    private string? _constructedDirectory;
    private bool _sessionDirectoryPending;

    private TProgram? OwningProgram()
    {
        for (TGroup? g = owner; g != null; g = g.owner)
            if (g is TProgram program) return program;
        return null;
    }

    // Runs once, when the dialog is first shown inside a program and before it draws.
    private void ApplySessionDirectory()
    {
        _sessionDirectoryPending = false;
        if (_explicitStart || !string.Equals(directory, _constructedDirectory, StringComparison.Ordinal))
            return;
        string? remembered = OwningProgram()?.FileDialogSessionDirectory;
        if (string.IsNullOrEmpty(remembered)) return;
        try
        {
            // A directory that was deleted or became unreachable since leaves the original start in place.
            if (!System.IO.Directory.Exists(remembered)) return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return;
        }
        directory = remembered;
        if ((_dialogOptions & FileDialogOptions.fdNoLoadDir) == 0)
        {
            fileList?.ReadDirectory(remembered, wildCard ?? string.Empty);
            LastError = fileList?.LastError ?? string.Empty;
        }
    }

    private void RememberAcceptedDirectory()
    {
        var program = OwningProgram();
        if (program == null) return;
        GetFileName(out string accepted);
        string? dir;
        try
        {
            dir = System.IO.Path.GetDirectoryName(accepted);
            if (string.IsNullOrEmpty(dir) || !System.IO.Directory.Exists(dir)) return;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException
                                       or NotSupportedException or System.Security.SecurityException)
        {
            return;
        }
        if (dir[dir.Length - 1] != System.IO.Path.DirectorySeparatorChar && dir[dir.Length - 1] != '/')
            dir += System.IO.Path.DirectorySeparatorChar;
        program.FileDialogSessionDirectory = dir;
    }

    /// <inheritdoc />
    /// <remarks>
    /// The first time the dialog is shown inside a <see cref="TProgram"/>, it starts in the directory of the file last
    /// accepted by an Open dialog of that program in this run, unless the caller supplied a start location.
    /// </remarks>
    public override void SetState(ushort aState, bool enable)
    {
        if (_sessionDirectoryPending && enable && (aState & Views.sfVisible) != 0 && owner != null)
            ApplySessionDirectory();
        base.SetState(aState, enable);
    }

    /// <inheritdoc />
    /// <remarks>
    /// When a dialog with the Open button ends with an accepted file name (<c>cmFileOpen</c> or <c>cmOK</c>, after
    /// <see cref="Valid"/>), the file's directory is remembered for the owning program's later file dialogs. That is
    /// acceptance by the dialog: whether the caller then reads the file is not known here. Cancel, Escape, rejected
    /// names, Save-style dialogs and browsing change nothing.
    /// </remarks>
    public override ushort Execute()
    {
        ushort result = base.Execute();
        if ((result == Views.cmFileOpen || result == Views.cmOK)
            && (_dialogOptions & FileDialogOptions.fdOpenButton) != 0)
            RememberAcceptedDirectory();
        return result;
    }

    private const int InfoPaneHeight = 3;

    // The list's scroll bar is column 34; column 35 stays empty between it and the encoding choices.
    private const int EncodingLeft = 36;

    // Number of stacked 2-row buttons: the optional action buttons, Cancel/Done, and Help.
    private static int ButtonCount(ushort options)
    {
        int count = 1;
        foreach (ushort flag in new[] { FileDialogOptions.fdOpenButton, FileDialogOptions.fdOKButton,
                     FileDialogOptions.fdAddButton, FileDialogOptions.fdSelectButton, FileDialogOptions.fdReplaceButton,
                     FileDialogOptions.fdClearButton, FileDialogOptions.fdHelpButton })
            if ((options & flag) != 0) count++;
        return count;
    }

    // First row below the button stack, which starts at row 2.
    private static int EncodingLabelRow(ushort options) => 2 + 2 * ButtonCount(options);

    // The file list ends and the info pane starts at row 16, or below the encoding choices when they reach further.
    private static int InfoPaneTop(ushort options)
        => (options & FileDialogOptions.fdEncodingSelector) == 0
            ? 16
            : Math.Max(16, EncodingLabelRow(options) + 1 + EditorEncodingChoices.BuiltIn.Count);

    private static TRect DialogBounds(ushort options)
    {
        int height = InfoPaneTop(options) + InfoPaneHeight + 1;
        return (options & FileDialogOptions.fdEncodingSelector) != 0
            ? new TRect(8, 1, 73, 1 + height)
            : new TRect(15, 1, 64, 1 + height);
    }

    // Minimum height: the constructed height (20 unless the encoding choices need more rows).
    private int _minHeight = 20;

    private static TSItem EncodingChoiceItems()
    {
        TSItem? head = null;
        TSItem? tail = null;
        foreach (var choice in EditorEncodingChoices.BuiltIn)
        {
            var item = new TSItem(choice.Label, null);
            if (head == null)
            {
                head = item;
                tail = item;
            }
            else
            {
                if (tail == null)
                    throw new InvalidOperationException("The encoding choice chain is incomplete.");
                tail.Next = item;
                tail = item;
            }
        }
        return head ?? throw new InvalidOperationException("No editor encoding choices are configured.");
    }

    /// <inheritdoc />
    public override void SizeLimits(ref TPoint min, ref TPoint max)
    {
        base.SizeLimits(ref min, ref max);
        min.x = encodingSelector == null ? 64 - 15 : 73 - 8;
        min.y = _minHeight;
    }

    /// <inheritdoc />
    public override void ShutDown()
    {
        fileName = null;
        fileList = null;
        encodingSelector = null;
        base.ShutDown();
    }

    /// <summary>Resolves trimmed input against the dialog directory and expands it to a full path when possible.</summary>
    public virtual void GetFileName(out string s)
    {
        string buf = (fileName?.Data ?? string.Empty).Trim();
        if (!System.IO.Path.IsPathRooted(buf))
        {
            try { buf = System.IO.Path.Combine(directory ?? string.Empty, buf); }
            catch { s = buf; return; }
        }
        try { buf = System.IO.Path.GetFullPath(buf); }
        catch { /* leave buf as-is — Valid() will surface the error */ }
        s = buf;
    }

    /// <inheritdoc />
    /// <remarks>While the dialog is modal, its Help button and F1 open the program's help for the dialog's help context
    /// as a modal window above it; closing help returns to the dialog unchanged.</remarks>
    public override void HandleEvent(ref TEvent @event)
    {
        base.HandleEvent(ref @event);
        ModalDialogHelp.Handle(this, ref @event);
        if (@event.What == Events.evCommand)
        {
            switch (@event.message.command)
            {
                case Views.cmFileOpen:
                case Views.cmFileReplace:
                case Views.cmFileClear:
                case Views.cmFileSelect:
                    EndModal(@event.message.command);
                    ClearEvent(ref @event);
                    break;
            }
        }
        else if (@event.What == Events.evBroadcast
                 && @event.message.command == Views.cmFileDoubleClicked)
        {
            @event.What = Events.evCommand;
            @event.message.command = Views.cmOK;
            PutEvent(ref @event);
            ClearEvent(ref @event);
        }
    }

    /// <summary>Reloads matching file entries, records any enumeration error, and refreshes the current-directory field.</summary>
    public virtual void ReadDirectory()
    {
        if (AtStart != null)
        {
            // The same directory again, wherever the working directory is by now.
            fileList?.ReadDirectory(directory + wildCard);
            LastError = fileList?.LastError ?? string.Empty;
            return;
        }
        fileList?.ReadDirectory(wildCard ?? string.Empty);
        LastError = fileList?.LastError ?? string.Empty;
        SetUpCurDir();
        MoveToWildCardDirectory();
    }

    // The start as the caller gave it, and what it was split into; a stream gets the former while the dialog is still there.
    private (string Given, string Directory, string WildCard)? _start;
    private string? AtStart => _start is { } start && directory == start.Directory && wildCard == start.WildCard ? start.Given : null;

    // The list shows the directory of a wildcard that names one, so the names in it belong there and not in the working directory.
    private void MoveToWildCardDirectory()
    {
        _start = null;
        string given = wildCard ?? string.Empty;
        int slash = given.LastIndexOfAny(['/', '\\']);
        if (slash < 0) return;
        string place, name = slash + 1 < given.Length ? given[(slash + 1)..] : "*";
        try { place = System.IO.Path.GetFullPath(given[..(slash + 1)]); }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException or System.Security.SecurityException) { return; }
        if (!System.IO.Directory.Exists(place)) return;   // the list says so
        directory = place;
        wildCard = name;
        if (fileName?.Data == given) fileName.Data = place + name;
        _start = (given, place, name);
    }

    /// <summary>Stores the process working directory with a trailing separator.</summary>
    public virtual void SetUpCurDir()
    {
        string cur = System.IO.Directory.GetCurrentDirectory();
        if (cur.Length > 0
            && cur[cur.Length - 1] != System.IO.Path.DirectorySeparatorChar
            && cur[cur.Length - 1] != '/')
            cur += System.IO.Path.DirectorySeparatorChar;
        directory = cur;
    }

    /// <inheritdoc />
    public override void SetData(object rec)
    {
        // A value with a directory part chooses the start location over the session directory.
        if (rec is string path && (path.IndexOf('/') >= 0 || path.IndexOf('\\') >= 0))
            _explicitStart = true;
        if (rec is string s && s.Length > 0 && IsWild(s))
        {
            fileName?.SetData(s);
            Valid(Views.cmFileInit);
            fileName?.Select();
        }
        else if (rec is string s2)
        {
            fileName?.SetData(s2);
        }
    }

    /// <summary>Returns the resolved filename represented by the current input.</summary>
    public virtual void GetData(out string rec)
    {
        GetFileName(out rec);
    }

    /// <summary>Tests whether a directory exists and records an error message when it does not.</summary>
    public virtual bool CheckDirectory(string str)
    {
        if (string.IsNullOrEmpty(str)) goto fail;
        try
        {
            if (System.IO.Directory.Exists(str)) return true;
        }
        catch (System.Exception ex)
        {
            if (owner != null)
                MsgBox.MessageBox(owner,
                    string.Format(TSharpVisionIntl.Get(
                        "File_Err_CannotOpenDir", "Cannot open directory: '{0}'"), str)
                    + "\n" + ex.Message,
                    MsgBox.mfError | MsgBox.mfOKButton);
            fileName?.Select();
            return false;
        }
        fail:
        if (owner != null)
            MsgBox.MessageBox(owner,
                TSharpVisionIntl.Get("File_Err_InvalidDir", "Invalid drive or directory."),
                MsgBox.mfError | MsgBox.mfOKButton);
        fileName?.Select();
        return false;
    }

    /// <inheritdoc />
    public override bool Valid(ushort command)
    {
        if (!base.Valid(command)) return false;
        if (command == Views.cmValid || command == Views.cmCancel) return true;

        GetFileName(out string fName);
        if (command == Views.cmFileClear) return true;

        if (IsWild(fName))
        {
            ExpandPath(fName, out string dir, out string name);
            if (CheckDirectory(dir))
            {
                directory = dir;
                wildCard  = name;
                if (command != Views.cmFileInit) fileList?.Select();
                // fName already ends with the mask; pass the split directory so it is applied once.
                fileList?.ReadDirectory(dir, wildCard ?? string.Empty);
                LastError = fileList?.LastError ?? string.Empty;
            }
            return false;
        }
        if (System.IO.Directory.Exists(fName))
        {
            if (CheckDirectory(fName))
            {
                if (fName.Length == 0
                    || (fName[fName.Length - 1] != System.IO.Path.DirectorySeparatorChar
                        && fName[fName.Length - 1] != '/'))
                    fName += System.IO.Path.DirectorySeparatorChar;
                directory = fName;
                if (command != Views.cmFileInit) fileList?.Select();
                fileList?.ReadDirectory(fName, wildCard ?? string.Empty);
            }
            return false;
        }
        if (IsValidFileName(fName)) return true;

        string errMsg = TSharpVisionIntl.Get("File_Err_InvalidFileName", "Invalid file name.");
        if (owner != null)
            MsgBox.MessageBox(owner, errMsg, MsgBox.mfError | MsgBox.mfOKButton);
        LastError = errMsg;
        return false;
    }

    /// <summary>Returns whether the string contains an asterisk or question-mark wildcard.</summary>
    public static bool IsWild(string? s)
        => !string.IsNullOrEmpty(s)
           && (s.IndexOf('*') >= 0 || s.IndexOf('?') >= 0);

    private static void ExpandPath(string path, out string dir, out string name)
    {
        if (string.IsNullOrEmpty(path)) { dir = string.Empty; name = string.Empty; return; }
        int slash = -1;
        for (int i = path.Length - 1; i >= 0; i--)
            if (path[i] == '/' || path[i] == '\\') { slash = i; break; }
        if (slash < 0)
        {
            // No directory component — assume current.
            dir = System.IO.Directory.GetCurrentDirectory();
            if (dir.Length > 0
                && dir[dir.Length - 1] != System.IO.Path.DirectorySeparatorChar)
                dir += System.IO.Path.DirectorySeparatorChar;
            name = path;
        }
        else
        {
            dir  = path.Substring(0, slash + 1);
            name = path.Substring(slash + 1);
        }
    }

    private static bool IsValidFileName(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return false;
        // Reject strings that still contain wildcard characters.
        if (s.IndexOf('*') >= 0 || s.IndexOf('?') >= 0) return false;
        try
        {
            string full = System.IO.Path.GetFullPath(s);
            if (full.Length == 0) return false;
            if (full.IndexOfAny(System.IO.Path.GetInvalidPathChars()) >= 0) return false;
            // Reject pure directory paths (trailing separator).
            char last = full[full.Length - 1];
            return last != System.IO.Path.DirectorySeparatorChar
                && last != System.IO.Path.AltDirectorySeparatorChar;
        }
        catch { return false; }
    }

    /// <summary>Creates an instance for restoration from a stream without running normal initialization.</summary>
    protected TFileDialog(StreamableInit init) : base(init) { }

    // Wire: TDialog base + wildCard(string) + fileName(ptr) + fileList(ptr).
    /// <inheritdoc />
    public override void Write(Opstream os)
    {
        // The start as it was given: a relative one is not bound to the directory of this computer. The input line is written
        // with the views of the group.
        string? given = AtStart, shown = given != null && fileName?.Data == directory + wildCard ? fileName.Data : null;
        if (shown != null) fileName!.Data = given!;
        try
        {
            base.Write(os);
            os.WriteString(given ?? wildCard);
            os.WritePointer(fileName);
            os.WritePointer(fileList);
        }
        finally { if (shown != null) fileName!.Data = shown; }
    }

    /// <inheritdoc />
    public override object Read(Ipstream isStream)
    {
        base.Read(isStream);
        wildCard = isStream.ReadString() ?? string.Empty;
        fileName = isStream.ReadPointer() as TFileInputLine;
        fileList = isStream.ReadPointer() as TFileList;
        ReadDirectory();
        return this;
    }

    /// <summary>Creates an instance for stream restoration; its stored state must be read before use.</summary>
    public new static TStreamable Build() => new TFileDialog(StreamableInit.streamableInit);
    /// <summary>Stream registry descriptor and factory for restoring this concrete type.</summary>
    public static readonly TStreamableClass StreamableClassTFileDialog =
        new TStreamableClass("TFileDialog", () => new TFileDialog(StreamableInit.streamableInit), 0);
}
