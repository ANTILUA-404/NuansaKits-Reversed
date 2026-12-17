using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace NkHost;

/// <summary>
/// Minimal SVG → GDI+ renderer used by `asset_render`. Covers the subset the
/// icon pipeline emits: paths with M/L/C/Q/Z, polygons, polylines, circles,
/// rects, strokes and flat fills. Enough for 512px icon previews, which is the
/// only consumer of `asset_render` in the UI.
/// </summary>
public static class SvgPreview
{
    public static void Draw(Graphics g, string svg, RectangleF box)
    {
        XDocument doc;
        try { doc = XDocument.Parse(svg); }
        catch { return; }
        var root = doc.Root;
        if (root == null) return;

        var vb = (string?)root.Attribute("viewBox") ?? "0 0 24 24";
        var parts = vb.Split(' ', ',');
        float vx = 0, vy = 0, vw = 24, vh = 24;
        if (parts.Length == 4)
        {
            float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out vx);
            float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out vy);
            float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out vw);
            float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out vh);
        }
        if (vw <= 0 || vh <= 0) { vw = 24; vh = 24; }

        var state = g.Save();
        g.TranslateTransform(box.X, box.Y);
        float scale = Math.Min(box.Width / vw, box.Height / vh);
        g.ScaleTransform(scale, scale);
        g.TranslateTransform(-vx, -vy);

        foreach (var el in root.Descendants())
        {
            var fill = (string?)el.Attribute("fill") ?? "none";
            var stroke = (string?)el.Attribute("stroke") ?? "none";
            var sw = ParseFloat((string?)el.Attribute("stroke-width"), 1f);
            using var pen = stroke != "none"
                ? new Pen(ParseColor(stroke), sw) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round }
                : null;
            using var brush = fill != "none" ? new SolidBrush(ParseColor(fill)) : null;

            switch (el.Name.LocalName)
            {
                case "path":
                {
                    var path = BuildPath((string?)el.Attribute("d") ?? "");
                    if (path.PointCount == 0) break;
                    if (brush != null) g.FillPath(brush, path);
                    if (pen != null) g.DrawPath(pen, path);
                    break;
                }
                case "polygon":
                case "polyline":
                {
                    var pts = ParsePoints((string?)el.Attribute("points") ?? "");
                    if (pts.Length < 2) break;
                    if (el.Name.LocalName == "polygon" && brush != null) g.FillPolygon(brush, pts);
                    if (pen != null) g.DrawLines(pen, pts);
                    break;
                }
                case "circle":
                {
                    float cx = ParseFloat((string?)el.Attribute("cx"), 0);
                    float cy = ParseFloat((string?)el.Attribute("cy"), 0);
                    float r = ParseFloat((string?)el.Attribute("r"), 0);
                    if (r <= 0) break;
                    if (brush != null) g.FillEllipse(brush, cx - r, cy - r, r * 2, r * 2);
                    if (pen != null) g.DrawEllipse(pen, cx - r, cy - r, r * 2, r * 2);
                    break;
                }
                case "rect":
                {
                    float x = ParseFloat((string?)el.Attribute("x"), 0);
                    float y = ParseFloat((string?)el.Attribute("y"), 0);
                    float w = ParseFloat((string?)el.Attribute("width"), 0);
                    float h = ParseFloat((string?)el.Attribute("height"), 0);
                    float rx = ParseFloat((string?)el.Attribute("rx"), 0);
                    if (w <= 0 || h <= 0) break;
                    if (brush != null) g.FillRectangle(brush, x, y, w, h);
                    if (pen != null) g.DrawRectangle(pen, x, y, w, h);
                    break;
                }
                case "line":
                {
                    if (pen == null) break;
                    g.DrawLine(pen,
                        ParseFloat((string?)el.Attribute("x1"), 0), ParseFloat((string?)el.Attribute("y1"), 0),
                        ParseFloat((string?)el.Attribute("x2"), 0), ParseFloat((string?)el.Attribute("y2"), 0));
                    break;
                }
            }
        }
        g.Restore(state);
    }

    static float ParseFloat(string? s, float fallback)
    {
        if (string.IsNullOrWhiteSpace(s)) return fallback;
        var clean = Regex.Replace(s, "[a-zA-Z%]", "");
        return float.TryParse(clean, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : fallback;
    }

    static Color ParseColor(string value)
    {
        value = value.Trim();
        if (value.StartsWith("#"))
        {
            var hex = value[1..];
            if (hex.Length == 3) hex = string.Concat(hex.Select(c => new string(c, 2)));
            if (hex.Length == 6 && int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
                return Color.FromArgb((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
            if (hex.Length == 8 && uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var argb))
                return Color.FromArgb((int)(argb >> 24), (int)((argb >> 16) & 0xFF), (int)((argb >> 8) & 0xFF), (int)(argb & 0xFF));
        }
        if (value.Equals("none", StringComparison.OrdinalIgnoreCase)) return Color.Transparent;
        if (value.Equals("currentColor", StringComparison.OrdinalIgnoreCase)) return Color.White;
        try { return Color.FromName(value); } catch { return Color.White; }
    }

    static PointF[] ParsePoints(string spec)
    {
        var nums = Regex.Matches(spec, "-?\\d*\\.?\\d+(?:e-?\\d+)?")
            .Select(m => float.Parse(m.Value, CultureInfo.InvariantCulture)).ToArray();
        var pts = new PointF[nums.Length / 2];
        for (int i = 0; i + 1 < nums.Length; i += 2) pts[i / 2] = new PointF(nums[i], nums[i + 1]);
        return pts;
    }

    /// <summary>Very small path parser: absolute/relative M, L, H, V, C, Q, Z.</summary>
    static GraphicsPath BuildPath(string d)
    {
        var path = new GraphicsPath();
        var tokens = Regex.Matches(d, "[MmLlHhVvCcQqZz]|-?\\d*\\.?\\d+(?:e-?\\d+)?")
            .Select(m => m.Value).ToList();
        int i = 0;
        char cmd = 'M';
        PointF cur = new(0, 0), start = new(0, 0);
        bool open = false;

        float Next() => float.Parse(tokens[i++], CultureInfo.InvariantCulture);

        while (i < tokens.Count)
        {
            if (tokens[i].Length == 1 && char.IsLetter(tokens[i][0]))
            {
                cmd = tokens[i][0];
                i++;
                if (cmd is 'z' or 'Z')
                {
                    if (open) { path.CloseFigure(); cur = start; open = false; }
                    continue;
                }
            }
            try
            {
                switch (char.ToUpperInvariant(cmd))
                {
                    case 'M':
                    {
                        var x = Next(); var y = Next();
                        if (cmd == 'm') { x += cur.X; y += cur.Y; }
                        cur = new PointF(x, y); start = cur;
                        if (!open) { path.StartFigure(); open = true; } else cur = new PointF(x, y);
                        cmd = cmd == 'm' ? 'l' : 'L';
                        break;
                    }
                    case 'L':
                    {
                        var x = Next(); var y = Next();
                        if (cmd == 'l') { x += cur.X; y += cur.Y; }
                        if (!open) { path.StartFigure(); open = true; }
                        path.AddLine(cur, new PointF(x, y));
                        cur = new PointF(x, y);
                        break;
                    }
                    case 'H':
                    {
                        var x = Next();
                        if (cmd == 'h') x += cur.X;
                        if (!open) { path.StartFigure(); open = true; }
                        path.AddLine(cur, new PointF(x, cur.Y));
                        cur = new PointF(x, cur.Y);
                        break;
                    }
                    case 'V':
                    {
                        var y = Next();
                        if (cmd == 'v') y += cur.Y;
                        if (!open) { path.StartFigure(); open = true; }
                        path.AddLine(cur, new PointF(cur.X, y));
                        cur = new PointF(cur.X, y);
                        break;
                    }
                    case 'C':
                    {
                        var x1 = Next(); var y1 = Next();
                        var x2 = Next(); var y2 = Next();
                        var x3 = Next(); var y3 = Next();
                        if (cmd == 'c')
                        {
                            x1 += cur.X; y1 += cur.Y; x2 += cur.X; y2 += cur.Y; x3 += cur.X; y3 += cur.Y;
                        }
                        if (!open) { path.StartFigure(); open = true; }
                        path.AddBezier(cur, new PointF(x1, y1), new PointF(x2, y2), new PointF(x3, y3));
                        cur = new PointF(x3, y3);
                        break;
                    }
                    case 'Q':
                    {
                        var x1 = Next(); var y1 = Next();
                        var x2 = Next(); var y2 = Next();
                        if (cmd == 'q') { x1 += cur.X; y1 += cur.Y; x2 += cur.X; y2 += cur.Y; }
                        if (!open) { path.StartFigure(); open = true; }
                        var c1 = new PointF(cur.X + 2f / 3f * (x1 - cur.X), cur.Y + 2f / 3f * (y1 - cur.Y));
                        var c2 = new PointF(x2 + 2f / 3f * (x1 - x2), y2 + 2f / 3f * (y1 - y2));
                        path.AddBezier(cur, c1, c2, new PointF(x2, y2));
                        cur = new PointF(x2, y2);
                        break;
                    }
                    default:
                        i++;
                        break;
                }
            }
            catch { break; }
        }
        return path;
    }
}
