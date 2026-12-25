using Avalonia.Controls;

namespace TVS.Desktop;

public sealed partial class DialogEditorView : UserControl
{
    public DialogEditorView()
    {
        InitializeComponent();
        Loaded += (_, _) => DialogScript.Focus();
    }
}
