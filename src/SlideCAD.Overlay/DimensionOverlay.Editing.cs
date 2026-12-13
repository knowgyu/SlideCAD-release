using static SlideCAD.Overlay.Theme;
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
    static readonly TimeSpan NoticeTime = TimeSpan.FromMilliseconds(950);

    [DllImport("user32")] static extern bool SetForegroundWindow(nint hwnd);

    Surface? editing;           // the number window turned into an input box
    TextBox? editor;
    int editingIndex;          // which of the model's dimensions
    OverlayModel? editStartedOn;
    bool applying;              // Enter was pressed and the result has not come back yet

    // Raised on Enter with a valid length: the model the edit started on, the dimension index, the value.
    public event Action<OverlayModel, int, Length, bool>? Commit;

    public bool Editing => editing != null;

    // The answer to a Commit. changed: the selection moved on, so the edit is dropped (FR-25).
    // Otherwise a failure keeps the input open with a small note (FR-26).
    public void Result(OverlayModel request, bool applied, bool changed, ShapeChange[]? changes = null)
    {
        if (editStartedOn != request || editing == null || editor == null) return;
        if (applied)
        {
            FinishEditing(returnFocus: true);
            if (changes != null && SystemParameters.ClientAreaAnimation) Highlight(request, changes);
            return;
        }

        var window = editing;
        if (changed)
        {
            window.Content = new TextBlock { Text = "선택이 바뀌어 취소됨", Background = Paper, Foreground = Ink, Padding = new Thickness(Radius) };
            window.Width = NoticeWidth;
            _ = FinishAfterNotice(window);
            return;
        }

        applying = false;
        editor.IsReadOnly = false;
        editor.BorderBrush = Theme.Ink;
        window.Content = null;
        if (editor.Parent is Panel parent) parent.Children.Remove(editor);
        var panel = new StackPanel { Background = Paper };
        panel.Children.Add(editor);
        panel.Children.Add(new TextBlock { Text = "적용 못 함", Foreground = Theme.Ink });
        window.Height = EditorWithNoticeHeight;
        window.Content = panel;
        editor.Focus();
        editor.SelectAll();
    }

    public async void Clamped(OverlayModel request, Length actual)
    {
        if (editStartedOn != request || editing is not { } window) return;
        string value = LengthText.Format(actual, request.Units).Replace(" ", "");
        var note = new TextBlock
        {
            Text = $"글자 때문에 {value} 아래로 줄일 수 없음",
            Background = Paper, Foreground = HintText, FontSize = HintSize, Padding = new(Radius)
        };
        note.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        int width = (int)Math.Ceiling(note.DesiredSize.Width * window.Scale);
        window.Content = note;
        window.Place(Math.Max(request.PaneLeft,Math.Min((int)window.Bounds.Left,request.PaneLeft+request.PaneWidth-width)),
            (int)window.Bounds.Top,width,(int)Math.Ceiling(note.DesiredSize.Height*window.Scale));
        await Task.Delay(ClampTime);
        if (window == editing && editStartedOn == request) FinishEditing(returnFocus:true);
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
            editor.BorderBrush = Theme.Ink;
            editor.SelectAll();
            return;
        }
        applying = true;
        editor.IsReadOnly = true;
        Commit?.Invoke(editStartedOn, editingIndex, value.Value, Keyboard.Modifiers == ModifierKeys.Control);
    }

    internal static void Numeric(TextBox input)
    {
        InputMethod.SetIsInputMethodEnabled(input, false);
        input.AllowDrop = false;
        void Insert(string text)
        {
            if (input.IsReadOnly) return;
            var rest = input.Text.Remove(input.SelectionStart, input.SelectionLength);
            var digits = LengthText.Filter(text, rest.Contains('.'));
            if (digits.Length == 0) return;
            int start = input.SelectionStart;
            int count = Math.Min(digits.Length, Math.Max(0,input.MaxLength - rest.Length));
            input.SelectedText = digits[..count];
            input.Select(start + count, 0);
        }
        input.PreviewTextInput += (_, e) => { e.Handled = true; Insert(e.Text); };
        DataObject.AddPastingHandler(input, (_, e) =>
        {
            e.CancelCommand();
            if (e.DataObject.GetData(DataFormats.UnicodeText) is string text) Insert(text);
        });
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
            BeginEdit(index);
        };
    }

    internal void BeginEdit(int index)
    {
        if (current == null) return;
        if (numbers[index] is not { } window) return;
        editStartedOn = current;
        editing = window;
        editingIndex = index;
        editor = new TextBox
        {
            // The number without a ⌀ sign, so Enter on an unchanged value parses.
            Text = LengthText.Filter(LengthText.Format(current.Dimensions[index].Value, current.Units)),
            VerticalContentAlignment = VerticalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            FontSize = Body,
            Template = Template(typeof(TextBox)),
            Background = Paper,
            MaxLength = 48,
            BorderBrush = Accent,
        };
        Numeric(editor);
        window.Content = editor;
        int width = (int)Math.Round(EditorWidth * window.Scale);
        int height = (int)Math.Round(EditorHeight * window.Scale);
        int left = (int)Math.Round(window.Bounds.Left + (window.Bounds.Width - width)/2);
        if (current.Dimensions[index].Measure == Measure.RowHeight)
            left = (int)window.Bounds.Left;
        window.Place(Math.Clamp(left, current.PaneLeft, current.PaneLeft + Math.Max(0, current.PaneWidth - width)),
            (int)window.Bounds.Top, width, height);
        if (current.Dimensions[index].Measure == Measure.Gap &&
            (Row.TryFrom(current.Selection) ?? SlideCAD.Core.Grid.TryFrom(current.Selection)?.Rows[current.Dimensions[index].Band])?.IsEven(current.Units) == false && layer?.Content is Canvas canvas)
        {
            var hint = new TextBlock
            {
                Text = "Enter 이 간격 · Ctrl+Enter 줄 전체",
                FontSize = Theme.HintSize, Foreground = Theme.HintText
            };
            hint.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double x = (window.Bounds.Left - current.PaneLeft) / layer.Scale;
            Canvas.SetLeft(hint, Math.Clamp(x + (EditorWidth - hint.DesiredSize.Width)/2, 0,
                Math.Max(0, current.PaneWidth/layer.Scale - hint.DesiredSize.Width)));
            Canvas.SetTop(hint, (window.Bounds.Top - current.PaneTop)/layer.Scale + EditorHeight + Theme.HintGap);
            canvas.Children.Add(hint);
        }
        window.Activate();
        editor.KeyDown += OnEditorKey;
        editor.Focus();
        editor.SelectAll();
    }
}
