using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace IsvsMcp
{
    public sealed class GrayImage
    {
        public int Width, Height;
        public byte[] Px;
        public bool WasColor;
        public string Format;
        /// <summary>The colour planes of a colour image, when loaded with keepColor (the bench's colour tools); else null.</summary>
        public byte[] R, G, B;

        public byte At(int x, int y) { return Px[y * Width + x]; }
    }

    public sealed class Overlay
    {
        public string Type;   // circle | annulus | rect | line | point | text
        public double X, Y, W, H, R, R2, X2, Y2;
        public string Label;
        public Color Color = Color.Lime;
    }

    public static class ImageTools
    {
        public static readonly string[] Extensions = { ".bmp", ".jpg", ".jpeg", ".png", ".tif", ".tiff", ".gif" };

        public static bool IsImage(string path)
        {
            return Extensions.Contains(Path.GetExtension(path).ToLowerInvariant());
        }

        private static Bitmap Open(string path)
        {
            // Load through a copy so the file is not locked while the server runs.
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var tmp = Image.FromStream(fs, false, false))
                return new Bitmap(tmp);
        }

        public static GrayImage LoadGray(string path)
        {
            return LoadGray(path, false);
        }

        /// <summary>The image in grey levels; with <paramref name="keepColor"/>, a colour image keeps its R, G and B planes too.</summary>
        public static GrayImage LoadGray(string path, bool keepColor)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var img = Image.FromStream(fs, false, false))
            {
                var bmp = img as Bitmap ?? new Bitmap(img);
                var g = new GrayImage { Width = bmp.Width, Height = bmp.Height, Px = new byte[bmp.Width * bmp.Height], Format = bmp.PixelFormat.ToString() };
                var rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
                if (bmp.PixelFormat == PixelFormat.Format8bppIndexed)
                {
                    var pal = bmp.Palette.Entries;
                    var lut = new byte[256];
                    bool gray = true;
                    for (int k = 0; k < 256; k++)
                    {
                        if (k < pal.Length)
                        {
                            var c = pal[k];
                            lut[k] = (byte)Math.Round(0.299 * c.R + 0.587 * c.G + 0.114 * c.B);
                            if (c.R != c.G || c.G != c.B) gray = false;
                        }
                        else lut[k] = (byte)k;
                    }
                    g.WasColor = !gray;
                    bool planes = keepColor && !gray;
                    if (planes) { g.R = new byte[g.Px.Length]; g.G = new byte[g.Px.Length]; g.B = new byte[g.Px.Length]; }
                    var data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format8bppIndexed);
                    try
                    {
                        var row = new byte[data.Stride];
                        for (int y = 0; y < bmp.Height; y++)
                        {
                            Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), row, 0, data.Stride);
                            int o = y * bmp.Width;
                            for (int x = 0; x < bmp.Width; x++)
                            {
                                g.Px[o + x] = lut[row[x]];
                                if (planes && row[x] < pal.Length) { var c = pal[row[x]]; g.R[o + x] = c.R; g.G[o + x] = c.G; g.B[o + x] = c.B; }
                            }
                        }
                    }
                    finally { bmp.UnlockBits(data); }
                }
                else
                {
                    var data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                    try
                    {
                        var row = new byte[data.Stride];
                        bool color = false;
                        if (keepColor) { g.R = new byte[g.Px.Length]; g.G = new byte[g.Px.Length]; g.B = new byte[g.Px.Length]; }
                        for (int y = 0; y < bmp.Height; y++)
                        {
                            Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), row, 0, data.Stride);
                            int o = y * bmp.Width;
                            for (int x = 0; x < bmp.Width; x++)
                            {
                                byte b = row[x * 4], gg = row[x * 4 + 1], r = row[x * 4 + 2];
                                if (!color && (b != gg || gg != r)) color = true;
                                g.Px[o + x] = (byte)((299 * r + 587 * gg + 114 * b + 500) / 1000);
                                if (keepColor) { g.R[o + x] = r; g.G[o + x] = gg; g.B[o + x] = b; }
                            }
                        }
                        g.WasColor = color;
                        if (!color) g.R = g.G = g.B = null;
                    }
                    finally { bmp.UnlockBits(data); }
                }
                if (!ReferenceEquals(bmp, img)) bmp.Dispose();
                return g;
            }
        }

        // ------------------------------------------------------------------ rendering

        public static byte[] Render(string path, Rectangle? crop, int maxDim, double maxZoom, bool stretch,
            List<Overlay> overlays, string format, out string mime, out int outW, out int outH, out double scale, out Size source)
        {
            using (var src = Open(path))
            {
                source = src.Size;
                var r = crop.HasValue ? Rectangle.Intersect(crop.Value, new Rectangle(0, 0, src.Width, src.Height)) : new Rectangle(0, 0, src.Width, src.Height);
                if (r.Width <= 0 || r.Height <= 0) throw new ToolException("Crop region is outside the image (" + src.Width + "x" + src.Height + ").");
                scale = Math.Min((double)maxDim / Math.Max(r.Width, r.Height), maxZoom);
                outW = Math.Max(1, (int)Math.Round(r.Width * scale));
                outH = Math.Max(1, (int)Math.Round(r.Height * scale));
                using (var dst = new Bitmap(outW, outH, PixelFormat.Format24bppRgb))
                {
                    using (var g = Graphics.FromImage(dst))
                    {
                        g.InterpolationMode = scale >= 1.5 ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = PixelOffsetMode.Half;
                        g.DrawImage(src, new Rectangle(0, 0, outW, outH), r, GraphicsUnit.Pixel);
                    }
                    if (stretch) Stretch(dst);
                    if (overlays != null && overlays.Count > 0) DrawOverlays(dst, overlays, r.X, r.Y, scale);
                    using (var ms = new MemoryStream())
                    {
                        if (string.Equals(format, "png", StringComparison.OrdinalIgnoreCase))
                        {
                            dst.Save(ms, ImageFormat.Png);
                            mime = "image/png";
                        }
                        else
                        {
                            var codec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
                            var ep = new EncoderParameters(1);
                            ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 88L);
                            dst.Save(ms, codec, ep);
                            mime = "image/jpeg";
                        }
                        return ms.ToArray();
                    }
                }
            }
        }

        private static void Stretch(Bitmap bmp)
        {
            var rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
            var data = bmp.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format24bppRgb);
            try
            {
                int n = data.Stride * bmp.Height;
                var buf = new byte[n];
                Marshal.Copy(data.Scan0, buf, 0, n);
                var hist = new int[256];
                for (int y = 0; y < bmp.Height; y++)
                    for (int x = 0; x < bmp.Width; x++)
                    {
                        int o = y * data.Stride + x * 3;
                        hist[(buf[o] + buf[o + 1] + buf[o + 2]) / 3]++;
                    }
                int total = bmp.Width * bmp.Height;
                int lo = Percentile(hist, total, 0.01), hi = Percentile(hist, total, 0.99);
                if (hi <= lo) return;
                var lut = new byte[256];
                for (int k = 0; k < 256; k++) lut[k] = (byte)Math.Max(0, Math.Min(255, (k - lo) * 255.0 / (hi - lo)));
                for (int y = 0; y < bmp.Height; y++)
                    for (int x = 0; x < bmp.Width * 3; x++)
                    {
                        int o = y * data.Stride + x;
                        buf[o] = lut[buf[o]];
                    }
                Marshal.Copy(buf, 0, data.Scan0, n);
            }
            finally { bmp.UnlockBits(data); }
        }

        private static void DrawOverlays(Bitmap bmp, List<Overlay> overlays, int ox, int oy, double s)
        {
            using (var g = Graphics.FromImage(bmp))
            using (var font = new Font("Segoe UI", Math.Max(9f, (float)(Math.Min(bmp.Width, bmp.Height) / 60.0)), FontStyle.Bold, GraphicsUnit.Pixel))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                foreach (var ov in overlays)
                {
                    using (var pen = new Pen(ov.Color, 2f))
                    using (var brush = new SolidBrush(ov.Color))
                    {
                        Func<double, float> X = v => (float)((v - ox) * s);
                        Func<double, float> Y = v => (float)((v - oy) * s);
                        Func<double, float> L = v => (float)(v * s);
                        float lx = X(ov.X), ly = Y(ov.Y);
                        switch ((ov.Type ?? "").ToLowerInvariant())
                        {
                            case "circle":
                                g.DrawEllipse(pen, X(ov.X - ov.R), Y(ov.Y - ov.R), L(2 * ov.R), L(2 * ov.R));
                                ly = Y(ov.Y - ov.R) - font.Height;
                                break;
                            case "annulus":
                                g.DrawEllipse(pen, X(ov.X - ov.R), Y(ov.Y - ov.R), L(2 * ov.R), L(2 * ov.R));
                                g.DrawEllipse(pen, X(ov.X - ov.R2), Y(ov.Y - ov.R2), L(2 * ov.R2), L(2 * ov.R2));
                                ly = Y(ov.Y - Math.Max(ov.R, ov.R2)) - font.Height;
                                break;
                            case "rect":
                                g.DrawRectangle(pen, X(ov.X), Y(ov.Y), L(ov.W), L(ov.H));
                                ly = Y(ov.Y) - font.Height;
                                break;
                            case "line":
                                g.DrawLine(pen, X(ov.X), Y(ov.Y), X(ov.X2), Y(ov.Y2));
                                break;
                            case "point":
                                g.DrawLine(pen, X(ov.X) - 6, Y(ov.Y), X(ov.X) + 6, Y(ov.Y));
                                g.DrawLine(pen, X(ov.X), Y(ov.Y) - 6, X(ov.X), Y(ov.Y) + 6);
                                break;
                        }
                        if (!string.IsNullOrEmpty(ov.Label))
                        {
                            var size = g.MeasureString(ov.Label, font);
                            using (var bg = new SolidBrush(Color.FromArgb(160, 0, 0, 0)))
                                g.FillRectangle(bg, lx, ly, size.Width, size.Height);
                            g.DrawString(ov.Label, font, brush, lx, ly);
                        }
                    }
                }
            }
        }

        public static Color ParseColor(string s, Color fallback)
        {
            if (string.IsNullOrWhiteSpace(s)) return fallback;
            s = s.Trim();
            try
            {
                if (s.StartsWith("#")) s = s.Substring(1);
                if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s.Substring(2);
                int v;
                if (s.Length == 6 && int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v))
                    return Color.FromArgb(255, (v >> 16) & 255, (v >> 8) & 255, v & 255);
                var named = Color.FromName(s);
                return named.IsKnownColor ? named : fallback;
            }
            catch (Exception) { return fallback; }
        }

        // ------------------------------------------------------------------ statistics

        public static int Percentile(int[] hist, long total, double p)
        {
            long target = (long)Math.Ceiling(total * p), acc = 0;
            for (int k = 0; k < hist.Length; k++) { acc += hist[k]; if (acc >= target && acc > 0) return k; }
            return hist.Length - 1;
        }

        public static int Otsu(int[] hist)
        {
            long total = hist.Sum(h => (long)h);
            if (total == 0) return 128;
            double sum = 0;
            for (int k = 0; k < 256; k++) sum += k * (double)hist[k];
            double sumB = 0, best = -1;
            long wB = 0;
            int t = 128;
            for (int k = 0; k < 256; k++)
            {
                wB += hist[k];
                if (wB == 0) continue;
                long wF = total - wB;
                if (wF == 0) break;
                sumB += k * (double)hist[k];
                double mB = sumB / wB, mF = (sum - sumB) / wF;
                double between = (double)wB * wF * (mB - mF) * (mB - mF);
                if (between > best) { best = between; t = k; }
            }
            return t;
        }

        /// <summary>Statistics of pixels inside a region (whole image when region is null).
        /// Region: {type:"rect",x,y,w,h} | {type:"circle",cx,cy,r} | {type:"annulus",cx,cy,r1,r2}.</summary>
        public static JsonObject RegionStats(GrayImage g, JsonObject region)
        {
            var hist = new int[256];
            long n = 0;
            double sum = 0, sum2 = 0;
            ForEachPixel(g, region, (x, y, v) => { hist[v]++; n++; sum += v; sum2 += (double)v * v; });
            if (n == 0) throw new ToolException("Region contains no pixels inside the image.");
            double mean = sum / n, sd = Math.Sqrt(Math.Max(0, sum2 / n - mean * mean));
            var o = new JsonObject();
            o["pixels"] = n;
            o["mean"] = Math.Round(mean, 2);
            o["stdDev"] = Math.Round(sd, 2);
            o["min"] = Percentile(hist, n, 0);
            o["p1"] = Percentile(hist, n, 0.01);
            o["p5"] = Percentile(hist, n, 0.05);
            o["p25"] = Percentile(hist, n, 0.25);
            o["median"] = Percentile(hist, n, 0.5);
            o["p75"] = Percentile(hist, n, 0.75);
            o["p95"] = Percentile(hist, n, 0.95);
            o["p99"] = Percentile(hist, n, 0.99);
            o["max"] = Percentile(hist, n, 1.0);
            o["otsuThreshold"] = Otsu(hist);
            var bins = new List<object>();
            for (int b = 0; b < 16; b++)
            {
                long c = 0;
                for (int k = b * 16; k < b * 16 + 16; k++) c += hist[k];
                bins.Add(Math.Round(100.0 * c / n, 1));
            }
            o["histogramPct16Bins"] = bins;
            return o;
        }

        public static void ForEachPixel(GrayImage g, JsonObject region, Action<int, int, byte> fn)
        {
            string type = region == null ? "all" : (region.Str("type") ?? "rect").ToLowerInvariant();
            if (type == "all" || type == "image")
            {
                for (int y = 0; y < g.Height; y++)
                    for (int x = 0; x < g.Width; x++) fn(x, y, g.Px[y * g.Width + x]);
                return;
            }
            if (type == "rect")
            {
                int x0 = Clamp((int)region.Num("x"), 0, g.Width), y0 = Clamp((int)region.Num("y"), 0, g.Height);
                int x1 = Clamp((int)(region.Num("x") + region.Num("w", g.Width)), 0, g.Width);
                int y1 = Clamp((int)(region.Num("y") + region.Num("h", g.Height)), 0, g.Height);
                for (int y = y0; y < y1; y++)
                    for (int x = x0; x < x1; x++) fn(x, y, g.Px[y * g.Width + x]);
                return;
            }
            double cx = region.Num("cx"), cy = region.Num("cy");
            double rIn = type == "annulus" ? region.Num("r1") : 0;
            double rOut = type == "annulus" ? region.Num("r2") : region.Num("r");
            if (rOut < rIn) { var t = rOut; rOut = rIn; rIn = t; }
            int ya = Clamp((int)Math.Floor(cy - rOut), 0, g.Height), yb = Clamp((int)Math.Ceiling(cy + rOut) + 1, 0, g.Height);
            int xa = Clamp((int)Math.Floor(cx - rOut), 0, g.Width), xb = Clamp((int)Math.Ceiling(cx + rOut) + 1, 0, g.Width);
            double ri2 = rIn * rIn, ro2 = rOut * rOut;
            for (int y = ya; y < yb; y++)
                for (int x = xa; x < xb; x++)
                {
                    double dx = x - cx, dy = y - cy, d2 = dx * dx + dy * dy;
                    if (d2 <= ro2 && d2 >= ri2) fn(x, y, g.Px[y * g.Width + x]);
                }
        }

        public static int Clamp(int v, int lo, int hi) { return v < lo ? lo : (v > hi ? hi : v); }

        /// <summary>Mean brightness over a grid of bands: shows vignetting / illumination fall-off.
        /// With minLevel &gt;= 0 only pixels at or above that grey level count (e.g. only the lit
        /// coating/part, ignoring dark background), which isolates illumination fall-off on the part.</summary>
        public static string Bands(GrayImage g, int nx, int ny, int minLevel)
        {
            nx = Clamp(nx, 1, 64); ny = Clamp(ny, 1, 64);
            var sums = new double[ny, nx];
            var counts = new long[ny, nx];
            var colSum = new double[nx]; var colCnt = new long[nx];
            var rowSum = new double[ny]; var rowCnt = new long[ny];
            for (int y = 0; y < g.Height; y++)
            {
                int by = Math.Min(ny - 1, y * ny / g.Height);
                int o = y * g.Width;
                for (int x = 0; x < g.Width; x++)
                {
                    byte v = g.Px[o + x];
                    if (v < minLevel) continue;
                    int bx = Math.Min(nx - 1, x * nx / g.Width);
                    sums[by, bx] += v;
                    counts[by, bx]++;
                }
            }
            var sb = new System.Text.StringBuilder();
            sb.AppendLine(minLevel > 0
                ? "Mean grey of pixels >= " + minLevel + " (foreground only) per band; '-' = no foreground pixels. Count of such pixels in brackets."
                : "Mean grey per band (all pixels).");
            sb.Append("row\\col");
            for (int bx = 0; bx < nx; bx++) sb.Append(string.Format(CultureInfo.InvariantCulture, " {0,7}", "x" + (bx * g.Width / nx)));
            sb.AppendLine();
            for (int by = 0; by < ny; by++)
            {
                sb.Append(string.Format(CultureInfo.InvariantCulture, "y{0,-6}", by * g.Height / ny));
                for (int bx = 0; bx < nx; bx++)
                {
                    sb.Append(counts[by, bx] == 0 ? "       -" : string.Format(CultureInfo.InvariantCulture, " {0,7:0.0}", sums[by, bx] / counts[by, bx]));
                    colSum[bx] += sums[by, bx]; colCnt[bx] += counts[by, bx];
                    rowSum[by] += sums[by, bx]; rowCnt[by] += counts[by, bx];
                }
                sb.AppendLine();
            }
            var cols = Enumerable.Range(0, nx).Where(b => colCnt[b] > 0).Select(b => colSum[b] / colCnt[b]).ToList();
            var rows = Enumerable.Range(0, ny).Where(b => rowCnt[b] > 0).Select(b => rowSum[b] / rowCnt[b]).ToList();
            sb.Append("column means:");
            for (int bx = 0; bx < nx; bx++) sb.Append(colCnt[bx] == 0 ? " -" : string.Format(CultureInfo.InvariantCulture, " {0:0.0}", colSum[bx] / colCnt[bx]));
            sb.AppendLine();
            sb.Append("row means:   ");
            for (int by = 0; by < ny; by++) sb.Append(rowCnt[by] == 0 ? " -" : string.Format(CultureInfo.InvariantCulture, " {0:0.0}", rowSum[by] / rowCnt[by]));
            sb.AppendLine();
            if (cols.Count > 1) sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "left↔right fall-off: {0:0.0}% (darkest column band is {1:0.0}% of brightest)", 100 * (cols.Max() - cols.Min()) / cols.Max(), 100 * cols.Min() / cols.Max()));
            if (rows.Count > 1) sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "top↔bottom fall-off: {0:0.0}% (darkest row band is {1:0.0}% of brightest)", 100 * (rows.Max() - rows.Min()) / rows.Max(), 100 * rows.Min() / rows.Max()));
            return sb.ToString().TrimEnd();
        }

        /// <summary>Mean/min/max brightness per radius ring around a centre.</summary>
        public static List<object> Radial(GrayImage g, double cx, double cy, double r0, double r1, double step)
        {
            if (step <= 0) step = Math.Max(1, (r1 - r0) / 60);
            int nb = Math.Max(1, (int)Math.Ceiling((r1 - r0) / step));
            var sum = new double[nb];
            var cnt = new long[nb];
            var mn = Enumerable.Repeat(255, nb).ToArray();
            var mx = new int[nb];
            var region = Json.Obj("type", "annulus", "cx", cx, "cy", cy, "r1", r0, "r2", r1);
            ForEachPixel(g, region, (x, y, v) =>
            {
                double d = Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                int b = (int)((d - r0) / step);
                if (b < 0 || b >= nb) return;
                sum[b] += v; cnt[b]++;
                if (v < mn[b]) mn[b] = v;
                if (v > mx[b]) mx[b] = v;
            });
            var list = new List<object>();
            for (int b = 0; b < nb; b++)
            {
                if (cnt[b] == 0) continue;
                list.Add(Json.Obj("r", Math.Round(r0 + (b + 0.5) * step, 1), "mean", Math.Round(sum[b] / cnt[b], 1), "min", mn[b], "max", mx[b]));
            }
            return list;
        }

        /// <summary>Per-angular-sector statistics inside an annulus. Angle 0 = +X (right), increasing clockwise in image coordinates.</summary>
        public static JsonObject Sectors(GrayImage g, double cx, double cy, double r1, double r2, int n, int threshold)
        {
            n = Clamp(n, 1, 360);
            var hists = new int[n][];
            for (int k = 0; k < n; k++) hists[k] = new int[256];
            var all = new int[256];
            var region = Json.Obj("type", "annulus", "cx", cx, "cy", cy, "r1", r1, "r2", r2);
            ForEachPixel(g, region, (x, y, v) =>
            {
                double a = Math.Atan2(y - cy, x - cx) * 180 / Math.PI;
                if (a < 0) a += 360;
                int s = Math.Min(n - 1, (int)(a * n / 360));
                hists[s][v]++;
                all[v]++;
            });
            int thr = threshold >= 0 ? threshold : Otsu(all);
            var sectors = new List<object>();
            double worst = double.MaxValue;
            for (int s = 0; s < n; s++)
            {
                long c = hists[s].Sum(h => (long)h);
                if (c == 0) continue;
                double mean = 0;
                long above = 0;
                for (int v = 0; v < 256; v++) { mean += v * (double)hists[s][v]; if (v >= thr) above += hists[s][v]; }
                mean /= c;
                double pct = 100.0 * above / c;
                worst = Math.Min(worst, pct);
                sectors.Add(Json.Obj(
                    "fromDeg", Math.Round(360.0 * s / n, 1), "toDeg", Math.Round(360.0 * (s + 1) / n, 1),
                    "mean", Math.Round(mean, 1), "p10", Percentile(hists[s], c, 0.10), "p90", Percentile(hists[s], c, 0.90),
                    "pctAboveThreshold", Math.Round(pct, 1)));
            }
            var o = new JsonObject();
            o["threshold"] = thr;
            o["thresholdSource"] = threshold >= 0 ? "given" : "otsu";
            o["worstSectorPctAbove"] = worst == double.MaxValue ? 0 : Math.Round(worst, 1);
            o["sectors"] = sectors;
            return o;
        }

        /// <summary>
        /// Per-part angular sector measurement that mirrors an In-Sight array of
        /// ExtractHistogram(img, X, Y, k*360/n, x0, -h/2, w, h, 0, 0, 0, 0) regions: a w×h rectangle that starts
        /// x0 pixels from the part centre and is rotated to angle k*360/n (clockwise, image Y down).
        /// For each sector the metric is the grey level exceeded by `tailPct` percent of its pixels
        /// (= HistTailPercentage(hist, tailPct)). Returns one row per part.
        /// </summary>
        public static List<JsonObject> PartSectors(GrayImage g, IList<double[]> centers, int n, double x0, double w, double h, double tailPct)
        {
            var rows = new List<JsonObject>();
            double icx = g.Width / 2.0, icy = g.Height / 2.0, dmax = Math.Sqrt(icx * icx + icy * icy);
            foreach (var c in centers)
            {
                double cx = c[0], cy = c[1];
                var levels = new List<object>();
                var vals = new double[n];
                bool inside = true;
                for (int k = 0; k < n; k++)
                {
                    double th = 2 * Math.PI * k / n, ct = Math.Cos(th), st = Math.Sin(th);
                    var hist = new int[256];
                    long cnt = 0;
                    double reach = Math.Sqrt((x0 + w) * (x0 + w) + h * h / 4) + 1;
                    int xa = (int)Math.Floor(cx - reach), xb = (int)Math.Ceiling(cx + reach), ya = (int)Math.Floor(cy - reach), yb = (int)Math.Ceiling(cy + reach);
                    if (xa < 0 || ya < 0 || xb >= g.Width || yb >= g.Height) inside = false;
                    for (int y = Math.Max(0, ya); y <= Math.Min(g.Height - 1, yb); y++)
                        for (int x = Math.Max(0, xa); x <= Math.Min(g.Width - 1, xb); x++)
                        {
                            double dx = x - cx, dy = y - cy;
                            double u = dx * ct + dy * st, v = -dx * st + dy * ct;
                            if (u < x0 || u > x0 + w || v < -h / 2 || v > h / 2) continue;
                            hist[g.Px[y * g.Width + x]]++;
                            cnt++;
                        }
                    vals[k] = cnt == 0 ? 0 : Percentile(hist, cnt, 1 - tailPct / 100.0);
                    levels.Add(vals[k]);
                }
                double max = vals.Max(), min = vals.Min();
                int argmin = Array.IndexOf(vals, min);
                double radialDeg = Math.Atan2(cy - icy, cx - icx) * 180 / Math.PI;
                if (radialDeg < 0) radialDeg += 360;
                double minDeg = 360.0 * argmin / n;
                double rel = Math.Abs(((minDeg - radialDeg) % 360 + 540) % 360 - 180); // 0 = weakest side faces away from image centre
                var o = new JsonObject();
                o["cx"] = Math.Round(cx, 1);
                o["cy"] = Math.Round(cy, 1);
                o["distFromCentrePct"] = Math.Round(100 * Math.Sqrt((cx - icx) * (cx - icx) + (cy - icy) * (cy - icy)) / dmax, 1);
                o["levels"] = levels;
                o["max"] = max;
                o["min"] = min;
                o["minOverMax"] = max > 0 ? Math.Round(min / max, 3) : 0;
                o["weakestSectorDeg"] = minDeg;
                o["weakestVsOutwardDeg"] = Math.Round(rel, 0);
                o["fullyInside"] = inside;
                rows.Add(o);
            }
            return rows;
        }

        /// <summary>
        /// Finds ring-shaped parts (e.g. the UV ring of every can in a tray): on a 4x-reduced copy, each position is
        /// scored by how much brighter a thin circle of radius ~ringRadius is than the circles just inside and outside
        /// it (medians over 32 directions, so glare streaks inside a can do not count), normalised by brightness so
        /// dim parts at the edge of the light score like bright ones. Peaks are kept at least minSpacing apart and each
        /// centre is refined by a circle fit at full resolution. Returns [x, y, fittedRadius, score] per ring.
        /// </summary>
        public static List<double[]> FindRings(GrayImage g, double ringRadius, double minSpacing, double minScore)
        {
            const int f = 4;
            int w = g.Width / f, h = g.Height / f;
            var small = new float[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int s = 0;
                    for (int yy = 0; yy < f; yy++)
                    {
                        int o = (y * f + yy) * g.Width + x * f;
                        for (int xx = 0; xx < f; xx++) s += g.Px[o + xx];
                    }
                    small[y * w + x] = s / (float)(f * f);
                }
            double r = ringRadius / f;
            const int dirs = 32;
            var offRing = new int[3][]; var offIn = new int[dirs]; var offOut = new int[dirs];
            for (int k = 0; k < 3; k++) offRing[k] = new int[dirs];
            for (int a = 0; a < dirs; a++)
            {
                double t = 2 * Math.PI * a / dirs, c = Math.Cos(t), sn = Math.Sin(t);
                for (int k = 0; k < 3; k++)
                {
                    double rr = r - 1 + k;
                    offRing[k][a] = (int)Math.Round(rr * sn) * w + (int)Math.Round(rr * c);
                }
                offIn[a] = (int)Math.Round(r * 0.7 * sn) * w + (int)Math.Round(r * 0.7 * c);
                offOut[a] = (int)Math.Round(r * 1.3 * sn) * w + (int)Math.Round(r * 1.3 * c);
            }
            int m = (int)Math.Ceiling(r * 1.3) + 2;
            var score = new float[w * h];
            var ring = new float[dirs]; var inn = new float[dirs]; var outv = new float[dirs];
            for (int y = m; y < h - m; y++)
                for (int x = m; x < w - m; x++)
                {
                    int p = y * w + x;
                    for (int a = 0; a < dirs; a++)
                    {
                        float best = small[p + offRing[0][a]];
                        float v1 = small[p + offRing[1][a]], v2 = small[p + offRing[2][a]];
                        if (v1 > best) best = v1;
                        if (v2 > best) best = v2;
                        ring[a] = best; inn[a] = small[p + offIn[a]]; outv[a] = small[p + offOut[a]];
                    }
                    float rm = Median(ring), im = Median(inn), om = Median(outv);
                    float bg = Math.Max(im, om);
                    score[p] = (rm - bg) / (rm + 10f);
                }
            // peaks: local maxima above minScore, at least minSpacing apart (strongest first)
            int sp = Math.Max(2, (int)(minSpacing / f));
            var cands = new List<int>();
            for (int y = m; y < h - m; y++)
                for (int x = m; x < w - m; x++)
                {
                    int p = y * w + x;
                    float v = score[p];
                    if (v < minScore) continue;
                    bool max = true;
                    for (int dy = -2; dy <= 2 && max; dy++)
                        for (int dx = -2; dx <= 2; dx++)
                            if ((dx != 0 || dy != 0) && score[p + dy * w + dx] > v) { max = false; break; }
                    if (max) cands.Add(p);
                }
            cands.Sort((a, b) => score[b].CompareTo(score[a]));
            var kept = new List<int>();
            foreach (var p in cands)
            {
                int px = p % w, py = p / w;
                if (kept.Any(q => Math.Abs(q % w - px) < sp && Math.Abs(q / w - py) < sp && (q % w - px) * (q % w - px) + (q / w - py) * (q / w - py) < sp * sp)) continue;
                kept.Add(p);
            }
            var rings = new List<double[]>();
            foreach (var p in kept)
            {
                double cx = (p % w + 0.5) * f, cy = (p / w + 0.5) * f;
                var fit = RefineRingCentre(g, cx, cy, ringRadius * 0.75, ringRadius * 1.3);
                bool ok = fit[3] > 0 && Math.Abs(fit[0] - cx) < ringRadius * 0.5 && Math.Abs(fit[1] - cy) < ringRadius * 0.5;
                // A real part keeps its centre and radius under the circle fit; a gap between neighbours (where
                // several rims make a ring-like pattern) does not.
                if (ok && Math.Abs(fit[2] - ringRadius) > ringRadius * 0.15) continue;
                rings.Add(new[] { ok ? fit[0] : cx, ok ? fit[1] : cy, ok ? fit[2] : ringRadius, Math.Round(score[p], 3) });
            }
            return rings.OrderBy(q => Math.Round(q[1] / (minSpacing * 0.6))).ThenBy(q => q[0]).ToList();
        }

        private static float Median(float[] v)
        {
            var c = (float[])v.Clone();
            Array.Sort(c);
            return c[c.Length / 2];
        }

        /// <summary>
        /// Simulates a ring-coverage inspection exactly as the spreadsheet does it: cans whose centre lies within
        /// edgeMargin of the search region (regionLeft, regionTop)-(regionRight, regionBottom) are EDGE (not judged); every other can
        /// gets 8 slice levels (HistTailPercentage tailPct of a 30x60 box 72-102 px out); brightest below lowLight =
        /// LOW LIGHT (too dim to judge), otherwise dimmest/brightest below failPct = FAIL, otherwise PASS.
        /// </summary>
        public static JsonObject SimulateRingInspection(GrayImage g, IList<double[]> cans, double regionLeft, double regionTop, double regionRight, double regionBottom,
            double edgeMargin, double tailPct, double failPct, double lowLight, double sliceStart = 72, double sliceDepth = 30)
        {
            var rows = new List<object>();
            int pass = 0, fail = 0, low = 0, edge = 0;
            Func<double[], bool> judged = c => c[0] >= regionLeft + edgeMargin && c[0] <= regionRight - edgeMargin && c[1] >= regionTop + edgeMargin && c[1] <= regionBottom - edgeMargin;
            var inZone = cans.Where(judged).ToList();
            var measured = PartSectors(g, inZone, 8, sliceStart, sliceDepth, 60, tailPct);
            int mi = 0;
            foreach (var c in cans)
            {
                var o = new JsonObject();
                o["x"] = Math.Round(c[0], 1); o["y"] = Math.Round(c[1], 1);
                bool zone = judged(c);
                if (c[0] < regionLeft || c[1] < regionTop || c[0] > regionRight || c[1] > regionBottom) continue;   // outside the search region: not found by the job
                if (!zone) { o["result"] = "EDGE"; edge++; rows.Add(o); continue; }
                var mr = measured[mi++];
                double max = mr.Num("max"), min = mr.Num("min"), pct = max > 0 ? Math.Round(100 * min / max) : 0;
                o["levels"] = mr["levels"]; o["brightest"] = max; o["dimmestPct"] = pct; o["weakSide"] = mr["weakestSectorDeg"];
                // too dim to judge first (never FAIL a can that is simply under-lit), then the gap test
                string res = max < lowLight ? "LOW LIGHT" : pct < failPct ? "FAIL" : "PASS";
                if (res == "FAIL") fail++; else if (res == "LOW LIGHT") low++; else pass++;
                o["result"] = res;
                rows.Add(o);
            }
            var s = new JsonObject();
            s["found"] = rows.Count; s["inspected"] = pass + fail + low; s["pass"] = pass; s["fail"] = fail; s["lowLight"] = low; s["edge"] = edge;
            s["cans"] = rows;
            return s;
        }

        /// <summary>Refines a ring centre: along 72 rays finds the brightest point between rMin and rMax,
        /// keeps the confident peaks and least-squares fits a circle (Kåsa). Two iterations.
        /// Returns {cx, cy, r, points} or the input centre when too few peaks are found.</summary>
        public static double[] RefineRingCentre(GrayImage g, double cx, double cy, double rMin, double rMax)
        {
            double r = (rMin + rMax) / 2;
            int used = 0;
            for (int iter = 0; iter < 3; iter++)
            {
                var xs = new List<double>(); var ys = new List<double>(); var peaks = new List<int>();
                for (int a = 0; a < 72; a++)
                {
                    double th = a * Math.PI / 36, ct = Math.Cos(th), st = Math.Sin(th);
                    int best = -1; double bestR = 0;
                    for (double rr = rMin; rr <= rMax; rr += 0.5)
                    {
                        int x = (int)Math.Round(cx + rr * ct), y = (int)Math.Round(cy + rr * st);
                        if (x < 0 || y < 0 || x >= g.Width || y >= g.Height) break;
                        int v = g.Px[y * g.Width + x];
                        if (v > best) { best = v; bestR = rr; }
                    }
                    if (best < 0) continue;
                    xs.Add(cx + bestR * ct); ys.Add(cy + bestR * st); peaks.Add(best);
                }
                if (peaks.Count < 12) return new[] { cx, cy, r, 0 };
                // keep the brighter half of the peaks (confident rim points; dim gaps are ignored)
                var order = Enumerable.Range(0, peaks.Count).OrderByDescending(k => peaks[k]).Take(Math.Max(12, peaks.Count / 2)).ToList();
                double sx = 0, sy = 0, sxx = 0, syy = 0, sxy = 0, sxz = 0, syz = 0, sz = 0; int n = order.Count;
                foreach (var k in order)
                {
                    double x = xs[k], y = ys[k], z = x * x + y * y;
                    sx += x; sy += y; sxx += x * x; syy += y * y; sxy += x * y; sxz += x * z; syz += y * z; sz += z;
                }
                // Solve [sxx sxy sx; sxy syy sy; sx sy n] [A B C]' = [-sxz -syz -sz]'
                var m = new double[,] { { sxx, sxy, sx, -sxz }, { sxy, syy, sy, -syz }, { sx, sy, n, -sz } };
                for (int col = 0; col < 3; col++)
                {
                    int piv = col;
                    for (int row = col + 1; row < 3; row++) if (Math.Abs(m[row, col]) > Math.Abs(m[piv, col])) piv = row;
                    for (int j = 0; j < 4; j++) { var t = m[col, j]; m[col, j] = m[piv, j]; m[piv, j] = t; }
                    if (Math.Abs(m[col, col]) < 1e-9) return new[] { cx, cy, r, 0 };
                    for (int row = 0; row < 3; row++)
                    {
                        if (row == col) continue;
                        double f = m[row, col] / m[col, col];
                        for (int j = col; j < 4; j++) m[row, j] -= f * m[col, j];
                    }
                }
                double A = m[0, 3] / m[0, 0], B = m[1, 3] / m[1, 1], C = m[2, 3] / m[2, 2];
                double ncx = -A / 2, ncy = -B / 2, nr = Math.Sqrt(Math.Max(0, ncx * ncx + ncy * ncy - C));
                if (double.IsNaN(nr) || Math.Abs(ncx - cx) > rMax || Math.Abs(ncy - cy) > rMax) return new[] { cx, cy, r, 0 };
                cx = ncx; cy = ncy; r = nr; used = n;
            }
            return new[] { cx, cy, r, used };
        }

        /// <summary>Connected bright (or dark) regions on a downsampled copy. Coordinates are full-resolution pixels.</summary>
        public static JsonObject Blobs(GrayImage g, int threshold, bool dark, int minArea, int maxBlobs)
        {
            int f = Math.Max(1, (int)Math.Ceiling(Math.Max(g.Width, g.Height) / 1024.0));
            int w = g.Width / f, h = g.Height / f;
            var small = new byte[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int s = 0;
                    for (int yy = 0; yy < f; yy++)
                    {
                        int o = (y * f + yy) * g.Width + x * f;
                        for (int xx = 0; xx < f; xx++) s += g.Px[o + xx];
                    }
                    small[y * w + x] = (byte)(s / (f * f));
                }
            var hist = new int[256];
            foreach (var v in small) hist[v]++;
            int thr = threshold >= 0 ? threshold : Otsu(hist);
            var label = new int[w * h];
            var blobs = new List<JsonObject>();
            var queue = new Queue<int>();
            int next = 0;
            for (int i0 = 0; i0 < w * h; i0++)
            {
                bool fg = dark ? small[i0] < thr : small[i0] >= thr;
                if (!fg || label[i0] != 0) continue;
                next++;
                label[i0] = next;
                queue.Enqueue(i0);
                long area = 0; double sx = 0, sy = 0, sv = 0;
                int minX = int.MaxValue, minY = int.MaxValue, maxX = 0, maxY = 0;
                while (queue.Count > 0)
                {
                    int p = queue.Dequeue();
                    int px = p % w, py = p / w;
                    area++; sx += px; sy += py; sv += small[p];
                    if (px < minX) minX = px; if (px > maxX) maxX = px;
                    if (py < minY) minY = py; if (py > maxY) maxY = py;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = px + dx, ny = py + dy;
                            if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                            int q = ny * w + nx;
                            if (label[q] != 0) continue;
                            bool qf = dark ? small[q] < thr : small[q] >= thr;
                            if (!qf) continue;
                            label[q] = next;
                            queue.Enqueue(q);
                        }
                }
                long fullArea = area * f * f;
                if (fullArea < minArea) continue;
                int bw = (maxX - minX + 1) * f, bh = (maxY - minY + 1) * f;
                var b = Json.Obj(
                    "cx", Math.Round((sx / area + 0.5) * f, 1), "cy", Math.Round((sy / area + 0.5) * f, 1),
                    "area", fullArea, "x", minX * f, "y", minY * f, "w", bw, "h", bh,
                    "meanIntensity", Math.Round(sv / area, 1),
                    "fillRatio", Math.Round((double)fullArea / Math.Max(1, (long)bw * bh), 3),
                    "approxDiameter", Math.Round((bw + bh) / 2.0, 1),
                    "touchesEdge", minX == 0 || minY == 0 || maxX == w - 1 || maxY == h - 1);
                blobs.Add(b);
            }
            var top = blobs.OrderByDescending(b => Json.AsDouble(b["area"])).Take(maxBlobs)
                .OrderBy(b => Json.AsDouble(b["cy"])).ThenBy(b => Json.AsDouble(b["cx"])).Cast<object>().ToList();
            var o2 = new JsonObject();
            o2["threshold"] = thr;
            o2["thresholdSource"] = threshold >= 0 ? "given" : "otsu";
            o2["polarity"] = dark ? "dark" : "bright";
            o2["downsample"] = f;
            o2["blobCount"] = blobs.Count;
            o2["blobs"] = top;
            o2["note"] = "fillRatio near 0.785 = solid disc; much lower = ring/annulus (hollow centre). Ring centre = (cx, cy).";
            return o2;
        }
    }
}
