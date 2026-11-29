using Avalonia.Controls;

namespace GitGraph.App.Controls;

/// <summary>
/// A <see cref="TextBlock"/> for rows of long virtualized lists. Its own style key keeps the app's TextBlock styles
/// off it: each style that could match gets set up again every time a scrolled-in row is reused, which made
/// scrolling the commit list drop frames. Set its font and colour directly or give it styles of its own.
/// </summary>
public class RowText : TextBlock
{
    protected override Type StyleKeyOverride => typeof(RowText);
}
