using System.Collections.ObjectModel;
using Terminal.Gui.Views;

namespace DevTunnelUi.Tui.Views;

/// <summary>
/// Lightweight, keyboard-scrollable read-only multi-line display backed by <see cref="ListView"/>,
/// avoiding obsolete <c>TextView</c> while supporting arrow/PageUp/PageDown scrolling in Terminal.Gui v2.
/// </summary>
internal sealed class ReadOnlyLinesView : ListView
{
    private readonly ObservableCollection<string> lines = [];

    public ReadOnlyLinesView()
    {
        SetSource(lines);
    }

    public void SetText(string? text)
    {
        lines.Clear();
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        foreach (string line in text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\r", "\n", StringComparison.Ordinal).Split('\n'))
        {
            lines.Add(line);
        }
    }
}
