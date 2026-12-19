#pragma warning disable TSVAUTO001 // the experimental automation API of TSharpVision
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using TSharpVision.Automation;

namespace TSharpVision.HexView;

/// <summary>
/// Automation description of <see cref="THexView"/>: where it is, never what it shows. Register it
/// with <c>automation.Register&lt;THexView&gt;(new HexViewAutomationProvider())</c>.
/// </summary>
/// <remarks>
/// The node is <see cref="AutomationRole.Custom"/> and its value the offset of the first byte in sight, in decimal. Its
/// <see cref="AutomationRole.Text"/> items are <c>length</c>, named "Length", or "Known length" while the source has not told where it
/// ends, and <c>state</c>, named "State", with the value "Ready", "Loading" or "Error" for the bytes in sight. Without a data
/// source there is no value and no item. Bytes, their text and the message of an error are not reported. The view reads
/// only what it draws, so while it is hidden "Loading" may never end. It has no cursor and no selection. The only action is Focus.
/// </remarks>
[Experimental("TSVAUTO001")]
public sealed class HexViewAutomationProvider : AutomationProvider
{
    /// <inheritdoc />
    public override void Describe(TView view, AutomationNodeBuilder node)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(node);
        node.Role = AutomationRole.Custom;
        if (view is not THexView { DataSource: not null } hex) return;
        node.Value = hex.TopOffset.ToString(CultureInfo.InvariantCulture);
        Add("length", hex.IsLengthKnown ? "Length" : "Known length", hex.DataLength.ToString(CultureInfo.InvariantCulture));
        Add("state", "State", hex.DataState);

        void Add(string key, string name, string value)
        {
            if (node.AddItem(key, AutomationRole.Text, name) is not { } item) return;
            item.States = AutomationStates.Visible | AutomationStates.Enabled;
            item.Value = value;
        }
    }
}
