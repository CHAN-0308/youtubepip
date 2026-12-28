using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;

namespace YoutubePIP.Windows;

internal sealed class HeaderClockRenderer : IDisposable
{
    private readonly Font _timeFont = new("Segoe UI", 11.5f, FontStyle.Bold);
    private readonly StringFormat _format = new(StringFormat.GenericTypographic) { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
    private static readonly CultureInfo Korean = CultureInfo.GetCultureInfo("ko-KR");
    private long _minute = -1;
    private string _time = "";
    private bool _use12Hour;

    internal static string FormatTime(DateTime now, bool use12Hour) =>
        now.ToString(use12Hour ? "tt h:mm" : "HH:mm", use12Hour ? Korean : CultureInfo.InvariantCulture);

    internal void Draw(Graphics graphics, Rectangle bounds, DateTime now, bool use12Hour)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        long minute = now.Ticks / TimeSpan.TicksPerMinute;
        if (_minute != minute || _use12Hour != use12Hour)
        {
            _minute = minute;
            _use12Hour = use12Hour;
            _time = FormatTime(now, use12Hour);
        }
        var state = graphics.Save();
        try
        {
            graphics.SetClip(bounds, CombineMode.Intersect);
            using var bright = new SolidBrush(Color.FromArgb(245, 245, 245));
            graphics.DrawString(_time, _timeFont, bright, bounds, _format);
        }
        finally { graphics.Restore(state); }
    }

    public void Dispose() { _timeFont.Dispose(); _format.Dispose(); }
}
