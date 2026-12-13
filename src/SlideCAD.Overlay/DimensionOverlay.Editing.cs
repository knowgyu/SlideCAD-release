using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using SlideCAD.Core;

namespace SlideCAD.Overlay;

// FR-20, FR-21, FR-26, FR-27: double-click a number to edit it in place. Enter applies, Esc or a
// click elsewhere cancels. A single click does nothing and never activates SlideCAD.
public sealed partial class DimensionOverlay
{
    const int WM_MOUSEACTIVATE = 0x0021;
    const int MA_NOACTIVATE = 3;
    const double EditorWidth = 92;
    const double EditorHeight = 26;
    const double NoticeWidth = 148;
    const double EditorWithNoticeHeight = 48;
    static readonly TimeSpan NoticeTime = TimeSpan.FromMilliseconds(950);

    [DllImport("user32")] static extern bool SetForegroundWindow(nint hwnd);

    Surface? editing;           // the number window turned into an input box
    TextBox? editor;
    int editingIndex;          // which of the model's dimensions
    OverlayModel? editStartedOn;
    bool applying;              // Enter was pressed and the result has not come back yet

    // Raised on Enter with a valid length: the model the edit started on, the dimension index, the value.
    public event Action<OverlayModel, int, Length>? Commit;

    public bool Editing => editing != null;

    // The answer to a Commit. changed: the selection moved on, so the edit is dropped (FR-25).
    // Otherwise a failure keeps the input open with a small note (FR-26).
    public void Result(OverlayModel request, bool applied, bool changed)
    {
        if (editStartedOn != request || editing == null || editor == null) return;
        if (applied)
        {
            FinishEditing(returnFocus: true);
            return;
        }

        var window = editing;
        if (changed)
        {
            window.Content = new TextBlock { Text = "선택이 바뀌어 취소됨", Background = Brushes.White, Foreground = Ink, Padding = new Thickness(4) };
            window.Width = NoticeWidth;
            _ = FinishAfterNotice(window);
            return;
        }

        applying = false;
        editor.IsReadOnly = false;
        editor.BorderBrush = Brushes.Red;
        window.Content = null;
        if (editor.Parent is Panel parent) parent.Children.Remove(editor);
        var panel = new StackPanel { Background = Brushes.White };
        panel.Children.Add(editor);
        panel.Children.Add(new TextBlock { Text = "적용 못 함", Foreground = Brushes.DarkRed });
        window.Height = EditorWithNoticeHeight;
        window.Content = panel;
        editor.Focus();
        editor.SelectAll();
    }

    async Task FinishAfterNotice(Surface window)
    {
        await Task.Delay(NoticeTime);
        if (window == editing) FinishEditing(returnFocus: true);
    }

    void ResetEditing()
    {
        applying = false;
        editing = null;
        editor = null;
        editStartedOn = null;
    }

    // Closes the input, redraws from the latest scene and, after Enter or Esc, gives the
    // keyboard back to PowerPoint so arrow keys move its shapes again (FR-27).
    // SetForegroundWindow alone is refused across processes, so the active input window is
    // hidden first: Windows then activates its owner, PowerPoint. Show() below brings the
    // number back without activating it.
    void FinishEditing(bool returnFocus)
    {
        var startedOn = editStartedOn;
        var window = editing;
        ResetEditing();
        if (returnFocus && window is { IsActive: true }) window.Hide();
        if (current != null) Show(current);
        if (returnFocus && startedOn != null) SetForegroundWindow(startedOn.Owner);
    }

    void OnEditorKey(object sender, KeyEventArgs e)
    {
        if (editor == null || editStartedOn == null || applying) return;
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            FinishEditing(returnFocus: true);
            return;
        }
        if (e.Key != Key.Enter) return;

        e.Handled = true;
        var value = LengthText.Parse(editor.Text, editStartedOn.Units);
        if (value == null)
        {
            editor.BorderBrush = Brushes.Red;
            editor.SelectAll();
            return;
        }
        applying = true;
        editor.IsReadOnly = true;
        Commit?.Invoke(editStartedOn, editingIndex, value.Value);
    }

    void WireEditing(Surface window, int index)
    {
        window.Cursor = Cursors.IBeam;

        // A click elsewhere deactivates the input: cancel, and leave focus where the user clicked.
        window.Deactivated += (_, _) =>
        {
            if (editing == window && !applying) FinishEditing(returnFocus: false);
        };

        // Clicking a number must not pull focus away from PowerPoint unless it opens the editor.
        HwndSource.FromHwnd(window.Handle)?.AddHook((nint hwnd, int message, nint wParam, nint lParam, ref bool handled) =>
        {
            if (message != WM_MOUSEACTIVATE || editing == window) return 0;
            handled = true;
            return MA_NOACTIVATE;
        });

        window.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (editing != null || e.ClickCount != 2 || current == null) return;
            if (index >= current.Dimensions.Count || !current.Dimensions[index].Editable) return;
            e.Handled = true;
            editStartedOn = current;
            editing = window;
            editingIndex = index;
            editor = new TextBox
            {
                // The number without a ⌀ sign, so Enter on an unchanged value parses.
                Text = LengthText.Format(current.Dimensions[index].Value, current.Units),
                VerticalContentAlignment = VerticalAlignment.Center,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                FontSize = LabelFontSize,
                MaxLength = 48,
                BorderBrush = Ink,
            };
            window.Content = editor;
            window.Width = EditorWidth;
            window.Height = EditorHeight;
            window.Activate();
            editor.KeyDown += OnEditorKey;
            editor.Focus();
            editor.SelectAll();
        };
    }
}
