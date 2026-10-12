using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace IsvsMcp
{
    /// <summary>
    /// Renders designed spreadsheet cells the way the In-Sight spreadsheet shows them (cell fills, text colour,
    /// bold/italic, alignment, number formats, text running into empty neighbours, EditInt spinners), so a layout
    /// can be reviewed and fixed before anything is pasted into Vision Suite. Formulas show the function they call
    /// (results only exist once the job runs on a camera or emulator).
    /// </summary>
    public static class SheetPreview
    {
        const int RowH = 22, ColW = 96, ColAW = 78, HeadW = 34, HeadH = 20;

        sealed class Look
        {
            public Color? Back, Fore;
            public bool Bold, Italic;
            public float Size = 9;
            public string Align;
            public string NumFmt;
        }

        static Look Parse(string css)
        {
            var l = new Look();
            if (string.IsNullOrEmpty(css)) return l;
            Func<string, Color?> col = name =>
            {
                var m = Regex.Match(css, @"(?<![-\w])" + name + @"\s*:\s*rgba?\((\d+),\s*(\d+),\s*(\d+)");
                return m.Success ? Color.FromArgb(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value)) : (Color?)null;
            };
            l.Back = col("background-color");
            l.Fore = col("color");
            var f = Regex.Match(css, @"font\s*:\s*([^;]+);");
            if (f.Success)
            {
                var v = f.Groups[1].Value;
                l.Bold = v.Contains("bold"); l.Italic = v.Contains("italic");
                var sz = Regex.Match(v, @"(\d+(\.\d+)?)pt");
                if (sz.Success) l.Size = float.Parse(sz.Groups[1].Value, CultureInfo.InvariantCulture);
            }
            var a = Regex.Match(css, @"text-align\s*:\s*(\w+)");
            if (a.Success) l.Align = a.Groups[1].Value;
            var n = Regex.Match(css, "number-format\\s*:\\s*\"([^\"]*)\"");
            if (n.Success) l.NumFmt = n.Groups[1].Value;
            return l;
        }

        static string Shown(Cell c, Look look, out bool isFormula)
        {
            isFormula = false;
            var e = c.Expression ?? "";
            if (e.Length == 0) return "";
            if (e.StartsWith("'")) return e.Substring(1);
            var st = c.State as JsonObject;
            if (e.StartsWith("EditInt", StringComparison.OrdinalIgnoreCase) && st != null && st.Has("value")) return Json.AsString(st["value"]);
            double num;
            if (double.TryParse(e, NumberStyles.Float, CultureInfo.InvariantCulture, out num))
            {
                if (look.NumFmt == "0.") return num.ToString("0", CultureInfo.InvariantCulture);
                if (look.NumFmt != null && look.NumFmt.StartsWith("0.")) return num.ToString(look.NumFmt.Replace("0.", "0."), CultureInfo.InvariantCulture);
                return num.ToString("0.000", CultureInfo.InvariantCulture);
            }
            isFormula = true;
            var fn = Formula.FunctionNames(e).FirstOrDefault();
            return "ƒ " + (fn ?? Cell.Clip(e, 14));
        }

        public static byte[] Render(Sheet sheet, int row0, int row1, int col0, int col1, int maxWidth)
        {
            var byAddr = sheet.Cells.ToDictionary(c => c.Address, StringComparer.OrdinalIgnoreCase);
            Func<int, int> colX = c => HeadW + (c == 0 ? 0 : ColAW + (c - 1) * ColW) - (col0 == 0 ? 0 : ColAW + (col0 - 1) * ColW);
            Func<int, int> colW = c => c == 0 ? ColAW : ColW;
            int width = colX(col1) + colW(col1) + 1, height = HeadH + (row1 - row0 + 1) * RowH + 1;
            using (var bmp = new Bitmap(width, height, PixelFormat.Format24bppRgb))
            using (var g = Graphics.FromImage(bmp))
            {
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                g.Clear(Color.White);
                var gridPen = new Pen(Color.FromArgb(212, 212, 212));
                var headBrush = new SolidBrush(Color.FromArgb(235, 235, 235));
                using (var hf = new Font("Arial", 8.5f))
                {
                    g.FillRectangle(headBrush, 0, 0, width, HeadH);
                    g.FillRectangle(headBrush, 0, 0, HeadW, height);
                    for (int c = col0; c <= col1; c++)
                        g.DrawString(((char)('A' + c)).ToString(), hf, Brushes.DimGray, new RectangleF(colX(c), 3, colW(c), HeadH), new StringFormat { Alignment = StringAlignment.Center });
                    for (int r = row0; r <= row1; r++)
                        g.DrawString(r.ToString(CultureInfo.InvariantCulture), hf, Brushes.DimGray, new RectangleF(0, HeadH + (r - row0) * RowH + 4, HeadW - 3, RowH), new StringFormat { Alignment = StringAlignment.Far });
                }
                // backgrounds and grid
                for (int r = row0; r <= row1; r++)
                    for (int c = col0; c <= col1; c++)
                    {
                        var rect = new Rectangle(colX(c), HeadH + (r - row0) * RowH, colW(c), RowH);
                        Cell cell;
                        if (byAddr.TryGetValue(CellAddr.Format(c, r), out cell))
                        {
                            var look = Parse(cell.Style);
                            if (look.Back.HasValue) using (var b = new SolidBrush(look.Back.Value)) g.FillRectangle(b, rect);
                        }
                        g.DrawRectangle(gridPen, rect);
                    }
                // contents (left-aligned text runs on into empty neighbours, as in the In-Sight spreadsheet)
                for (int r = row0; r <= row1; r++)
                    for (int c = col0; c <= col1; c++)
                    {
                        Cell cell;
                        if (!byAddr.TryGetValue(CellAddr.Format(c, r), out cell) || cell.Expression.Length == 0) continue;
                        var look = Parse(cell.Style);
                        bool isFormula;
                        var text = Shown(cell, look, out isFormula);
                        int y = HeadH + (r - row0) * RowH;
                        int x = colX(c), w = colW(c);
                        bool left = look.Align == null || look.Align == "left";
                        if (left && cell.IsText)
                            for (int n = c + 1; n <= 25; n++)
                            {
                                Cell nb;
                                if (byAddr.TryGetValue(CellAddr.Format(n, r), out nb) && nb.Expression.Length > 0) break;
                                if (n <= col1) w += colW(n); else w += ColW;
                            }
                        var style = (look.Bold ? FontStyle.Bold : FontStyle.Regular) | (look.Italic || isFormula ? FontStyle.Italic : FontStyle.Regular);
                        using (var font = new Font("Arial", look.Size * 0.96f, style))
                        using (var brush = new SolidBrush(isFormula ? Color.FromArgb(110, 110, 110) : (look.Fore ?? Color.FromArgb(20, 20, 140))))
                        {
                            var fmt = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.None, FormatFlags = StringFormatFlags.NoWrap };
                            fmt.Alignment = look.Align == "center" ? StringAlignment.Center : look.Align == "right" ? StringAlignment.Far : StringAlignment.Near;
                            if (cell.Expression.StartsWith("EditInt", StringComparison.OrdinalIgnoreCase))
                                g.DrawRectangle(Pens.SteelBlue, x + 3, y + 3, colW(c) - 7, RowH - 6);
                            var clip = g.Clip;
                            g.SetClip(new Rectangle(x + 1, y + 1, Math.Min(w, width - x) - 2, RowH - 2));
                            g.DrawString(text, font, brush, new RectangleF(x + 3, y, w - 6, RowH), fmt);
                            g.Clip = clip;
                        }
                    }
                var outBmp = bmp;
                Bitmap scaled = null;
                if (bmp.Width > maxWidth)
                {
                    double s = (double)maxWidth / bmp.Width;
                    scaled = new Bitmap(maxWidth, (int)(bmp.Height * s), PixelFormat.Format24bppRgb);
                    using (var g2 = Graphics.FromImage(scaled))
                    {
                        g2.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g2.DrawImage(bmp, 0, 0, scaled.Width, scaled.Height);
                    }
                    outBmp = scaled;
                }
                using (var ms = new MemoryStream())
                {
                    outBmp.Save(ms, ImageFormat.Png);
                    if (scaled != null) scaled.Dispose();
                    return ms.ToArray();
                }
            }
        }
    }
}
