using TSharpVision;
using TSharpVision.Constants;
using TSharpVision.ResourceCompiler;

namespace TSharpVision.DialogDesigner.Workspace;

/// <summary>
/// Runs a resource the way a program would: the current script (with unsaved edits) is
/// compiled to a temporary <c>.tvr</c>, the resource is read back with
/// <see cref="TResourceFile"/>, and the resulting view is executed. The source file and
/// any real output are never touched.
/// </summary>
internal static class RuntimePreview
{
    /// <summary>Result of loading a resource for preview.</summary>
    public sealed record LoadResult(object View, IReadOnlyList<Diagnostic> Diagnostics, string Error)
    {
        public bool Success => View != null;
    }

    /// <summary>Compiles <paramref name="sourceText"/> and reads <paramref name="key"/> back as a runtime object.</summary>
    public static LoadResult Load(string sourceText, string key)
    {
        string temp = Path.Combine(Path.GetTempPath(), "svdlgdsn-try-" + Guid.NewGuid().ToString("N")[..8] + ".tvr");
        try
        {
            var result = Compiler.CompileSource(sourceText, temp);
            if (!result.Success) return new LoadResult(null, result.Diagnostics, "The script has errors.");

            var fp = new Fpstream(temp);
            try
            {
                object view = new TResourceFile(fp).Get(key);
                return view == null
                    ? new LoadResult(null, Array.Empty<Diagnostic>(), $"The resource \"{key}\" was not found in the compiled output.")
                    : new LoadResult(view, Array.Empty<Diagnostic>(), null);
            }
            finally
            {
                fp.Close();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new LoadResult(null, Array.Empty<Diagnostic>(), "Cannot write the temporary resource file: " + ex.Message);
        }
        finally
        {
            try
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A leftover file in the temp folder does no harm.
            }
        }
    }

    /// <summary>
    /// Runs a loaded dialog modally, as the program would, and returns the command that
    /// ended it. Menu bars and status lines are tried in place by <see cref="TryMode"/>.
    /// </summary>
    public static ushort RunDialog(TProgram app, TDialog dialog)
    {
        if (app.ValidView(dialog) == null) return Views.cmCancel;
        ushort code = app.DeskTop.ExecView(dialog);
        dialog.ShutDown();
        return code;
    }
}
