namespace Host2VMRelay;

internal sealed partial class SlimScrollHost
{
    internal bool NativeBarsClipped => SystemInformation.HighContrast || (view.ClientSize == clip.Size && view.Location == Point.Empty);
    internal void VerifyScrolling(UiAcceptance audit, bool horizontal = false)
    {
        if (SystemInformation.HighContrast) return;
        var axis = horizontal ? Axis.Horizontal : Axis.Vertical;
        int extent = horizontal ? clip.Width : clip.Height;
        var info = Read(axis);
        audit.Check(view.ClientSize == clip.Size, "only the native client area is visible");
        audit.Check(info.Range > 0, "long content has a scrollable range: " + axis);
        if (info.Range == 0) return;
        int initial = info.Position;
        MoveTo(axis, info, 0);
        int PointAt(int location) => horizontal ? (clip.Bottom + Gutter / 2) << 16 | location
            : location << 16 | (clip.Right + Gutter / 2);
        void Mouse(int message, int location) => SendMessageW(Handle, message, message == 0x0202 ? 0 : 1, PointAt(location));
        Mouse(0x0201, extent - 1);
        Mouse(0x0202, extent - 1);
        audit.Check(Read(axis).Position > 0, "track click advances " + axis);
        MoveTo(axis, Read(axis), 0);
        Mouse(0x0201, 2);
        Mouse(0x0200, extent - 1);
        Mouse(0x0202, extent - 1);
        audit.Check(Read(axis).Position >= info.Range - 1 && drag == Axis.None, "drag reaches the end and releases capture: " + axis);
        MoveTo(axis, Read(axis), 0);
        if (!horizontal)
        {
            SendMessageW(Handle, 0x020A, -120 << 16, PointAt(10));
            audit.Check(SystemInformation.MouseWheelScrollLines == 0 || Read(axis).Position > 0, "wheel in the margin scrolls the viewport");
        }
        MoveTo(axis, Read(axis), initial);
        Mouse(0x0200, 10);
        audit.Check(hover == axis, "hover activates the wider thumb: " + axis);
        OnMouseLeave(EventArgs.Empty);
        audit.Check(Read(axis).Position == initial, "scroll position restored: " + axis);
    }
}
