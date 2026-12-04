using System.Drawing.Drawing2D;
using System.Drawing.Text;
using CodexUsageMonitor.Models;
using CodexUsageMonitor.Services;

namespace CodexUsageMonitor.UI;

internal static class AntigravityBarRenderer
{
    private const int CompactCellWidth = 110;
    private const int SystemCellWidth = 122;
    private const int InlineResetWidth = 34;
    private const int RowHeight = 22;
    private const int IconSlotWidth = 20;
    private const int ColumnGap = 6;

    internal enum ProviderBrand
    {
        ChatGpt,
        Gemini,
        Claude
    }

    private sealed record RowSpec(
        string Title,
        double? Percent,
        MetricSettings Settings,
        DateTimeOffset? ResetsAt,
        bool IsWeekly,
        bool ShowResetTime,
        PanelId? HitPanelId);

    private sealed record ColumnSpec(
        ProviderBrand? Brand,
        RowSpec? Top,
        RowSpec? Bottom,
        int CellWidth);

    internal static Size CalculateSize(AppSettings settings, float scale)
    {
        List<ColumnSpec> columns = BuildColumns(settings, null, null);
        if (columns.Count == 0 && !settings.ShowActivityPanel)
            return new Size(1, 1);

        int outerPad = S(2, scale);
        int rowHeight = S(RowHeight, scale);
        int rowGap = S(2, scale);
        int iconGap = S(1, scale);
        int iconSlot = S(IconSlotWidth, scale);
        int colGap = S(ColumnGap, scale);

        bool anyTop = columns.Any(c => c.Top is not null);
        bool anyBottom = columns.Any(c => c.Bottom is not null);
        int contentHeight = (anyTop && anyBottom)
            ? rowHeight * 2 + rowGap
            : rowHeight;

        int x = outerPad;
        for (int i = 0; i < columns.Count; i++)
        {
            if (i > 0)
                x += colGap;
            ColumnSpec col = columns[i];
            if (col.Brand is not null && settings.ShowProviderIcons)
                x += iconSlot + iconGap;
            x += S(col.CellWidth, scale);
        }

        if (settings.ShowActivityPanel)
        {
            if (columns.Count > 0)
                x += S(4, scale);
            x += S(12, scale);
        }

        return new Size(x + outerPad, contentHeight + outerPad * 2);
    }

    internal static void Draw(
        Graphics graphics,
        Size size,
        AppSettings settings,
        UsageSnapshot snapshot,
        SystemUsageSnapshot systemUsage,
        float scale,
        List<CompactBarRenderer.HitRegion>? regions,
        CodexActivityState activityState,
        bool activityPulseBright)
    {
        List<ColumnSpec> columns = BuildColumns(settings, snapshot, systemUsage);
        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        graphics.TextContrast = 0;

        DrawBackground(graphics, size, settings, scale);

        int outerPad = S(2, scale);
        int rowHeight = S(RowHeight, scale);
        int rowGap = S(2, scale);
        int iconSlot = S(IconSlotWidth, scale);
        int iconGap = S(1, scale);
        int colGap = S(ColumnGap, scale);

        bool anyTop = columns.Any(c => c.Top is not null);
        bool anyBottom = columns.Any(c => c.Bottom is not null);
        int totalHeight = (anyTop && anyBottom) ? rowHeight * 2 + rowGap : rowHeight;

        bool lightTheme = CompactBarTheme.IsLight(settings.ThemeVariant);
        Color foreground = CompactBarTheme.Foreground(settings.CodexPalette, settings.ThemeVariant);

        using var primaryFont = new Font("Segoe UI", 9.5f, FontStyle.Bold, GraphicsUnit.Point);
        using var resetFont = new Font("Segoe UI", 8.25f, FontStyle.Bold, GraphicsUnit.Point);
        int aiTitleWidth = Math.Max(S(21, scale), Math.Max(
            CompactBarRenderer.MeasureThemeTextWidth(graphics, "5H", primaryFont),
            CompactBarRenderer.MeasureThemeTextWidth(graphics, "WK", primaryFont)));
        int sysTitleWidth = Math.Max(S(29, scale), Math.Max(
            CompactBarRenderer.MeasureThemeTextWidth(graphics, "CPU", primaryFont),
            CompactBarRenderer.MeasureThemeTextWidth(graphics, "RAM", primaryFont)));

        int cursorX = outerPad;
        for (int i = 0; i < columns.Count; i++)
        {
            ColumnSpec col = columns[i];
            if (i > 0)
            {
                int dividerX = cursorX + colGap / 2;
                using var dividerPen = new Pen(Color.FromArgb(lightTheme ? 38 : 42, foreground), Math.Max(1f, scale));
                graphics.DrawLine(dividerPen, dividerX, outerPad + S(4, scale), dividerX, outerPad + totalHeight - S(4, scale));
                cursorX += colGap;
            }

            if (col.Brand is not null && settings.ShowProviderIcons)
            {
                var iconSlotBounds = new Rectangle(cursorX, outerPad, iconSlot, totalHeight);
                int iconSize = Math.Min(
                    Math.Max(S(12, scale), iconSlot - S(4, scale)),
                    Math.Max(S(12, scale), Math.Min(S(16, scale), totalHeight - S(4, scale))));
                var iconRect = new Rectangle(
                    iconSlotBounds.X + (iconSlotBounds.Width - iconSize) / 2,
                    iconSlotBounds.Y + (iconSlotBounds.Height - iconSize) / 2,
                    iconSize,
                    iconSize);
                DrawProviderBrandIcon(graphics, col.Brand.Value, iconRect, lightTheme);
                cursorX += iconSlot + iconGap;
            }

            int cellWidth = S(col.CellWidth, scale);
            int titleWidth = col.Brand is not null ? aiTitleWidth : sysTitleWidth;

            if (col.Top is not null)
            {
                var topRect = new Rectangle(cursorX, outerPad, cellWidth, rowHeight);
                DrawRow(graphics, topRect, col.Top, settings, primaryFont, resetFont, titleWidth, scale, regions);
            }

            if (col.Bottom is not null)
            {
                int bottomY = outerPad + (anyTop ? rowHeight + rowGap : 0);
                var bottomRect = new Rectangle(cursorX, bottomY, cellWidth, rowHeight);
                DrawRow(graphics, bottomRect, col.Bottom, settings, primaryFont, resetFont, titleWidth, scale, regions);
            }

            cursorX += cellWidth;
        }

        if (settings.ShowActivityPanel)
        {
            if (columns.Count > 0)
                cursorX += S(4, scale);
            var activityBounds = new Rectangle(cursorX, outerPad, S(12, scale), totalHeight);
            regions?.Add(new(PanelId.CodexActivity, CompactBarRenderer.Element.Panel, activityBounds));
            Rectangle dot = DrawActivityDot(graphics, activityBounds, settings, activityState, scale, activityPulseBright);
            regions?.Add(new(PanelId.CodexActivity, CompactBarRenderer.Element.ActivityDot, dot));
        }
    }

    private static List<ColumnSpec> BuildColumns(
        AppSettings settings,
        UsageSnapshot? snapshot,
        SystemUsageSnapshot? systemUsage)
    {
        double? QuotaPercent(QuotaWindow? window) => window is null
            ? null
            : settings.PercentageMode == PercentageMode.Remaining
                ? window.RemainingPercent
                : window.UsedPercent;

        var columns = new List<ColumnSpec>(4);
        AntigravityUsageSnapshot? agy = snapshot?.Antigravity;

        void AddProviderColumn(
            ProviderBrand brand,
            bool isCodex,
            QuotaWindow? fiveHourWindow,
            MetricSettings fiveHourSettings,
            PanelId? fiveHourPanelId,
            QuotaWindow? weeklyWindow,
            MetricSettings weeklySettings,
            PanelId? weeklyPanelId)
        {
            bool showReset = settings.ShouldShowInlineResetTime(isCodex);
            RowSpec? top = fiveHourSettings.Enabled
                ? new RowSpec("5H", QuotaPercent(fiveHourWindow), fiveHourSettings, fiveHourWindow?.ResetsAt, false, showReset, fiveHourPanelId)
                : null;
            RowSpec? bottom = weeklySettings.Enabled
                ? new RowSpec("WK", QuotaPercent(weeklyWindow), weeklySettings, weeklyWindow?.ResetsAt, true, showReset, weeklyPanelId)
                : null;
            if (top is null && bottom is null)
                return;

            int width = CompactCellWidth + (showReset ? InlineResetWidth : 0);
            columns.Add(new ColumnSpec(brand, top, bottom, width));
        }

        AddProviderColumn(
            ProviderBrand.ChatGpt, isCodex: true,
            snapshot?.FiveHour, settings.FiveHour, PanelId.FiveHour,
            snapshot?.Weekly, settings.Weekly, PanelId.Weekly);

        AddProviderColumn(
            ProviderBrand.Gemini, isCodex: false,
            agy?.GeminiFiveHour, settings.GeminiFiveHour, null,
            agy?.GeminiWeekly, settings.GeminiWeekly, null);

        AddProviderColumn(
            ProviderBrand.Claude, isCodex: false,
            agy?.ClaudeFiveHour, settings.ClaudeFiveHour, null,
            agy?.ClaudeWeekly, settings.ClaudeWeekly, null);

        RowSpec? cpuRow = settings.Cpu.Enabled
            ? new RowSpec("CPU", systemUsage?.CpuPercent, settings.Cpu, null, false, false, PanelId.Cpu)
            : null;
        RowSpec? memRow = settings.Memory.Enabled
            ? new RowSpec("RAM", systemUsage?.MemoryPercent, settings.Memory, null, false, false, PanelId.Memory)
            : null;
        if (cpuRow is not null || memRow is not null)
            columns.Add(new ColumnSpec(null, cpuRow, memRow, SystemCellWidth));

        return columns;
    }

    private static void DrawBackground(Graphics graphics, Size size, AppSettings settings, float scale)
    {
        Color configured = HexColor.ParseOrDefault(settings.BackgroundColor, Color.FromArgb(255, 22, 24, 28));
        int alpha = settings.TransparentBackground ? 1 : Math.Max(1, (int)configured.A);
        Rectangle area = new(0, 0, Math.Max(1, size.Width - 1), Math.Max(1, size.Height - 1));
        int radius = S(8, scale);
        using GraphicsPath backgroundPath = Rounded(area, radius);

        if (settings.CompactBarStyle == CompactBarStyle.Gradient)
        {
            Color left = HexColor.ParseOrDefault(settings.FiveHour.FillColor, Color.FromArgb(52, 130, 150));
            Color right = HexColor.ParseOrDefault(settings.ClaudeWeekly.FillColor, Color.FromArgb(90, 68, 170));
            bool lightTheme = CompactBarTheme.IsLight(settings.ThemeVariant);
            Color baseColor = lightTheme ? Color.FromArgb(244, 247, 250) : configured;
            using var gradient = new LinearGradientBrush(
                area,
                Color.FromArgb(alpha, Mix(left, baseColor, lightTheme ? 0.82f : 0.58f)),
                Color.FromArgb(alpha, Mix(right, baseColor, lightTheme ? 0.82f : 0.55f)),
                LinearGradientMode.Horizontal);
            graphics.FillPath(gradient, backgroundPath);
            return;
        }

        using (var background = new SolidBrush(Color.FromArgb(alpha, configured.R, configured.G, configured.B)))
            graphics.FillPath(background, backgroundPath);

        if (settings.CompactBarStyle == CompactBarStyle.NeonGlow && size.Width > 4 && size.Height > 4)
        {
            Color accent = HexColor.ParseOrDefault(settings.FiveHour.FillColor, Color.Cyan);
            using var border = new Pen(Color.FromArgb(170, accent), S(1, scale));
            graphics.DrawPath(border, backgroundPath);
        }
    }

    private static void DrawRow(
        Graphics graphics,
        Rectangle bounds,
        RowSpec row,
        AppSettings settings,
        Font primaryFont,
        Font resetFont,
        int maxTitleWidth,
        float scale,
        List<CompactBarRenderer.HitRegion>? regions)
    {
        if (row.HitPanelId is { } panelId)
            regions?.Add(new(panelId, CompactBarRenderer.Element.Panel, bounds));

        bool neon = settings.CompactBarStyle == CompactBarStyle.NeonGlow;
        bool labelBoxes = settings.CompactBarStyle == CompactBarStyle.LabelBoxes;
        Color fillColor = HexColor.ParseOrDefault(row.Settings.FillColor, Color.FromArgb(98, 214, 167));
        fillColor = Color.FromArgb(Math.Max(1, (int)fillColor.A), fillColor.R, fillColor.G, fillColor.B);
        Color trackColor = CompactBarTheme.Track(row.Settings.TrackColor, settings.CodexPalette, settings.ThemeVariant);
        Color baseForeground = CompactBarTheme.Foreground(settings.CodexPalette, settings.ThemeVariant);
        Color titleColor = HexColor.ParseOrDefault(row.Settings.LabelColor, neon || labelBoxes ? fillColor : baseForeground);
        Color percentColor = HexColor.ParseOrDefault(row.Settings.PercentColor, baseForeground);

        int measuredTitleWidth = CompactBarRenderer.MeasureThemeTextWidth(graphics, row.Title, primaryFont);
        int graphStartX = bounds.X + maxTitleWidth + (labelBoxes
            ? S(1, scale) + S(8, scale) + S(4, scale)
            : S(3, scale) + S(4, scale));
        int contentX;

        if (labelBoxes)
        {
            var labelRect = new Rectangle(
                bounds.X + S(1, scale),
                bounds.Y + S(1, scale),
                measuredTitleWidth + S(8, scale),
                bounds.Height - S(2, scale));
            using (var labelBg = new SolidBrush(Color.FromArgb(48, fillColor.R, fillColor.G, fillColor.B)))
            using (GraphicsPath labelPath = Rounded(labelRect, S(4, scale)))
                graphics.FillPath(labelBg, labelPath);
            DrawText(graphics, row.Title, primaryFont, labelRect, titleColor, StringAlignment.Center);
            contentX = Math.Max(labelRect.Right + S(4, scale), graphStartX);
        }
        else
        {
            contentX = bounds.X + S(3, scale);
            int titleWidth = measuredTitleWidth + S(4, scale);
            var titleRect = new Rectangle(contentX, bounds.Y, titleWidth, bounds.Height);
            DrawText(graphics, row.Title, primaryFont, titleRect, titleColor, StringAlignment.Near);
            contentX = Math.Max(contentX + titleWidth, graphStartX);
        }

        if (row.HitPanelId is { } labelPanelId)
            regions?.Add(new(labelPanelId, CompactBarRenderer.Element.Label, new Rectangle(bounds.X, bounds.Y, contentX - bounds.X, bounds.Height)));

        int resetSlotWidth = row.ShowResetTime ? S(InlineResetWidth, scale) : 0;
        int metricRight = bounds.Right - resetSlotWidth;
        if (row.ShowResetTime)
        {
            string resetText = row.ResetsAt is null
                ? "--"
                : "↻" + CompactBarRenderer.FormatResetTime(row.ResetsAt, row.IsWeekly, DateTimeOffset.Now);
            Color defaultResetColor = Color.FromArgb(row.ResetsAt is null ? 115 : 185, baseForeground);
            Color resetColor = HexColor.ParseOrDefault(row.Settings.ResetTimeColor, defaultResetColor);
            var resetRect = new Rectangle(metricRight + S(2, scale), bounds.Y,
                Math.Max(1, resetSlotWidth - S(3, scale)), bounds.Height);
            DrawText(graphics, resetText, resetFont, resetRect, resetColor, StringAlignment.Far);
            if (row.HitPanelId is { } resetPanelId)
                regions?.Add(new(resetPanelId, CompactBarRenderer.Element.ResetTime, resetRect));
        }

        string percentText = row.Percent is null ? "--%" : $"{Math.Round(row.Percent.Value):0}%";
        int valueWidth = CompactBarRenderer.MeasureThemeTextWidth(graphics, percentText, primaryFont) + S(4, scale);
        var valueRect = new Rectangle(metricRight - valueWidth, bounds.Y, valueWidth - S(2, scale), bounds.Height);
        if (row.Settings.Presentation != MetricPresentation.BarOnly)
        {
            DrawText(graphics, percentText, primaryFont, valueRect, percentColor, StringAlignment.Far);
            if (row.HitPanelId is { } pctPanelId)
                regions?.Add(new(pctPanelId, CompactBarRenderer.Element.Percent, valueRect));
        }

        if (row.Settings.Presentation != MetricPresentation.PercentOnly)
        {
            var track = new Rectangle(
                contentX,
                bounds.Y + (bounds.Height - S(6, scale)) / 2,
                Math.Max(S(8, scale), metricRight - contentX - valueWidth - S(3, scale)),
                S(6, scale));
            if (row.HitPanelId is { } barPanelId)
                regions?.Add(new(barPanelId, CompactBarRenderer.Element.Bar, new Rectangle(track.X, bounds.Y, track.Width, bounds.Height)));
            DrawTrack(graphics, track, row.Percent, trackColor, fillColor, neon, scale);
        }
    }

    private static Rectangle DrawActivityDot(
        Graphics graphics,
        Rectangle bounds,
        AppSettings settings,
        CodexActivityState state,
        float scale,
        bool activityPulseBright)
    {
        Color color = CompactBarRenderer.ActivityColor(settings, state, activityPulseBright);
        int diameter = Math.Max(S(6, scale), Math.Min(bounds.Width - S(2, scale), S(8, scale)));
        int travel = Math.Max(0, bounds.Height - diameter - S(2, scale));
        int y = bounds.Y + S(1, scale)
                + (int)Math.Round(travel * (100 - Math.Clamp(settings.ActivityDotPositionPercent, 0, 100)) / 100d);
        var dot = new Rectangle(bounds.X + (bounds.Width - diameter) / 2, y, diameter, diameter);
        SmoothingMode old = graphics.SmoothingMode;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        if (state == CodexActivityState.Unknown)
        {
            using var pen = new Pen(color, Math.Max(1, S(1, scale)));
            graphics.DrawEllipse(pen, dot);
        }
        else
        {
            using var brush = new SolidBrush(color);
            graphics.FillEllipse(brush, dot);
        }
        graphics.SmoothingMode = old;
        return dot;
    }

    private static void DrawTrack(
        Graphics graphics,
        Rectangle track,
        double? percent,
        Color trackColor,
        Color fillColor,
        bool glow,
        float scale)
    {
        using (var trackBrush = new SolidBrush(trackColor))
        using (GraphicsPath trackPath = Rounded(track, track.Height / 2))
            graphics.FillPath(trackBrush, trackPath);

        int fillWidth = percent is null
            ? 0
            : (int)Math.Round(track.Width * Math.Clamp(percent.Value, 0d, 100d) / 100d);
        if (fillWidth <= 0)
            return;

        var fill = new Rectangle(track.X, track.Y, Math.Min(track.Width, Math.Max(fillWidth, S(5, scale))), track.Height);
        if (glow)
        {
            var glowBounds = Rectangle.Inflate(fill, S(3, scale), S(3, scale));
            using var glowBrush = new SolidBrush(Color.FromArgb(42, fillColor.R, fillColor.G, fillColor.B));
            using GraphicsPath glowPath = Rounded(glowBounds, glowBounds.Height / 2);
            graphics.FillPath(glowBrush, glowPath);
        }
        using var fillBrush = new SolidBrush(fillColor);
        using GraphicsPath fillPath = Rounded(fill, fill.Height / 2);
        graphics.FillPath(fillBrush, fillPath);
    }

    internal static void DrawProviderBrandIcon(Graphics graphics, ProviderBrand brand, Rectangle bounds, bool lightTheme)
    {
        SmoothingMode prevSmoothing = graphics.SmoothingMode;
        PixelOffsetMode prevPixel = graphics.PixelOffsetMode;
        graphics.SmoothingMode = SmoothingMode.HighQuality;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;

        try
        {
            switch (brand)
            {
                case ProviderBrand.ChatGpt:
                    DrawChatGptIcon(graphics, bounds, lightTheme);
                    break;
                case ProviderBrand.Gemini:
                    DrawGeminiIcon(graphics, bounds);
                    break;
                case ProviderBrand.Claude:
                    DrawClaudeIcon(graphics, bounds, lightTheme);
                    break;
            }
        }
        finally
        {
            graphics.SmoothingMode = prevSmoothing;
            graphics.PixelOffsetMode = prevPixel;
        }
    }

    private static void DrawChatGptIcon(Graphics graphics, Rectangle bounds, bool lightTheme)
    {
        Color strokeColor = lightTheme
            ? Color.FromArgb(255, 16, 163, 127)
            : Color.FromArgb(255, 25, 195, 125);
        float cx = bounds.X + bounds.Width / 2f;
        float cy = bounds.Y + bounds.Height / 2f;
        float radius = Math.Min(bounds.Width, bounds.Height) * 0.46f;
        float penWidth = Math.Max(1.25f, radius * 0.22f);

        using var pen = new Pen(strokeColor, penWidth)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };

        float loopRadius = radius * 0.42f;
        float offsetDist = radius * 0.45f;
        for (int i = 0; i < 6; i++)
        {
            double angle = (i * 60d - 90d) * Math.PI / 180d;
            float px = cx + (float)(Math.Cos(angle) * offsetDist);
            float py = cy + (float)(Math.Sin(angle) * offsetDist);
            float startDeg = (float)(i * 60d - 145d);
            graphics.DrawArc(pen, px - loopRadius, py - loopRadius, loopRadius * 2f, loopRadius * 2f, startDeg, 215f);
        }

        float innerR = radius * 0.26f;
        var hex = new PointF[6];
        for (int i = 0; i < 6; i++)
        {
            double a = (i * 60d - 60d) * Math.PI / 180d;
            hex[i] = new PointF(cx + (float)(Math.Cos(a) * innerR), cy + (float)(Math.Sin(a) * innerR));
        }
        using var innerPen = new Pen(strokeColor, Math.Max(1.0f, penWidth * 0.78f)) { LineJoin = LineJoin.Round };
        graphics.DrawPolygon(innerPen, hex);
    }

    private static void DrawGeminiIcon(Graphics graphics, Rectangle bounds)
    {
        float cx = bounds.X + bounds.Width / 2f;
        float cy = bounds.Y + bounds.Height / 2f;
        float r = Math.Min(bounds.Width, bounds.Height) * 0.50f;
        float c = r * 0.28f;

        using var path = new GraphicsPath();
        var top = new PointF(cx, cy - r);
        var right = new PointF(cx + r, cy);
        var bottom = new PointF(cx, cy + r);
        var left = new PointF(cx - r, cy);

        path.AddBezier(top, new PointF(cx, cy - c), new PointF(cx + c, cy), right);
        path.AddBezier(right, new PointF(cx + c, cy), new PointF(cx, cy + c), bottom);
        path.AddBezier(bottom, new PointF(cx, cy + c), new PointF(cx - c, cy), left);
        path.AddBezier(left, new PointF(cx - c, cy), new PointF(cx, cy - c), top);
        path.CloseFigure();

        using var brush = new LinearGradientBrush(
            new PointF(bounds.Left, bounds.Top),
            new PointF(bounds.Right, bounds.Bottom),
            Color.FromArgb(255, 66, 133, 244),
            Color.FromArgb(255, 168, 112, 248));
        brush.InterpolationColors = new ColorBlend
        {
            Colors =
            [
                Color.FromArgb(255, 56, 160, 255),
                Color.FromArgb(255, 110, 128, 252),
                Color.FromArgb(255, 178, 108, 246)
            ],
            Positions = [0f, 0.52f, 1f]
        };
        graphics.FillPath(brush, path);
    }

    private static void DrawClaudeIcon(Graphics graphics, Rectangle bounds, bool lightTheme)
    {
        Color color = lightTheme
            ? Color.FromArgb(255, 217, 119, 87)
            : Color.FromArgb(255, 232, 131, 96);
        float cx = bounds.X + bounds.Width / 2f;
        float cy = bounds.Y + bounds.Height / 2f;
        float r = Math.Min(bounds.Width, bounds.Height) * 0.48f;
        float penWidth = Math.Max(1.3f, r * 0.25f);

        using var pen = new Pen(color, penWidth)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };

        const int rayCount = 10;
        for (int i = 0; i < rayCount; i++)
        {
            double angle = (i * (360d / rayCount) - 82d) * Math.PI / 180d;
            float len = i % 2 == 0 ? r : r * 0.78f;
            float x1 = cx + (float)(Math.Cos(angle) * (r * 0.12f));
            float y1 = cy + (float)(Math.Sin(angle) * (r * 0.12f));
            float x2 = cx + (float)(Math.Cos(angle) * len);
            float y2 = cy + (float)(Math.Sin(angle) * len);
            graphics.DrawLine(pen, x1, y1, x2, y2);
        }

        float coreR = r * 0.22f;
        using var brush = new SolidBrush(color);
        graphics.FillEllipse(brush, cx - coreR, cy - coreR, coreR * 2f, coreR * 2f);
    }

    private static void DrawText(Graphics graphics, string text, Font font, Rectangle bounds, Color color, StringAlignment alignment)
    {
        using var brush = new SolidBrush(color);
        using var format = (StringFormat)StringFormat.GenericTypographic.Clone();
        format.Alignment = alignment;
        format.LineAlignment = StringAlignment.Center;
        format.FormatFlags |= StringFormatFlags.NoWrap;
        graphics.DrawString(text, font, brush, bounds, format);
    }

    private static Color Mix(Color first, Color second, float secondWeight)
    {
        float weight = Math.Clamp(secondWeight, 0f, 1f);
        return Color.FromArgb(
            (int)Math.Round(first.R * (1f - weight) + second.R * weight),
            (int)Math.Round(first.G * (1f - weight) + second.G * weight),
            (int)Math.Round(first.B * (1f - weight) + second.B * weight));
    }

    private static GraphicsPath Rounded(Rectangle rectangle, int requestedRadius)
    {
        int radius = Math.Max(1, Math.Min(requestedRadius, Math.Min(rectangle.Width, rectangle.Height) / 2));
        int diameter = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(rectangle.X, rectangle.Y, diameter, diameter, 180, 90);
        path.AddArc(rectangle.Right - diameter, rectangle.Y, diameter, diameter, 270, 90);
        path.AddArc(rectangle.Right - diameter, rectangle.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(rectangle.X, rectangle.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static int S(int value, float scale) => Math.Max(1, (int)Math.Round(value * scale));
}
