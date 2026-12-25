using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TrainArrivalChart;

public class FilterParams
{
    public int StartMin { get; set; } = 0;
    public int EndMin { get; set; } = 1439;
    public string TypeFilter { get; set; } = "all"; // all / G / D / C / N
    public bool OnlyLate { get; set; }
    public bool OnlyWithCheck { get; set; }
    public string Keyword { get; set; } = "";
}

public static class ChartRenderer
{
    public const double CanvasWidth = 1560;
    public const double LeftPad = 304;
    public const double RightPad = 112;
    public const double TopPad = 86;
    public const double BottomPad = 50;

    private static readonly Brush White = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF)));
    private static readonly Brush Ink = Freeze(new SolidColorBrush(Color.FromRgb(0x0F, 0x17, 0x2A)));
    private static readonly Brush SubInk = Freeze(new SolidColorBrush(Color.FromRgb(0x64, 0x75, 0x8B)));
    private static readonly Brush MidInk = Freeze(new SolidColorBrush(Color.FromRgb(0x47, 0x55, 0x69)));
    private static readonly Brush GridMajor = Freeze(new SolidColorBrush(Color.FromRgb(0xCB, 0xD5, 0xE1)));
    private static readonly Brush GridMinor = Freeze(new SolidColorBrush(Color.FromRgb(0xF1, 0xF5, 0xF9)));
    private static readonly Brush Zebra = Freeze(new SolidColorBrush(Color.FromRgb(0xF8, 0xFA, 0xFC)));
    private static readonly Brush HeaderBg = Freeze(new SolidColorBrush(Color.FromRgb(0xF1, 0xF5, 0xF9)));
    private static readonly Brush BlueBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB)));
    private static readonly Brush BlueDark = Freeze(new SolidColorBrush(Color.FromRgb(0x1D, 0x4E, 0xD8)));
    private static readonly Brush TealBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x0D, 0x94, 0x88)));
    private static readonly Brush TealDark = Freeze(new SolidColorBrush(Color.FromRgb(0x0F, 0x76, 0x6E)));
    private static readonly Brush OrangeBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xEA, 0x58, 0x0C)));
    private static readonly Brush OrangeText = Freeze(new SolidColorBrush(Color.FromRgb(0xC2, 0x41, 0x0C)));
    private static readonly Brush GreenText = Freeze(new SolidColorBrush(Color.FromRgb(0x16, 0xA3, 0x4A)));
    private static readonly Brush FaintText = Freeze(new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8)));
    private static readonly Brush CheckBlue = Freeze(new SolidColorBrush(Color.FromRgb(0x1E, 0x3A, 0x8A)));
    private static readonly Brush BandBlue = Freeze(new SolidColorBrush(Color.FromArgb(0x22, 0x25, 0x63, 0xEB)));
    private static readonly Brush HollowPenBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8)));
    private static readonly Brush NowRed = Freeze(new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44)));

    private static Brush Freeze(Brush b) { b.Freeze(); return b; }

    public static int ToMinutes(string? hhmm)
    {
        if (string.IsNullOrWhiteSpace(hhmm)) return -1;
        var parts = hhmm.Split(':');
        if (parts.Length != 2) return -1;
        if (int.TryParse(parts[0], out int h) && int.TryParse(parts[1], out int m)) return h * 60 + m;
        return -1;
    }

    public static string FmtMinutes(int m)
    {
        m = ((m % 1440) + 1440) % 1440;
        return $"{m / 60:D2}:{m % 60:D2}";
    }

    public static string TypeOf(string number) =>
        !string.IsNullOrEmpty(number) ? number[0].ToString().ToUpperInvariant() switch
        {
            "G" => "G",
            "D" => "D",
            "C" => "C",
            _ => "N"
        } : "N";

    private static Brush NumberColor(string number) => TypeOf(number) switch
    {
        "G" => Freeze(new SolidColorBrush(Color.FromRgb(0xA2, 0x1C, 0xAF))),
        "D" => BlueBrush,
        "C" => TealBrush,
        _ => Freeze(new SolidColorBrush(Color.FromRgb(0xB4, 0x53, 0x09)))
    };

    public static List<TrainItem> Filter(ChartDataSnapshot snap, FilterParams fp)
    {
        int s = fp.StartMin, e = fp.EndMin;
        if (e <= s) e += 1440;
        string kw = fp.Keyword.Trim();

        return snap.Trains.Where(t =>
        {
            if (fp.TypeFilter != "all" && TypeOf(t.Number) != fp.TypeFilter) return false;
            if (fp.OnlyLate && !(t.DelayKnown && t.DelayMinutes > 0)) return false;
            if (fp.OnlyWithCheck && t.TicketChecks.Count == 0) return false;
            if (kw.Length > 0)
            {
                string hay = $"{t.Number} {t.Origin} {t.Terminal} {string.Join(" ", t.TicketChecks)}";
                if (!hay.Contains(kw, StringComparison.OrdinalIgnoreCase)) return false;
            }
            int am = ToMinutes(t.Arrival), dm = ToMinutes(t.Departure);
            bool inPlan = (am >= 0 && am >= s && am <= e) || (dm >= 0 && dm >= s && dm <= e);
            bool span = am >= 0 && dm >= 0 && am <= s && dm >= e;
            return inPlan || span;
        })
        .OrderBy(t => { int d = ToMinutes(t.Departure); int a = ToMinutes(t.Arrival); return d >= 0 ? d : (a >= 0 ? a : 99999); })
        .ThenBy(t => t.Number, StringComparer.Ordinal)
        .ToList();
    }

    public static DrawingVisual CreateVisual(List<TrainItem> list, string stationName, string date, string generatedAt, FilterParams fp, double scale, double rowH = 42)
    {
        double plotW = CanvasWidth - LeftPad - RightPad;
        double H = Math.Max(300, TopPad + Math.Max(1, list.Count) * rowH + BottomPad);

        var visual = new DrawingVisual();
        using var dc = visual.RenderOpen();
        dc.DrawRectangle(White, null, new Rect(0, 0, CanvasWidth, H));

        // 顶部标题与副标题
        string endLabel = fp.EndMin >= 1439 && fp.EndMin < 1440 ? "24:00" : (fp.EndMin >= 1440 ? FmtMinutes(fp.EndMin) + "次日" : FmtMinutes(fp.EndMin));
        string title = $"{stationName}站 列车到站/到发时间图   {FmtMinutes(fp.StartMin)} – {endLabel}";
        Text(dc, title, 22, 26, 21, Ink, TextAlignment.Left, FontWeights.Bold, scale);
        Text(dc, $"数据来源：12306 实时接口    乘车日期：{date}    数据获取时间：{generatedAt}    本时间窗内列车：{list.Count} 趟", 22, 56, 12, SubInk, TextAlignment.Left, FontWeights.Normal, scale);

        // 右上角图例
        double lx = CanvasWidth - 470;
        dc.DrawEllipse(BlueBrush, null, new Point(lx + 10, 30), 6, 6);
        Text(dc, "到达", lx + 24, 22, 12, MidInk, TextAlignment.Left, FontWeights.Normal, scale);
        dc.DrawRectangle(TealBrush, null, new Rect(lx + 76, 24, 12, 12));
        Text(dc, "发车", lx + 96, 22, 12, MidInk, TextAlignment.Left, FontWeights.Normal, scale);

        var penOrangeDash = new Pen(OrangeBrush, 1.8) { DashStyle = new DashStyle(new double[] { 3, 2 }, 0) };
        penOrangeDash.Freeze();
        dc.DrawLine(penOrangeDash, new Point(lx + 148, 30), new Point(lx + 184, 30));
        var penHollow = new Pen(HollowPenBrush, 1.4); penHollow.Freeze();
        dc.DrawEllipse(null, penHollow, new Point(lx + 150, 30), 4.5, 4.5);
        dc.DrawEllipse(OrangeBrush, null, new Point(lx + 182, 30), 4.5, 4.5);
        Text(dc, "计划→晚点后", lx + 192, 22, 12, MidInk, TextAlignment.Left, FontWeights.Normal, scale);

        // 左栏表头
        dc.DrawRectangle(HeaderBg, null, new Rect(0, TopPad - 34, CanvasWidth, 34));
        Text(dc, "车次 / 运行区间", 20, TopPad - 17, 13, MidInk, TextAlignment.Left, FontWeights.Bold, scale);
        Text(dc, "检票口 · 候车室", 198, TopPad - 17, 13, MidInk, TextAlignment.Left, FontWeights.Bold, scale);
        Text(dc, "正晚点状态", CanvasWidth - 56, TopPad - 17, 13, MidInk, TextAlignment.Center, FontWeights.Bold, scale);

        int s = fp.StartMin, e = fp.EndMin;
        if (e <= s) e += 1440;
        double span = e - s;
        double xOf(double m) => LeftPad + ((m - s) / span) * plotW;
        double ClampX(double m) => Math.Max(LeftPad, Math.Min(LeftPad + plotW, xOf(m)));

        double majorStep, minorStep;
        if (span > 20 * 60) { majorStep = 120; minorStep = 60; }
        else if (span > 6 * 60) { majorStep = 60; minorStep = 30; }
        else if (span > 2 * 60) { majorStep = 30; minorStep = 10; }
        else if (span > 60) { majorStep = 15; minorStep = 5; }
        else { majorStep = 10; minorStep = 5; }

        var penMinor = new Pen(GridMinor, 1); penMinor.Freeze();
        var penMajor = new Pen(GridMajor, 1); penMajor.Freeze();
        for (double m = Math.Ceiling(s / minorStep) * minorStep; m <= e; m += minorStep)
        {
            double x = xOf(m);
            dc.DrawLine(penMinor, new Point(x, TopPad), new Point(x, TopPad + Math.Max(1, list.Count) * rowH));
        }
        for (double m = Math.Ceiling(s / majorStep) * majorStep; m <= e; m += majorStep)
        {
            double x = xOf(m);
            dc.DrawLine(penMajor, new Point(x, TopPad), new Point(x, TopPad + Math.Max(1, list.Count) * rowH));
            string lbl = m >= 1440 ? FmtMinutes((int)m) + "(次日)" : FmtMinutes((int)m);
            if (x <= LeftPad + 20)
                Text(dc, lbl, LeftPad + 26, TopPad - 17, 12, MidInk, TextAlignment.Left, FontWeights.Normal, scale);
            else if (x >= LeftPad + plotW - 20)
                Text(dc, lbl, LeftPad + plotW - 4, TopPad - 17, 12, MidInk, TextAlignment.Right, FontWeights.Normal, scale);
            else
                Text(dc, lbl, x, TopPad - 17, 12, MidInk, TextAlignment.Center, FontWeights.Normal, scale);
        }

        var penLeft = new Pen(SubInk, 1); penLeft.Freeze();
        dc.DrawLine(penLeft, new Point(LeftPad, TopPad), new Point(LeftPad, TopPad + Math.Max(1, list.Count) * rowH));

        // 当前时刻线
        var now = DateTime.Now;
        double nowMin = now.Hour * 60 + now.Minute;
        if (nowMin >= s && nowMin <= e)
        {
            double nx = xOf(nowMin);
            var penNow = new Pen(NowRed, 1.5) { DashStyle = new DashStyle(new double[] { 5, 4 }, 0) };
            penNow.Freeze();
            dc.DrawLine(penNow, new Point(nx, TopPad - 34), new Point(nx, TopPad + list.Count * rowH));
            Text(dc, "当前 " + FmtMinutes((int)nowMin), nx, TopPad + list.Count * rowH + 16, 11, NowRed, TextAlignment.Center, FontWeights.Bold, scale);
        }

        var penRowLine = new Pen(GridMinor, 1); penRowLine.Freeze();

        for (int i = 0; i < list.Count; i++)
        {
            var t = list[i];
            double y = TopPad + i * rowH;
            double cy = y + rowH / 2;
            if (i % 2 == 1) dc.DrawRectangle(Zebra, null, new Rect(0, y, CanvasWidth, rowH));
            dc.DrawLine(penRowLine, new Point(0, y + rowH), new Point(CanvasWidth, y + rowH));

            // 车次 + 胶囊
            Text(dc, t.Number, 20, cy - 8, 15, NumberColor(t.Number), TextAlignment.Left, FontWeights.Bold, scale);
            double numW = MeasureWidth(t.Number, 15, FontWeights.Bold, scale);
            double kx = 20 + numW + 10;
            Brush tagBg = t.Kind == "始发" ? Solid("#DCFCE7") : (t.Kind == "终到" ? Solid("#DBEAFE") : Solid("#FEF3C7"));
            Brush tagFg = t.Kind == "始发" ? Solid("#15803D") : (t.Kind == "终到" ? Solid("#1D4ED8") : Solid("#B45309"));
            dc.DrawRoundedRectangle(tagBg, null, new Rect(kx, cy - 17, 34, 17), 4, 4);
            Text(dc, t.Kind, kx + 17, cy - 8, 10, tagFg, TextAlignment.Center, FontWeights.Bold, scale);

            Text(dc, $"{t.Origin} → {t.Terminal}", 20, cy + 11, 11, MidInk, TextAlignment.Left, FontWeights.Normal, scale);

            string chk = t.TicketChecks.Count > 0 ? string.Join(" ", t.TicketChecks) : "未公布";
            Text(dc, "检票 " + chk, 198, cy - 8, 12, t.TicketChecks.Count > 0 ? CheckBlue : FaintText, TextAlignment.Left, FontWeights.Bold, scale);
            Text(dc, t.WaitingRoom ?? "", 198, cy + 11, 11, SubInk, TextAlignment.Left, FontWeights.Normal, scale);

            int amPlan = ToMinutes(t.Arrival), dmPlan = ToMinutes(t.Departure);
            int delay = t.DelayKnown ? t.DelayMinutes : 0;
            double? ax = amPlan >= 0 ? ClampX(amPlan + delay) : null;
            double? dx = dmPlan >= 0 ? ClampX(dmPlan + delay) : null;
            double? axp = amPlan >= 0 ? ClampX(amPlan) : null;
            double? dxp = dmPlan >= 0 ? ClampX(dmPlan) : null;

            if (ax.HasValue && dx.HasValue && dx.Value > ax.Value)
                dc.DrawRectangle(BandBlue, null, new Rect(ax.Value, cy - 7, dx.Value - ax.Value, 14));

            if (delay != 0)
            {
                if (ax.HasValue && axp.HasValue && Math.Abs(ax.Value - axp.Value) > 0.5)
                    dc.DrawLine(penOrangeDash, new Point(axp.Value, cy), new Point(ax.Value, cy));
                if (dx.HasValue && dxp.HasValue && Math.Abs(dx.Value - dxp.Value) > 0.5)
                    dc.DrawLine(penOrangeDash, new Point(dxp.Value, cy), new Point(dx.Value, cy));
                if (axp.HasValue && axp != ax)
                    dc.DrawEllipse(null, penHollow, new Point(axp.Value, cy), 4.5, 4.5);
                if (dxp.HasValue && dxp != dx)
                    dc.DrawRectangle(null, penHollow, new Rect(dxp.Value - 4, cy - 4, 8, 8));
            }

            var penDot = new Pen(delay != 0 ? OrangeBrush : White, delay != 0 ? 2 : 1.5); penDot.Freeze();
            if (ax.HasValue) dc.DrawEllipse(BlueBrush, penDot, new Point(ax.Value, cy), 6.5, 6.5);
            if (dx.HasValue) dc.DrawRoundedRectangle(TealBrush, penDot, new Rect(dx.Value - 6.5, cy - 6.5, 13, 13), 2, 2);

            if (amPlan >= 0 && ax.HasValue)
            {
                double le = (delay != 0 && axp < ax) ? axp.Value : ax.Value;
                Brush tb = delay != 0 ? OrangeText : BlueDark;
                if (le - 50 < LeftPad)
                    Text(dc, t.Arrival!, ax.Value, cy - 15, 11, tb, TextAlignment.Center, FontWeights.Bold, scale);
                else
                    Text(dc, t.Arrival!, le - 10, cy, 11, tb, TextAlignment.Right, FontWeights.Bold, scale);
            }
            if (dmPlan >= 0 && dx.HasValue)
            {
                double re = (delay != 0 && dxp > dx) ? dxp.Value : dx.Value;
                Brush tb = delay != 0 ? OrangeText : TealDark;
                if (re + 50 > LeftPad + plotW)
                    Text(dc, t.Departure!, dx.Value, cy - 15, 11, tb, TextAlignment.Center, FontWeights.Bold, scale);
                else
                    Text(dc, t.Departure!, re + 10, cy, 11, tb, TextAlignment.Left, FontWeights.Bold, scale);
            }

            // 右栏状态
            if (!t.DelayKnown)
                Text(dc, "—", CanvasWidth - 56, cy, 12, FaintText, TextAlignment.Center, FontWeights.Normal, scale);
            else if (t.DelayMinutes > 0)
            {
                string txt = t.DelayMinutes >= 60 ? $"晚点{t.DelayMinutes / 60}h{t.DelayMinutes % 60}分" : $"晚点{t.DelayMinutes}分";
                Text(dc, txt, CanvasWidth - 56, cy, 11, OrangeBrush, TextAlignment.Center, FontWeights.Bold, scale);
            }
            else if (t.DelayMinutes < 0)
                Text(dc, $"早点{-t.DelayMinutes}分", CanvasWidth - 56, cy, 11, GreenText, TextAlignment.Center, FontWeights.Bold, scale);
            else
                Text(dc, "正点", CanvasWidth - 56, cy, 12, GreenText, TextAlignment.Center, FontWeights.Normal, scale);
        }

        if (list.Count == 0)
            Text(dc, "当前筛选条件下没有列车，请调整时间范围或筛选条件。", CanvasWidth / 2, TopPad + 60, 15, SubInk, TextAlignment.Center, FontWeights.Normal, scale);

        double footY = TopPad + Math.Max(1, list.Count) * rowH + 34;
        Text(dc, "说明：蓝圆及左数字为到达时刻，绿方块及右数字为发车时刻，浅蓝色带为在站停靠区间；晚点车空心符号为原计划时刻、橙色虚线连接晚点后预计时刻；“—”表示未查询到晚点信息。", 20, footY, 12, SubInk, TextAlignment.Left, FontWeights.Normal, scale);

        return visual;
    }

    private static SolidColorBrush Solid(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

    private static FormattedText MakeText(string text, double size, Brush brush, FontWeight weight, double scale)
    {
        return new FormattedText(text, CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Microsoft YaHei"), FontStyles.Normal, weight, FontStretches.Normal),
            size, brush, Math.Max(1.0, scale));
    }

    private static double MeasureWidth(string text, double size, FontWeight weight, double scale) =>
        MakeText(text, size, Ink, weight, scale).Width;

    private static void Text(DrawingContext dc, string text, double x, double centerY, double size, Brush brush, TextAlignment align, FontWeight weight, double scale)
    {
        if (string.IsNullOrEmpty(text)) return;
        var ft = MakeText(text, size, brush, weight, scale);
        double dx = align == TextAlignment.Center ? x - ft.Width / 2 : (align == TextAlignment.Right ? x - ft.Width : x);
        dc.DrawText(ft, new Point(dx, centerY - ft.Height / 2));
    }

    public static BitmapSource RenderToBitmap(DrawingVisual visual, double width, double height, double scale)
    {
        int pw = (int)Math.Ceiling(width * scale);
        int ph = (int)Math.Ceiling(height * scale);
        var rtb = new RenderTargetBitmap(pw, ph, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        rtb.Render(visual);
        rtb.Freeze();
        return rtb;
    }

    public static void SavePng(BitmapSource bitmap, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var fs = File.Create(path);
        encoder.Save(fs);
    }
}
