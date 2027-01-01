using System.Globalization;
using System.Runtime.InteropServices;

namespace Host2VMRelay;

// Keep keyboard editing and the native calendar, with the same field colours
// as the other inputs. Invalid drafts stay editable and never reach settings.
internal sealed class DateTimeField : TextBox
{
    private readonly bool date;
    private string Pattern => date ? "yyyy-MM-dd" : "HH:mm";
    internal DateTime Value
    {
        get => TryRead(out var value) ? value : throw new FormatException(date
            ? "请输入有效日期，例如 2027-01-01。" : "请按 24 小时制填写时间，例如 09:30。");
        set => Text = value.ToString(Pattern, CultureInfo.InvariantCulture);
    }

    internal DateTimeField(string name, DateTime value, bool date = false)
    {
        this.date = date;
        Name = name;
        MaxLength = date ? 10 : 5;
        PlaceholderText = Pattern;
        BorderStyle = BorderStyle.None;
        Value = value;
    }

    private bool TryRead(out DateTime value)
    {
        bool parsed = DateTime.TryParseExact(Text, date ? ["yyyy-MM-dd", "yyyyMMdd"] : ["HH:mm", "H:mm", "HHmm"],
            CultureInfo.InvariantCulture, DateTimeStyles.None, out value);
        return parsed && (!date || value >= DateTimePicker.MinimumDateTime && value <= DateTimePicker.MaximumDateTime);
    }

    protected override void OnLeave(EventArgs e)
    {
        if (TryRead(out var current)) Value = current;
        base.OnLeave(e);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (!Focused) { base.OnMouseWheel(e); return; }
        if (e is HandledMouseEventArgs handled) handled.Handled = true;
        Step(Math.Sign(e.Delta));
    }

    internal void Step(int delta)
    {
        if (!TryRead(out var current)) { Focus(); SelectAll(); return; }
        int part = SelectionStart;
        if (date)
        {
            if (delta > 0 && current >= DateTimePicker.MaximumDateTime.Date) return;
            var next = current.AddDays(delta);
            if (next < DateTimePicker.MinimumDateTime || next > DateTimePicker.MaximumDateTime) return;
            Value = next;
            Select(8, 2);
        }
        else
        {
            Value = current.AddMinutes(part < 2 ? delta * 60 : delta);
            Select(part < 2 ? 0 : 3, 2);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (date && (e.KeyCode == Keys.F4 || e.KeyData == (Keys.Alt | Keys.Down)))
        {
            e.SuppressKeyPress = true;
            OpenCalendar();
        }
        else if (e.KeyData is Keys.Up or Keys.Down)
        {
            e.SuppressKeyPress = true;
            Step(e.KeyData == Keys.Up ? 1 : -1);
        }
        else base.OnKeyDown(e);
    }

    internal void AddActions(EntryFrame frame)
    {
        if (date) frame.AddAction("日期", "选择归档日期", OpenCalendar);
        else
        {
            frame.AddAction("−", "减少选中的小时或分钟", () => Step(-1));
            frame.AddAction("+", "增加选中的小时或分钟", () => Step(1));
        }
    }

    private void OpenCalendar()
    {
        var calendar = new MonthCalendar { MaxSelectionCount = 1, BackColor = UiTheme.Field,
            ForeColor = UiTheme.Ink, TitleBackColor = UiTheme.Selection, TitleForeColor = UiTheme.Ink,
            TrailingForeColor = UiTheme.Muted };
        if (TryRead(out var day) && day >= calendar.MinDate && day <= calendar.MaxDate) calendar.SetDate(day);
        if (UiTheme.Dark) SetWindowTheme(calendar.Handle, "", "");
        var popup = new ToolStripDropDown { Padding = Padding.Empty, BackColor = UiTheme.Field };
        popup.Items.Add(new ToolStripControlHost(calendar) { Margin = Padding.Empty, Padding = Padding.Empty });
        calendar.DateSelected += (_, e) => { Value = e.Start; popup.Close(); };
        popup.Closed += (_, _) => popup.Dispose();
        popup.Show(this, new Point(0, Height));
        calendar.Focus();
    }

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr handle, string app, string classes);
}
