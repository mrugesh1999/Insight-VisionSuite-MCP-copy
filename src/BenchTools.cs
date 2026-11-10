using System;
using System.Collections.Generic;
using System.Linq;

namespace IsvsMcp
{
    /// <summary>
    /// The bench's own versions of the Cognex tools the user's jobs use most: PatMax RedLine (train and find), DetectBlobs
    /// and BoundingRectangle, FindLine and FindCircle, Filter, and the geometry fits. Each follows the argument order of
    /// the In-Sight 26.2 spreadsheet function (function-catalog card) and the conventions measured in Vision Suite
    /// (function-notes card: a region's arrow is its X axis, angles clockwise on screen, X, Y the origin corner). The
    /// algorithms are the bench's own, so their numbers are approximate: a Vision Suite recording of the same cell always
    /// wins, and the bench reports how close its version came where there is one.
    /// </summary>
    public static partial class Bench
    {
        // ================================================================= regions on a grid

        /// <summary>A region read on its own grid: cell (u, v) holds the grey level at image point O + (u+0.5) U + (v+0.5) V.
        /// A rectangle is sampled along its own axes (rotated); an annulus, circle or composite on the image's pixels inside it.</summary>
        internal sealed class Grid
        {
            public int W, H;
            public byte[] V;
            public bool[] In;
            public double Ox, Oy, Ux, Uy, Vx, Vy;
            /// <summary>Image coordinates of a point given in grid units (a cell's centre is u + 0.5, v + 0.5).</summary>
            public double X(double u, double v) { return Ox + u * Ux + v * Vx; }
            public double Y(double u, double v) { return Oy + u * Uy + v * Vy; }
        }

        internal static GrayImage ImageOf(BVal v)
        {
            return v != null && v.Kind == BKind.Struct ? v.Obj.Image : null;
        }

        /// <summary>A tool's region: the External Region when one is given, else the fixture and the region numbers.</summary>
        static BStruct ToolRegion(BVal[] av, int fixAt, int regAt, bool curve, int extAt)
        {
            if (extAt >= 0 && extAt < av.Length && av[extAt].Kind == BKind.Struct && av[extAt].Obj.Type != "Image") return av[extAt].Obj;
            return Place(new BStruct
            {
                Type = "Region", X = Arg(av, regAt, 0), Y = Arg(av, regAt + 1, 0), W = Arg(av, regAt + 2, 0), H = Arg(av, regAt + 3, 0),
                Angle = Arg(av, regAt + 4, 0), Curve = curve ? Arg(av, regAt + 5, 0) : 0
            }, FixtureOf(av, fixAt));
        }

        static bool InsideAny(BStruct r, double x, double y)
        {
            if (r.Type != "Composite") return Inside(r, x, y);
            bool inside = false;
            foreach (var s in r.Shapes) if (Inside(s.Value, x, y)) inside = s.Key;
            return inside;
        }

        static double[] BoundsAny(BStruct r)
        {
            if (r.Type != "Composite") return Bounds(r);
            var b = new[] { double.MaxValue, double.MaxValue, double.MinValue, double.MinValue };
            foreach (var s in r.Shapes.Where(s => s.Key))
            {
                var c = Bounds(s.Value);
                b[0] = Math.Min(b[0], c[0]); b[1] = Math.Min(b[1], c[1]); b[2] = Math.Max(b[2], c[2]); b[3] = Math.Max(b[3], c[3]);
            }
            return b;
        }

        /// <summary>A tool's pixels: a straight region in its own frame (X along Width), any other shape (a circle, an
        /// annulus, a composite, a bent region) as the pixels of its bounding box that lie inside it.</summary>
        internal static Grid GridOf(GrayImage g, BStruct r)
        {
            if (r.Type == "Region" && !IsCurved(r))
            {
                int w = Math.Max(0, (int)Math.Round(r.W)), h = Math.Max(0, (int)Math.Round(r.H));
                double t = Rad(r.Angle), cos = Math.Cos(t), sin = Math.Sin(t);
                var gr = new Grid { W = w, H = h, Ox = r.X, Oy = r.Y, Ux = cos, Uy = sin, Vx = -sin, Vy = cos, V = new byte[w * h], In = new bool[w * h] };
                bool straight = Math.Abs(sin) < 1e-12 && cos > 0 && Math.Abs(r.X - Math.Round(r.X)) < 1e-9 && Math.Abs(r.Y - Math.Round(r.Y)) < 1e-9;
                int x0 = (int)Math.Round(r.X), y0 = (int)Math.Round(r.Y);
                for (int v = 0; v < h; v++)
                    for (int u = 0; u < w; u++)
                    {
                        int k = v * w + u;
                        if (straight)
                        {
                            int x = x0 + u, y = y0 + v;
                            if (x < 0 || y < 0 || x >= g.Width || y >= g.Height) continue;
                            gr.V[k] = g.Px[y * g.Width + x];
                            gr.In[k] = true;
                            continue;
                        }
                        int level = Bilinear(g, gr.X(u + 0.5, v + 0.5) - 0.5, gr.Y(u + 0.5, v + 0.5) - 0.5);
                        if (level < 0) continue;
                        gr.V[k] = (byte)level;
                        gr.In[k] = true;
                    }
                return gr;
            }
            var b = BoundsAny(r);
            int bx0 = Math.Max(0, (int)Math.Floor(b[0])), by0 = Math.Max(0, (int)Math.Floor(b[1]));
            int bx1 = Math.Min(g.Width - 1, (int)Math.Ceiling(b[2])), by1 = Math.Min(g.Height - 1, (int)Math.Ceiling(b[3]));
            int gw = Math.Max(0, bx1 - bx0 + 1), gh = Math.Max(0, by1 - by0 + 1);
            var grid = new Grid { W = gw, H = gh, Ox = bx0, Oy = by0, Ux = 1, Uy = 0, Vx = 0, Vy = 1, V = new byte[gw * gh], In = new bool[gw * gh] };
            for (int y = 0; y < gh; y++)
                for (int x = 0; x < gw; x++)
                {
                    if (!InsideAny(r, bx0 + x + 0.5, by0 + y + 0.5)) continue;
                    grid.V[y * gw + x] = g.Px[(by0 + y) * g.Width + bx0 + x];
                    grid.In[y * gw + x] = true;
                }
            return grid;
        }

        static int OtsuOf(Grid gr)
        {
            var hist = new int[256];
            for (int k = 0; k < gr.V.Length; k++) if (gr.In[k]) hist[gr.V[k]]++;
            return ImageTools.Otsu(hist) + 1;
        }

        /// <summary>An image reduced by f (box average), (Width / f) x (Height / f).</summary>
        internal static float[] Reduce(GrayImage g, int f)
        {
            int w = g.Width / f, h = g.Height / f;
            var r = new float[w * h];
            if (f == 1) { for (int k = 0; k < r.Length; k++) r[k] = g.Px[k]; return r; }
            float inv = 1f / (f * f);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int s = 0;
                    for (int yy = 0; yy < f; yy++)
                    {
                        int o = (y * f + yy) * g.Width + x * f;
                        for (int xx = 0; xx < f; xx++) s += g.Px[o + xx];
                    }
                    r[y * w + x] = s * inv;
                }
            return r;
        }

        // ================================================================= PatMax RedLine stand-in

        /// <summary>
        /// A trained pattern: the grey levels of the training region on the training image, relative to the pattern's
        /// origin (the region's centre plus the origin offset), with a normalised template per pyramid level.
        /// </summary>
        internal sealed class BenchPattern
        {
            public float[] Dx, Dy, Val;
            public double W, H, Radius, Angle;
            public string From;
            readonly Dictionary<int, Level> levels = new Dictionary<int, Level>();

            internal sealed class Level
            {
                public float[] Bx, By, T;
                public int N;
                public double Radius;
            }

            /// <summary>The template at reduction f: samples binned to the reduced grid, zero mean, unit norm (at most
            /// 6,000 bins, an even subset beyond that).</summary>
            public Level At(int f)
            {
                Level l;
                lock (levels) if (levels.TryGetValue(f, out l)) return l;
                var sum = new Dictionary<long, double[]>();
                for (int k = 0; k < Val.Length; k++)
                {
                    long bx = (long)Math.Round(Dx[k] / f), by = (long)Math.Round(Dy[k] / f);
                    long key = (bx + 100000) * 200001 + (by + 100000);
                    double[] a;
                    if (!sum.TryGetValue(key, out a)) { a = new double[] { bx, by, 0, 0 }; sum[key] = a; }
                    a[2] += Val[k]; a[3]++;
                }
                double need = f == 1 ? 1 : 0.4 * f * f;
                var bins = sum.Values.Where(a => a[3] >= need).ToList();
                if (bins.Count > 6000)
                {
                    double step = bins.Count / 6000.0;
                    bins = Enumerable.Range(0, 6000).Select(i => bins[(int)(i * step)]).ToList();
                }
                l = new Level { N = bins.Count, Bx = new float[bins.Count], By = new float[bins.Count], T = new float[bins.Count] };
                double mean = bins.Count == 0 ? 0 : bins.Average(a => a[2] / a[3]), ss = 0;
                for (int i = 0; i < bins.Count; i++)
                {
                    l.Bx[i] = (float)bins[i][0]; l.By[i] = (float)bins[i][1];
                    double t = bins[i][2] / bins[i][3] - mean;
                    l.T[i] = (float)t;
                    ss += t * t;
                    l.Radius = Math.Max(l.Radius, Math.Sqrt(bins[i][0] * bins[i][0] + bins[i][1] * bins[i][1]));
                }
                double norm = Math.Sqrt(ss);
                if (norm > 1e-9) for (int i = 0; i < l.N; i++) l.T[i] = (float)(l.T[i] / norm);
                else l.N = 0;
                lock (levels) levels[f] = l;
                return l;
            }
        }

        /// <summary>TrainPatMaxRedLine(Image, Fixture(3), Region(6), External Region, Origin Offset X, Y, ...): the training
        /// region's grey levels on the design's training image, as the build trains it.</summary>
        static BVal TrainPattern(BVal[] av, BenchEval ev)
        {
            var g = ev.Sheet.TrainingImage ?? ImageOf(av.Length > 0 ? av[0] : null);
            if (g == null) return BVal.E("TrainPatMaxRedLine: no training image");
            var r = ToolRegion(av, 1, 4, true, 10);
            var gr = GridOf(g, r);
            double ox, oy;
            if (r.Type == "Region") { ox = gr.X(gr.W / 2.0, gr.H / 2.0); oy = gr.Y(gr.W / 2.0, gr.H / 2.0); }
            else if (r.Type == "Composite") { var b = BoundsAny(r); ox = (b[0] + b[2]) / 2; oy = (b[1] + b[3]) / 2; }
            else { ox = r.X; oy = r.Y; }
            ox += Arg(av, 11, 0);
            oy += Arg(av, 12, 0);
            var dx = new List<float>(); var dy = new List<float>(); var val = new List<float>();
            for (int v = 0; v < gr.H; v++)
                for (int u = 0; u < gr.W; u++)
                {
                    int k = v * gr.W + u;
                    if (!gr.In[k]) continue;
                    dx.Add((float)(gr.X(u + 0.5, v + 0.5) - ox));
                    dy.Add((float)(gr.Y(u + 0.5, v + 0.5) - oy));
                    val.Add(gr.V[k]);
                }
            if (val.Count < 16) return BVal.E("TrainPatMaxRedLine: the training region holds fewer than 16 pixels of the image");
            var p = new BenchPattern { Dx = dx.ToArray(), Dy = dy.ToArray(), Val = val.ToArray(), Angle = r.Type == "Region" ? r.Angle : 0, From = ev.Sheet.TrainingImageName };
            p.W = dx.Max() - dx.Min() + 1;
            p.H = dy.Max() - dy.Min() + 1;
            p.Radius = Enumerable.Range(0, dx.Count).Max(i => Math.Sqrt(dx[i] * dx[i] + dy[i] * dy[i]));
            if (p.At(1).N == 0) return BVal.E("TrainPatMaxRedLine: the training region is one flat grey level, nothing to match");
            return BVal.S(new BStruct { Type = "Pattern", Template = p, F = new Dictionary<string, double> { { "trained", 1 } }, Note = "trained on " + (p.From ?? "the image") });
        }

        /// <summary>
        /// FindPatMaxRedLine(Image, Fixture(3), Region(6), External Region, Pattern, Number to Find, Accept Threshold, Ignore
        /// Polarity, Accuracy, Clutter, Contrast, Angle Start, Angle End, Scale Start, Scale End, XY Overlap, ...): the
        /// pattern found by masked normalised correlation, coarse to fine on an image pyramid, over the angle range;
        /// score = correlation x 100. Scale is not searched. Approximate: PatMax matches geometric features, the bench grey
        /// levels, so scores differ and clutter or a lighting change can move them.
        /// </summary>
        static BVal FindPattern(BVal[] av, BenchEval ev)
        {
            var g = ImageOf(av.Length > 0 ? av[0] : null);
            if (g == null) return BVal.E("FindPatMaxRedLine: no image");
            var pat = av.Length > 11 && av[11].Kind == BKind.Struct ? av[11].Obj.Template as BenchPattern : null;
            if (pat == null) return BVal.E("FindPatMaxRedLine: the pattern is not trained on the bench");
            var search = ToolRegion(av, 1, 4, true, 10);
            int n = Math.Max(1, Math.Min(500, (int)Arg(av, 12, 1)));
            double accept = Arg(av, 13, 50), a0 = av.Length > 18 ? Arg(av, 18, -15) : -15, a1 = av.Length > 19 ? Arg(av, 19, 15) : 15;
            bool ignorePolarity = Arg(av, 14, 0) != 0;
            double overlap = av.Length > 22 ? Arg(av, 22, 70) : 70;
            if (a1 < a0) { var t = a0; a0 = a1; a1 = t; }
            var found = Locate(g, pat, search, n, accept, ignorePolarity, a0, a1, overlap, ev);
            var note = "PatMax stand-in: template match" + (pat.From != null ? ", trained on " + pat.From : "");
            return BVal.S(new BStruct { Type = "Patterns", Found = found, Note = note });
        }

        static List<double[]> Locate(GrayImage g, BenchPattern pat, BStruct search, int n, double accept, bool ignorePolarity, double a0, double a1, double overlap, BenchEval ev)
        {
            var sb = BoundsAny(search);
            double sx0 = Math.Max(0, sb[0]), sy0 = Math.Max(0, sb[1]), sx1 = Math.Min(g.Width, sb[2]), sy1 = Math.Min(g.Height, sb[3]);
            int f = Math.Max(1, (int)Math.Floor(Math.Min(pat.W, pat.H) / 16.0));
            f = Math.Max(1, Math.Min(f, Math.Min(g.Width, g.Height) / 32));
            var factors = new List<int> { f };
            while (factors[factors.Count - 1] > 1) factors.Add(Math.Max(1, factors[factors.Count - 1] / 4));
            // coarse: every origin cell of the search region, every angle step
            var L = pat.At(f);
            if (L.N == 0) return new List<double[]>();
            int w = g.Width / f, h = g.Height / f;
            var img = ev.Reduced(g, f);
            double step = Math.Max(0.5, Deg(1.0 / Math.Max(1, L.Radius)));
            var angles = AngleSteps(a0, a1, step);
            var best = new float[w * h];
            var bestA = new float[w * h];
            for (int k = 0; k < best.Length; k++) best[k] = -2;
            int cx0 = Math.Max(0, (int)Math.Floor(sx0 / f)), cy0 = Math.Max(0, (int)Math.Floor(sy0 / f));
            int cx1 = Math.Min(w - 1, (int)Math.Ceiling(sx1 / f)), cy1 = Math.Min(h - 1, (int)Math.Ceiling(sy1 / f));
            var ox = new int[L.N]; var oy = new int[L.N];
            foreach (var a in angles)
            {
                Rotated(L, a, ox, oy);
                for (int cy = cy0; cy <= cy1; cy++)
                    for (int cx = cx0; cx <= cx1; cx++)
                    {
                        double fx = (cx + 0.5) * f, fy = (cy + 0.5) * f;
                        if (fx < sx0 || fx > sx1 || fy < sy0 || fy > sy1) continue;
                        double s = Ncc(img, w, h, L, ox, oy, cx, cy, ignorePolarity);
                        int k = cy * w + cx;
                        if (s > best[k]) { best[k] = (float)s; bestA[k] = (float)a; }
                    }
            }
            // peaks of the coarse score, strongest first, one per pattern-sized neighbourhood
            double coarseAccept = Math.Max(0.2, accept / 100.0 * 0.7);
            var peaks = new List<int[]>();
            for (int cy = cy0; cy <= cy1; cy++)
                for (int cx = cx0; cx <= cx1; cx++)
                {
                    int k = cy * w + cx;
                    float s = best[k];
                    if (s < coarseAccept) continue;
                    bool max = true;
                    for (int dy = -1; dy <= 1 && max; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            if (dx == 0 && dy == 0) continue;
                            int x = cx + dx, y = cy + dy;
                            if (x < 0 || y < 0 || x >= w || y >= h) continue;
                            float o = best[y * w + x];
                            if (o > s || (o == s && (dy < 0 || (dy == 0 && dx < 0)))) { max = false; break; }
                        }
                    if (max) peaks.Add(new[] { cx, cy });
                }
            peaks = peaks.OrderByDescending(p => best[p[1] * w + p[0]]).ToList();
            double sep = Math.Max(1, 0.5 * Math.Min(pat.W, pat.H) / f);
            var keep = new List<int[]>();
            foreach (var p in peaks)
            {
                if (keep.Any(q => Math.Sqrt((q[0] - p[0]) * (q[0] - p[0]) + (q[1] - p[1]) * (q[1] - p[1])) < sep)) continue;
                keep.Add(p);
                if (keep.Count >= n * 2 + 4) break;
            }
            // refine each, level by level, down to full resolution with a sub-pixel peak
            var results = new List<double[]>();
            foreach (var p in keep)
            {
                double x = (p[0] + 0.5) * f, y = (p[1] + 0.5) * f, phi = bestA[p[1] * w + p[0]], prevStep = step, score = best[p[1] * w + p[0]];
                int prevF = f;
                for (int li = 1; li < factors.Count; li++)
                {
                    int fl = factors[li];
                    var Lv = pat.At(fl);
                    if (Lv.N == 0) break;
                    int wl = g.Width / fl, hl = g.Height / fl;
                    var im = ev.Reduced(g, fl);
                    int win = prevF / fl + 1;
                    double stepL = Math.Max(0.05, Deg(1.0 / Math.Max(1, Lv.Radius)));
                    var angs = a1 > a0 ? AngleSteps(Math.Max(a0, phi - prevStep), Math.Min(a1, phi + prevStep), Math.Max(stepL, 2 * prevStep / 8)) : new List<double> { phi };
                    var bx = new int[Lv.N]; var by = new int[Lv.N];
                    int ccx = (int)Math.Floor(x / fl), ccy = (int)Math.Floor(y / fl);
                    double bs = -2; int bcx = ccx, bcy = ccy; double bphi = phi;
                    foreach (var a in angs)
                    {
                        Rotated(Lv, a, bx, by);
                        for (int cy = ccy - win; cy <= ccy + win; cy++)
                            for (int cx = ccx - win; cx <= ccx + win; cx++)
                            {
                                if (cx < 0 || cy < 0 || cx >= wl || cy >= hl) continue;
                                double s = Ncc(im, wl, hl, Lv, bx, by, cx, cy, ignorePolarity);
                                if (s > bs) { bs = s; bcx = cx; bcy = cy; bphi = a; }
                            }
                    }
                    x = (bcx + 0.5) * fl; y = (bcy + 0.5) * fl; phi = bphi; score = bs;
                    if (fl == 1)
                    {
                        // sub-pixel: a parabola through the scores either side, in x and in y
                        Rotated(Lv, phi, bx, by);
                        Func<int, int, double> at = (cx, cy) => cx < 0 || cy < 0 || cx >= wl || cy >= hl ? bs : Ncc(im, wl, hl, Lv, bx, by, cx, cy, ignorePolarity);
                        x += Parabola(at(bcx - 1, bcy), bs, at(bcx + 1, bcy));
                        y += Parabola(at(bcx, bcy - 1), bs, at(bcx, bcy + 1));
                    }
                    prevF = fl; prevStep = stepL;
                }
                if (score * 100 < accept || !InsideAny(search, x, y)) continue;
                results.Add(new[] { x, y, phi + pat.Angle, Math.Round(Math.Min(100, Math.Max(0, score * 100)), 2), 1 });
            }
            // matches that overlap more than XY Overlap % of the pattern are one match: the best is kept
            results = results.OrderByDescending(r => r[3]).ToList();
            var final = new List<double[]>();
            foreach (var r in results)
            {
                bool clash = final.Any(q => Math.Max(0, pat.W - Math.Abs(q[0] - r[0])) * Math.Max(0, pat.H - Math.Abs(q[1] - r[1])) / (pat.W * pat.H) > overlap / 100.0);
                if (!clash) final.Add(r);
                if (final.Count >= n) break;
            }
            return final;
        }

        static List<double> AngleSteps(double a0, double a1, double step)
        {
            var res = new List<double>();
            if (a1 - a0 < 1e-9) { res.Add(a0); return res; }
            int k = Math.Max(1, (int)Math.Ceiling((a1 - a0) / step));
            for (int i = 0; i <= k; i++) res.Add(a0 + (a1 - a0) * i / k);
            return res;
        }

        static void Rotated(BenchPattern.Level L, double angle, int[] ox, int[] oy)
        {
            double t = Rad(angle), c = Math.Cos(t), s = Math.Sin(t);
            for (int i = 0; i < L.N; i++)
            {
                ox[i] = (int)Math.Round(c * L.Bx[i] - s * L.By[i]);
                oy[i] = (int)Math.Round(s * L.Bx[i] + c * L.By[i]);
            }
        }

        /// <summary>Normalised correlation of a zero-mean, unit-norm template with the image around (cx, cy); -2 when less
        /// than 90 % of the template lies on the image.</summary>
        static double Ncc(float[] img, int w, int h, BenchPattern.Level L, int[] ox, int[] oy, int cx, int cy, bool ignorePolarity)
        {
            // the correlation over the samples that lie on the image: template and image both centred and normalised on
            // those samples only (with the full template's normalisation, a flat area at the border scored above 1)
            double sti = 0, si = 0, sii = 0, st = 0, stt = 0;
            int valid = 0;
            for (int i = 0; i < L.N; i++)
            {
                int x = cx + ox[i], y = cy + oy[i];
                if (x < 0 || y < 0 || x >= w || y >= h) continue;
                double v = img[y * w + x], t = L.T[i];
                sti += t * v; si += v; sii += v * v; st += t; stt += t * t;
                valid++;
            }
            if (valid < 0.9 * L.N || valid < 4) return -2;
            double di = sii - si * si / valid, dt = stt - st * st / valid;
            if (di < 1e-6 || dt < 1e-12) return 0;
            double r = (sti - st * si / valid) / Math.Sqrt(di * dt);
            return ignorePolarity ? Math.Abs(r) : r;
        }

        static double Parabola(double l, double c, double r)
        {
            double d = l - 2 * c + r;
            if (Math.Abs(d) < 1e-12) return 0;
            return Math.Max(-0.5, Math.Min(0.5, 0.5 * (l - r) / d));
        }

        // ================================================================= blobs

        /// <summary>
        /// DetectBlobs(Image, Fixture(3), Region(6), External Region, Number to Sort, Threshold (-1 auto), Fill Holes,
        /// Boundary Blobs, Color: Blob (0 black, 1 white, 2 either), Color: Background, Area Min, Area Max, Show): the region
        /// thresholded (automatic: the optimum threshold of its histogram), 8-connected blobs, holes counted (and filled on
        /// request), blobs touching the region's border dropped unless kept, the area filter, largest first.
        /// </summary>
        static BVal DetectBlobs(BVal[] av, BenchEval ev)
        {
            var g = ImageOf(av.Length > 0 ? av[0] : null);
            if (g == null) return BVal.E("DetectBlobs: no image");
            var r = ToolRegion(av, 1, 4, true, 10);
            var gr = GridOf(g, r);
            int want = (int)Arg(av, 11, 0);
            double thr = Arg(av, 12, -1);
            bool fill = Arg(av, 13, 0) != 0, keepBoundary = Arg(av, 14, 1) != 0;
            int colorBlob = (int)Arg(av, 15, 1), colorBg = (int)Arg(av, 16, 0);
            double amin = Arg(av, 17, 0), amax = Arg(av, 18, double.MaxValue);
            if (thr < 0) thr = OtsuOf(gr);
            bool white = colorBlob == 1 || (colorBlob == 2 && colorBg == 0);
            int W = gr.W, H = gr.H, N = W * H;
            var fg = new bool[N];
            for (int k = 0; k < N; k++) fg[k] = gr.In[k] && (white ? gr.V[k] >= thr : gr.V[k] < thr);
            var label = new int[N];
            var stats = new List<double[]>();   // n, su, sv, suu, svv, suv, minu, maxu, minv, maxv, touches, perim, holes, holeArea, hsu, hsv, hsuu, hsvv, hsuv
            var outline = new List<List<float>>();
            var stack = new Stack<int>();
            for (int k0 = 0; k0 < N; k0++)
            {
                if (!fg[k0] || label[k0] != 0) continue;
                int id = stats.Count + 1;
                var st = new double[19];
                st[6] = st[8] = double.MaxValue; st[7] = st[9] = double.MinValue;
                var ol = new List<float>();
                label[k0] = id;
                stack.Push(k0);
                while (stack.Count > 0)
                {
                    int k = stack.Pop();
                    int u = k % W, v = k / W;
                    st[0]++; st[1] += u; st[2] += v; st[3] += (double)u * u; st[4] += (double)v * v; st[5] += (double)u * v;
                    st[6] = Math.Min(st[6], u); st[7] = Math.Max(st[7], u); st[8] = Math.Min(st[8], v); st[9] = Math.Max(st[9], v);
                    bool edge = false;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            if (dx == 0 && dy == 0) continue;
                            int x = u + dx, y = v + dy;
                            if (x < 0 || y < 0 || x >= W || y >= H) { edge = true; if (dx == 0 || dy == 0) st[10] = 1; continue; }
                            int q = y * W + x;
                            if (!gr.In[q] && (dx == 0 || dy == 0)) st[10] = 1;
                            if (!fg[q]) { if (dx == 0 || dy == 0) edge = true; continue; }
                            if (label[q] != 0) continue;
                            label[q] = id;
                            stack.Push(q);
                        }
                    if (edge) { st[11]++; ol.Add((float)gr.X(u + 0.5, v + 0.5)); ol.Add((float)gr.Y(u + 0.5, v + 0.5)); }
                }
                stats.Add(st);
                outline.Add(ol);
            }
            // holes: background pieces inside the region that touch neither its border nor another blob
            var seen = new bool[N];
            for (int k0 = 0; k0 < N; k0++)
            {
                if (fg[k0] || !gr.In[k0] || seen[k0]) continue;
                var piece = new List<int>();
                bool open = false;
                int owner = 0;
                seen[k0] = true;
                stack.Push(k0);
                while (stack.Count > 0)
                {
                    int k = stack.Pop();
                    piece.Add(k);
                    int u = k % W, v = k / W;
                    int[] nb = { k - 1, k + 1, k - W, k + W };
                    bool[] ok = { u > 0, u < W - 1, v > 0, v < H - 1 };
                    for (int i = 0; i < 4; i++)
                    {
                        if (!ok[i]) { open = true; continue; }
                        int q = nb[i];
                        if (!gr.In[q]) { open = true; continue; }
                        if (fg[q]) { if (owner == 0) owner = label[q]; else if (owner != label[q]) owner = -1; continue; }
                        if (seen[q]) continue;
                        seen[q] = true;
                        stack.Push(q);
                    }
                }
                if (open || owner <= 0) continue;
                var st = stats[owner - 1];
                st[12]++;
                st[13] += piece.Count;
                foreach (var k in piece)
                {
                    int u = k % W, v = k / W;
                    st[14] += u; st[15] += v; st[16] += (double)u * u; st[17] += (double)v * v; st[18] += (double)u * v;
                }
            }
            var items = new List<Dictionary<string, double>>();
            var outs = new List<float[]>();
            for (int i = 0; i < stats.Count; i++)
            {
                var st = stats[i];
                if (st[10] != 0 && !keepBoundary) continue;
                double n = st[0] + (fill ? st[13] : 0);
                if (n < amin || n > amax) continue;
                double su = st[1] + (fill ? st[14] : 0), sv = st[2] + (fill ? st[15] : 0);
                double suu = st[3] + (fill ? st[16] : 0), svv = st[4] + (fill ? st[17] : 0), suv = st[5] + (fill ? st[18] : 0);
                double mu = su / n, mv = sv / n;
                double cuu = suu / n - mu * mu, cvv = svv / n - mv * mv, cuv = suv / n - mu * mv;
                double theta = 0.5 * Math.Atan2(2 * cuv, cuu - cvv);
                double l1 = (cuu + cvv) / 2 + Math.Sqrt((cuu - cvv) * (cuu - cvv) / 4 + cuv * cuv), l2 = (cuu + cvv) / 2 - Math.Sqrt((cuu - cvv) * (cuu - cvv) / 4 + cuv * cuv);
                double regionAngle = Deg(Math.Atan2(gr.Uy, gr.Ux));
                var ol = outline[i].ToArray();
                double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue;
                for (int k = 0; k + 1 < ol.Length; k += 2) { minX = Math.Min(minX, ol[k]); maxX = Math.Max(maxX, ol[k]); minY = Math.Min(minY, ol[k + 1]); maxY = Math.Max(maxY, ol[k + 1]); }
                items.Add(new Dictionary<string, double>
                {
                    { "x", gr.X(mu + 0.5, mv + 0.5) }, { "y", gr.Y(mu + 0.5, mv + 0.5) }, { "area", n }, { "angle", NormAngle(Deg(theta) + regionAngle) },
                    { "perimeter", st[11] }, { "elongation", l2 > 1e-9 ? Math.Sqrt(l1 / l2) : 0 }, { "holes", st[12] }, { "color", white ? 1 : 0 },
                    { "width", st[7] - st[6] + 1 }, { "height", st[9] - st[8] + 1 }, { "minx", minX }, { "maxx", maxX }, { "miny", minY }, { "maxy", maxY },
                });
                outs.Add(ol);
            }
            var order = Enumerable.Range(0, items.Count).OrderByDescending(i => items[i]["area"]).ThenBy(i => items[i]["y"]).ThenBy(i => items[i]["x"]).ToList();
            if (want > 0) order = order.Take(Math.Min(4096, want)).ToList();
            return BVal.S(new BStruct
            {
                Type = "Blobs", Items = order.Select(i => items[i]).ToList(), Outlines = order.Select(i => outs[i]).ToList(),
                F = new Dictionary<string, double> { { "thresh", thr } }
            });
        }

        static double NormAngle(double a)
        {
            while (a > 180) a -= 360;
            while (a <= -180) a += 360;
            return a;
        }

        /// <summary>BoundingRectangle(Blobs, Index, Alignment (0 the blob's own frame, 1 the image at 0 degrees, 2 the given
        /// Theta), Theta, Pad Width, Pad Height, Show): the Region around one blob's outline; X, Y is its origin corner.</summary>
        static BVal BoundingRectangle(BVal[] av)
        {
            if (av.Length < 1 || av[0].Kind != BKind.Struct || av[0].Obj.Items == null) return BVal.E("BoundingRectangle needs Blobs");
            var b = av[0].Obj;
            int i = (int)Arg(av, 1, 0);
            if (i < 0 || i >= b.Items.Count) return BVal.E("BoundingRectangle: no blob " + i + " (" + b.Items.Count + " found)");
            int align = (int)Arg(av, 2, 0);
            double a = align == 1 ? 0 : align == 2 ? Arg(av, 3, 0) : b.Items[i]["angle"];
            double padW = Arg(av, 4, 0), padH = Arg(av, 5, 0);
            double t = Rad(a), c = Math.Cos(t), s = Math.Sin(t);
            var ol = b.Outlines[i];
            double u0 = double.MaxValue, u1 = double.MinValue, v0 = double.MaxValue, v1 = double.MinValue;
            for (int k = 0; k + 1 < ol.Length; k += 2)
            {
                double u = ol[k] * c + ol[k + 1] * s, v = -ol[k] * s + ol[k + 1] * c;
                u0 = Math.Min(u0, u); u1 = Math.Max(u1, u); v0 = Math.Min(v0, v); v1 = Math.Max(v1, v);
            }
            u0 -= 0.5 + padW / 2; u1 += 0.5 + padW / 2; v0 -= 0.5 + padH / 2; v1 += 0.5 + padH / 2;
            return BVal.S(new BStruct { Type = "Region", X = u0 * c - v0 * s, Y = u0 * s + v0 * c, W = u1 - u0, H = v1 - v0, Angle = a });
        }

        // ================================================================= edges

        /// <summary>
        /// One edge on a profile scanned along +u: the contrast across Edge Width pixels either side of each position
        /// (d &gt; 0 dark to light), its local extremes of the wanted polarity (0 black-to-white, 1 white-to-black, 2 either),
        /// then the best, first or last (Find By 0, 1, 2) whose score reaches Accept. Score: the contrast in grey levels, or
        /// normalised to the profile's range x 100. Returns false when none is found.
        /// </summary>
        static bool EdgeOnProfile(double[] p, int polarity, int findBy, int ew, double accept, bool normalize, out double pos, out double contrast, out double score)
        {
            pos = contrast = score = 0;
            int n = p.Length;
            ew = Math.Max(1, ew);
            if (n < 2 * ew + 1) return false;
            double pmin = p.Min(), pmax = p.Max(), range = Math.Max(1, pmax - pmin);
            var d = new double[n];
            for (int u = ew; u <= n - ew; u++)
            {
                double a = 0, b = 0;
                for (int k = 0; k < ew; k++) { a += p[u + k < n ? u + k : n - 1]; b += p[u - 1 - k]; }
                d[u] = (a - b) / ew;
            }
            int chosen = -1;
            double chosenScore = 0;
            for (int u = ew; u <= n - ew; u++)
            {
                double v = d[u];
                if (polarity == 0 && v <= 0) continue;
                if (polarity == 1 && v >= 0) continue;
                double av = Math.Abs(v);
                double left = u > ew ? Math.Abs(d[u - 1]) : 0, right = u < n - ew ? Math.Abs(d[u + 1]) : 0;
                if (av < left || av < right) continue;
                double sc = normalize ? 100 * av / range : av;
                if (sc < accept) continue;
                if (findBy == 1) { chosen = u; chosenScore = sc; break; }
                if (findBy == 2) { chosen = u; chosenScore = sc; continue; }
                if (sc > chosenScore) { chosen = u; chosenScore = sc; }
            }
            if (chosen < 0) return false;
            double l = chosen > ew ? Math.Abs(d[chosen - 1]) : Math.Abs(d[chosen]), c0 = Math.Abs(d[chosen]), r = chosen < n - ew ? Math.Abs(d[chosen + 1]) : c0;
            pos = chosen + Parabola(l, c0, r);
            contrast = d[chosen];
            score = chosenScore;
            return true;
        }

        /// <summary>
        /// FindLine(Image, Fixture(3), Region(6), Polarity, Find By, Accept Thresh, Normalize Score, Angle Range, Edge Width,
        /// Show): the region's arrow is its X axis (measured in Vision Suite): an edge is found along +X in bands across
        /// the region's height, and a line fitted through them runs along region Y, its ends spanning the region's height,
        /// tilted at most Angle Range degrees.
        /// </summary>
        static BVal FindLine(BVal[] av, BenchEval ev)
        {
            var g = ImageOf(av.Length > 0 ? av[0] : null);
            if (g == null) return BVal.E("FindLine: no image");
            var r = ToolRegion(av, 1, 4, true, -1);
            if (IsCurved(r)) return ev.NeedsVisionSuite("FindLine in a bent region (Curve " + Fmt(r.Curve) + ")");
            var gr = GridOf(g, r);
            int polarity = (int)Arg(av, 10, 2), findBy = (int)Arg(av, 11, 0), ew = (int)Arg(av, 15, 1);
            double accept = Arg(av, 12, 25), range = Arg(av, 14, 0);
            bool normalize = Arg(av, 13, 0) != 0;
            if (gr.W < 3 || gr.H < 1) return BVal.E("FindLine: the region is too small");
            int bands = Math.Max(1, Math.Min(12, gr.H / 3));
            var us = new List<double>(); var vs = new List<double>(); var scores = new List<double>(); var contrasts = new List<double>();
            for (int b = 0; b < bands; b++)
            {
                int v0 = b * gr.H / bands, v1 = (b + 1) * gr.H / bands;
                var prof = new double[gr.W];
                for (int u = 0; u < gr.W; u++)
                {
                    double s = 0; int c = 0;
                    for (int v = v0; v < v1; v++) { int k = v * gr.W + u; if (gr.In[k]) { s += gr.V[k]; c++; } }
                    prof[u] = c > 0 ? s / c : (u > 0 ? prof[u - 1] : 0);
                }
                double pos, con, sc;
                if (!EdgeOnProfile(prof, polarity, findBy, ew, accept, normalize, out pos, out con, out sc)) continue;
                us.Add(pos); vs.Add((v0 + v1) / 2.0); scores.Add(sc); contrasts.Add(con);
            }
            if (us.Count == 0 || us.Count * 2 < bands) return BVal.E("FindLine: no edge above the accept threshold");
            double a, slope;
            FitU(us, vs, out a, out slope);
            if (us.Count >= 4)
            {
                // one pass without the points more than 2 pixels off the first fit
                var keep = Enumerable.Range(0, us.Count).Where(i => Math.Abs(us[i] - (a + slope * vs[i])) <= 2).ToList();
                if (keep.Count >= 2 && keep.Count < us.Count) FitU(keep.Select(i => us[i]).ToList(), keep.Select(i => vs[i]).ToList(), out a, out slope);
            }
            double maxSlope = Math.Tan(Rad(Math.Max(0, Math.Min(89, range))));
            slope = Math.Max(-maxSlope, Math.Min(maxSlope, slope));
            if (Math.Abs(slope) < 1e-12) { a = us.Average(); slope = 0; }
            double ua = a, ub = a + slope * gr.H;
            return BVal.S(new BStruct
            {
                Type = "Line", X = gr.X(ua, 0), Y = gr.Y(ua, 0), X1 = gr.X(ub, gr.H), Y1 = gr.Y(ub, gr.H),
                F = new Dictionary<string, double> { { "score", scores.Average() }, { "contrast", contrasts.Average() }, { "npoints", us.Count } }
            });
        }

        /// <summary>u = a + b v by least squares (a single point: b = 0).</summary>
        static void FitU(List<double> us, List<double> vs, out double a, out double b)
        {
            int n = us.Count;
            double mv = vs.Average(), mu = us.Average(), svv = 0, suv = 0;
            for (int i = 0; i < n; i++) { svv += (vs[i] - mv) * (vs[i] - mv); suv += (vs[i] - mv) * (us[i] - mu); }
            b = svv > 1e-12 ? suv / svv : 0;
            a = mu - b * mv;
        }

        /// <summary>
        /// FindCircle(Image, Fixture(3), Annulus X, Y, Inner, Outer, Polarity, Find By, Accept Thresh, Normalize Score, Edge
        /// Width, Show): an edge on rays from the inner to the outer radius (polarity along the ray, outwards), a circle fitted
        /// through them, the points more than 2 pixels off it left out once.
        /// </summary>
        static BVal FindCircle(BVal[] av)
        {
            var g = ImageOf(av.Length > 0 ? av[0] : null);
            if (g == null) return BVal.E("FindCircle: no image");
            var c = Place(new BStruct { Type = "Point", X = Arg(av, 4, 0), Y = Arg(av, 5, 0) }, FixtureOf(av, 1));
            double inner = Math.Max(0, Math.Min(Arg(av, 6, 0), Arg(av, 7, 0))), outer = Math.Max(Arg(av, 6, 0), Arg(av, 7, 0));
            int polarity = (int)Arg(av, 8, 2), findBy = (int)Arg(av, 9, 0), ew = (int)Arg(av, 12, 1);
            double accept = Arg(av, 10, 25);
            bool normalize = Arg(av, 11, 0) != 0;
            int len = (int)Math.Floor(outer - inner);
            if (len < 3) return BVal.E("FindCircle: the annulus is too thin");
            int rays = Math.Max(24, Math.Min(360, (int)(2 * Math.PI * outer / 6)));
            var xs = new List<double>(); var ys = new List<double>(); var scores = new List<double>(); var contrasts = new List<double>();
            for (int k = 0; k < rays; k++)
            {
                double t = 2 * Math.PI * k / rays, ct = Math.Cos(t), st = Math.Sin(t);
                var prof = new double[len + 1];
                bool off = false;
                for (int i = 0; i <= len; i++)
                {
                    int lv = Bilinear(g, c.X + (inner + i) * ct - 0.5, c.Y + (inner + i) * st - 0.5);
                    if (lv < 0) { off = true; break; }
                    prof[i] = lv;
                }
                if (off) continue;
                double pos, con, sc;
                if (!EdgeOnProfile(prof, polarity, findBy, ew, accept, normalize, out pos, out con, out sc)) continue;
                double rr = inner + pos;
                xs.Add(c.X + rr * ct); ys.Add(c.Y + rr * st); scores.Add(sc); contrasts.Add(con);
            }
            if (xs.Count < Math.Max(6, rays / 3)) return BVal.E("FindCircle: too few edge points above the accept threshold (" + xs.Count + " of " + rays + ")");
            double cx, cy, rad, sigma;
            double[] dists;
            if (!FitCircle(xs, ys, out cx, out cy, out rad, out sigma, out dists)) return BVal.E("FindCircle: the edge points do not make a circle");
            var keep = Enumerable.Range(0, xs.Count).Where(i => Math.Abs(dists[i]) <= Math.Max(2, 3 * sigma)).ToList();
            if (keep.Count >= 6 && keep.Count < xs.Count)
                FitCircle(keep.Select(i => xs[i]).ToList(), keep.Select(i => ys[i]).ToList(), out cx, out cy, out rad, out sigma, out dists);
            return BVal.S(new BStruct
            {
                Type = "Circle", X = cx, Y = cy, R1 = rad,
                F = new Dictionary<string, double> { { "score", scores.Average() }, { "contrast", contrasts.Average() }, { "sigma", sigma }, { "npoints", keep.Count } }
            });
        }

        // ================================================================= fits and measures

        /// <summary>The best circle through points: an algebraic fit, then a few geometric (Gauss-Newton) steps.</summary>
        static bool FitCircle(List<double> xs, List<double> ys, out double cx, out double cy, out double r, out double sigma, out double[] dists)
        {
            int n = xs.Count;
            cx = cy = r = sigma = 0;
            dists = new double[n];
            if (n < 3) return false;
            double mx = xs.Average(), my = ys.Average();
            double suu = 0, svv = 0, suv = 0, suuu = 0, svvv = 0, suvv = 0, svuu = 0;
            for (int i = 0; i < n; i++)
            {
                double u = xs[i] - mx, v = ys[i] - my;
                suu += u * u; svv += v * v; suv += u * v; suuu += u * u * u; svvv += v * v * v; suvv += u * v * v; svuu += v * u * u;
            }
            double det = suu * svv - suv * suv;
            if (Math.Abs(det) < 1e-12) return false;
            double b1 = 0.5 * (suuu + suvv), b2 = 0.5 * (svvv + svuu);
            double uc = (b1 * svv - b2 * suv) / det, vc = (b2 * suu - b1 * suv) / det;
            cx = uc + mx; cy = vc + my;
            r = Math.Sqrt(uc * uc + vc * vc + (suu + svv) / n);
            for (int it = 0; it < 8; it++)
            {
                double j00 = 0, j01 = 0, j02 = 0, j11 = 0, j12 = 0, j22 = 0, g0 = 0, g1 = 0, g2 = 0;
                for (int i = 0; i < n; i++)
                {
                    double dx = xs[i] - cx, dy = ys[i] - cy, d = Math.Sqrt(dx * dx + dy * dy);
                    if (d < 1e-12) continue;
                    double e = d - r, a0 = -dx / d, a1 = -dy / d, a2 = -1;
                    j00 += a0 * a0; j01 += a0 * a1; j02 += a0 * a2; j11 += a1 * a1; j12 += a1 * a2; j22 += a2 * a2;
                    g0 += a0 * e; g1 += a1 * e; g2 += a2 * e;
                }
                // solve the 3 x 3 normal equations J^T J s = -J^T e
                var m = new double[,] { { j00, j01, j02, -g0 }, { j01, j11, j12, -g1 }, { j02, j12, j22, -g2 } };
                if (!Solve3(m)) break;
                cx += m[0, 3]; cy += m[1, 3]; r += m[2, 3];
                if (Math.Abs(m[0, 3]) + Math.Abs(m[1, 3]) + Math.Abs(m[2, 3]) < 1e-9) break;
            }
            double ss = 0;
            for (int i = 0; i < n; i++) { dists[i] = Math.Sqrt((xs[i] - cx) * (xs[i] - cx) + (ys[i] - cy) * (ys[i] - cy)) - r; ss += dists[i] * dists[i]; }
            sigma = Math.Sqrt(ss / n);
            return r > 0 && !double.IsNaN(r);
        }

        static bool Solve3(double[,] m)
        {
            for (int c = 0; c < 3; c++)
            {
                int p = c;
                for (int i = c + 1; i < 3; i++) if (Math.Abs(m[i, c]) > Math.Abs(m[p, c])) p = i;
                if (Math.Abs(m[p, c]) < 1e-15) return false;
                if (p != c) for (int j = 0; j < 4; j++) { var t = m[c, j]; m[c, j] = m[p, j]; m[p, j] = t; }
                for (int i = 0; i < 3; i++)
                {
                    if (i == c) continue;
                    double f = m[i, c] / m[c, c];
                    for (int j = c; j < 4; j++) m[i, j] -= f * m[c, j];
                }
            }
            for (int c = 0; c < 3; c++) m[c, 3] /= m[c, c];
            return true;
        }

        static bool Points(BVal[] av, int min, string name, out List<double> xs, out List<double> ys, out string why)
        {
            xs = new List<double>(); ys = new List<double>(); why = null;
            // Image, X0, Y0, X1, Y1, ..., Show
            int count = av.Length - 2;
            if (count < 2 * min || count % 2 != 0) { why = name + " takes Image, then X, Y pairs (" + min + " or more), then Show"; return false; }
            for (int i = 1; i + 1 < av.Length - 1; i += 2) { xs.Add(Arg(av, i, 0)); ys.Add(Arg(av, i + 1, 0)); }
            return true;
        }

        /// <summary>LineFromNPoints(Image, X0, Y0, X1, Y1, ..., Show): the total-least-squares line through the points; its
        /// ends are the outermost points' projections. One #ERR point makes the fit #ERR (measured), as anywhere on the bench.</summary>
        static BVal LineFromPoints(BVal[] av)
        {
            List<double> xs, ys; string why;
            if (!Points(av, 2, "LineFromNPoints", out xs, out ys, out why)) return BVal.E(why);
            int n = xs.Count;
            double mx = xs.Average(), my = ys.Average(), sxx = 0, syy = 0, sxy = 0;
            for (int i = 0; i < n; i++) { sxx += (xs[i] - mx) * (xs[i] - mx); syy += (ys[i] - my) * (ys[i] - my); sxy += (xs[i] - mx) * (ys[i] - my); }
            if (sxx + syy < 1e-12) return BVal.E("LineFromNPoints: the points coincide");
            double th = 0.5 * Math.Atan2(2 * sxy, sxx - syy), c = Math.Cos(th), s = Math.Sin(th);
            double t0 = double.MaxValue, t1 = double.MinValue, chi2 = 0, maxd = -1;
            int maxi = 0;
            var d = new double[n];
            for (int i = 0; i < n; i++)
            {
                double t = (xs[i] - mx) * c + (ys[i] - my) * s;
                t0 = Math.Min(t0, t); t1 = Math.Max(t1, t);
                d[i] = -(xs[i] - mx) * s + (ys[i] - my) * c;
                chi2 += d[i] * d[i];
                if (Math.Abs(d[i]) > maxd) { maxd = Math.Abs(d[i]); maxi = i; }
            }
            return BVal.S(new BStruct
            {
                Type = "Line", X = mx + t0 * c, Y = my + t0 * s, X1 = mx + t1 * c, Y1 = my + t1 * s, Dists = d,
                F = new Dictionary<string, double> { { "chi2", chi2 }, { "npoints", n }, { "maxdist", maxd }, { "maxdistindex", maxi } }
            });
        }

        /// <summary>CircleFromNPoints(Image, X0, Y0, ..., Show): the best circle through three or more points.</summary>
        static BVal CircleFromPoints(BVal[] av)
        {
            List<double> xs, ys; string why;
            if (!Points(av, 3, "CircleFromNPoints", out xs, out ys, out why)) return BVal.E(why);
            double cx, cy, r, sigma;
            double[] d;
            if (!FitCircle(xs, ys, out cx, out cy, out r, out sigma, out d)) return BVal.E("CircleFromNPoints: the points lie on a line");
            int maxi = 0;
            for (int i = 1; i < d.Length; i++) if (Math.Abs(d[i]) > Math.Abs(d[maxi])) maxi = i;
            return BVal.S(new BStruct
            {
                Type = "Circle", X = cx, Y = cy, R1 = r, Dists = d,
                F = new Dictionary<string, double> { { "sigma", sigma }, { "npoints", xs.Count }, { "maxdist", Math.Abs(d[maxi]) }, { "maxdistindex", maxi } }
            });
        }

        static bool TwoLines(BVal[] av, string name, out BStruct l1, out BStruct l2, out BVal err)
        {
            l1 = l2 = null; err = null;
            if (av.Length < 3 || av[1].Kind != BKind.Struct || av[2].Kind != BKind.Struct || av[1].Obj.Type != "Line" || av[2].Obj.Type != "Line")
            {
                err = BVal.E(name + " takes Image, two Line structures, Show");
                return false;
            }
            l1 = av[1].Obj; l2 = av[2].Obj;
            return true;
        }

        /// <summary>LineToLine(Image, Line 1, Line 2, Show): the intersection and the angle from line 1 to line 2, or the
        /// distance between them when they are parallel.</summary>
        static BVal LineToLine(BVal[] av)
        {
            BStruct a, b; BVal err;
            if (!TwoLines(av, "LineToLine", out a, out b, out err)) return err;
            double dx1 = a.X1 - a.X, dy1 = a.Y1 - a.Y, dx2 = b.X1 - b.X, dy2 = b.Y1 - b.Y;
            double cross = dx1 * dy2 - dy1 * dx2, l1 = Math.Sqrt(dx1 * dx1 + dy1 * dy1), l2 = Math.Sqrt(dx2 * dx2 + dy2 * dy2);
            if (l1 < 1e-12 || l2 < 1e-12) return BVal.E("LineToLine: a line has no length");
            double angle = NormAngle(Deg(Math.Atan2(dy2, dx2) - Math.Atan2(dy1, dx1)));
            if (Math.Abs(cross) / (l1 * l2) < 1e-9)
            {
                double dist = Math.Abs((b.X - a.X) * dy1 - (b.Y - a.Y) * dx1) / l1;
                return BVal.S(new BStruct { Type = "Distance", X = (a.X + b.X) / 2, Y = (a.Y + b.Y) / 2, Angle = angle, Dist = dist });
            }
            double t = ((b.X - a.X) * dy2 - (b.Y - a.Y) * dx2) / cross;
            return BVal.S(new BStruct { Type = "Distance", X = a.X + t * dx1, Y = a.Y + t * dy1, Angle = angle, Dist = 0 });
        }

        /// <summary>LineToCircle(Image, X0, Y0, X1, Y1, X, Y, R, Show): the gap between the segment and the circle (negative
        /// when the segment cuts into it).</summary>
        static BVal LineToCircle(BVal[] av)
        {
            double x0 = Arg(av, 1, 0), y0 = Arg(av, 2, 0), x1 = Arg(av, 3, 0), y1 = Arg(av, 4, 0), cx = Arg(av, 5, 0), cy = Arg(av, 6, 0), r = Arg(av, 7, 0);
            double dx = x1 - x0, dy = y1 - y0, l2 = dx * dx + dy * dy;
            double t = l2 < 1e-12 ? 0 : Math.Max(0, Math.Min(1, ((cx - x0) * dx + (cy - y0) * dy) / l2));
            double px = x0 + t * dx, py = y0 + t * dy;
            return BVal.S(new BStruct { Type = "Distance", X = px, Y = py, Dist = Math.Sqrt((cx - px) * (cx - px) + (cy - py) * (cy - py)) - r });
        }

        /// <summary>MidLineToMidLine(Image, Line 1, Line 2, Show): the distance between the two segments' midpoints.</summary>
        static BVal MidLineToMidLine(BVal[] av)
        {
            BStruct a, b; BVal err;
            if (!TwoLines(av, "MidLineToMidLine", out a, out b, out err)) return err;
            double ax = (a.X + a.X1) / 2, ay = (a.Y + a.Y1) / 2, bx = (b.X + b.X1) / 2, by = (b.Y + b.Y1) / 2;
            return BVal.S(new BStruct { Type = "Distance", X = (ax + bx) / 2, Y = (ay + by) / 2, Dist = Math.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay)), Angle = Deg(Math.Atan2(by - ay, bx - ax)) });
        }

        /// <summary>SegmentFromLines(Image, Line 1, Line 2, Show): the middle line of two lines (their ends paired by nearness).</summary>
        static BVal SegmentFromLines(BVal[] av)
        {
            BStruct a, b; BVal err;
            if (!TwoLines(av, "SegmentFromLines", out a, out b, out err)) return err;
            bool swap = Sq(a.X - b.X) + Sq(a.Y - b.Y) > Sq(a.X - b.X1) + Sq(a.Y - b.Y1);
            double bx0 = swap ? b.X1 : b.X, by0 = swap ? b.Y1 : b.Y, bx1 = swap ? b.X : b.X1, by1 = swap ? b.Y : b.Y1;
            return BVal.S(new BStruct { Type = "Line", X = (a.X + bx0) / 2, Y = (a.Y + by0) / 2, X1 = (a.X1 + bx1) / 2, Y1 = (a.Y1 + by1) / 2 });
        }

        // ================================================================= fixtures, sorting, pixels, colour

        /// <summary>Fixtures(Cell0, Cell1, ...): a list of fixtures, the first result of each cell (a match, a blob, a point,
        /// a region or a fixture); GetNFound / GetX / GetY / GetAngle read it.</summary>
        static BVal FixturesOf(BVal[] av)
        {
            var found = new List<double[]>();
            foreach (var v in av)
            {
                if (v.Kind != BKind.Struct) return BVal.E("Fixtures takes tool results (cells), not " + v.Show());
                var o = v.Obj;
                if (o.Found != null) { if (o.Found.Count == 0) return BVal.E("Fixtures: a pattern cell found nothing"); found.Add(new[] { o.Found[0][0], o.Found[0][1], o.Found[0][2], o.Found[0][3], 1 }); }
                else if (o.Items != null) { if (o.Items.Count == 0) return BVal.E("Fixtures: a blob cell found nothing"); found.Add(new[] { o.Items[0]["x"], o.Items[0]["y"], o.Items[0]["angle"], 100, 1 }); }
                else if (o.Type == "Line") found.Add(new[] { o.X, o.Y, Deg(Math.Atan2(o.Y1 - o.Y, o.X1 - o.X)), 100, 1 });
                else found.Add(new[] { o.X, o.Y, o.Angle, 100, 1 });
            }
            return BVal.S(new BStruct { Type = "Fixtures", Found = found });
        }

        /// <summary>
        /// SortBlobs(Blobs, Number to Sort, Sort By, Fixture X, Y, Theta, Show): seven arguments (Vision Suite refuses a
        /// Point or Fixture cell in the fixture's place). As measured in Vision Suite on 2026-11-10, on the blobs' centres
        /// in the fixture's coordinates: 0 Y and 1 X from small to large (signed), 2 Angle (0 to 360 from the fixture's Y
        /// axis towards its X axis), 3 Angular Distance (the same angle as -180 to 180, by its absolute value: from the Y
        /// axis, not the X axis the help names), 4 Distance from the origin, 5 Grid Y (rows, then X) and 6 Grid X (columns,
        /// then Y), 7 Width and 8 Height from the largest. In a grid sort two blobs share a row or column while they lie
        /// closer along the grid's axis than the smaller one is wide (5 px blobs 4 px apart did, 6 px apart did not; 21 px
        /// blobs: 16 px did, 24 px did not; a 5 px blob 25 px from the centre of a 264 px one did not).
        /// Number to Sort 0 gives one blob, as 1 does. Another Sort By gives no blobs. Blobs of equal width or height
        /// come out in an order of Vision Suite's own, not the incoming one: the bench keeps the incoming order.
        /// </summary>
        static BVal SortBlobs(BVal[] av, BenchEval ev)
        {
            if (av.Length != 7) return BVal.E("Error in input arguments: SortBlobs takes Blobs, Number to Sort, Sort By, Fixture X, Y, Theta, Show");
            if (av[0].Kind != BKind.Struct || av[0].Obj.Items == null) return av[0].IsError ? av[0] : BVal.E("SortBlobs needs Blobs");
            for (int i = 1; i < 7; i++) if (av[i].IsError) return av[i];
            int by = (int)Arg(av, 2, 0);
            var b = av[0].Obj;
            if (by < 0 || by > 8) return BVal.S(new BStruct { Type = "Blobs", Items = new List<Dictionary<string, double>>(), Outlines = new List<float[]>(), F = b.F });
            double fx = Arg(av, 3, 0), fy = Arg(av, 4, 0), ft = Rad(Arg(av, 5, 0));
            double cos = Math.Cos(ft), sin = Math.Sin(ft);
            // the fixture's axes as Vision Suite sorts by them: Theta 90 puts +X up the image and +Y to its right
            Func<int, double> u = i => (b.Items[i]["x"] - fx) * cos - (b.Items[i]["y"] - fy) * sin;
            Func<int, double> v = i => (b.Items[i]["x"] - fx) * sin + (b.Items[i]["y"] - fy) * cos;
            Func<int, double> signed = i => Deg(Math.Atan2(u(i), v(i)));
            Func<int, double> angle = i => { double d = signed(i); return d < 0 ? d + 360 : d; };
            // a blob's extent along the fixture's X (alongX) or Y axis
            Func<int, bool, double> extent = (i, alongX) =>
            {
                double w = b.Items[i]["width"], h = b.Items[i]["height"], c = Math.Abs(cos), sn = Math.Abs(sin);
                return alongX ? w * c + h * sn : w * sn + h * c;
            };
            var all = Enumerable.Range(0, b.Items.Count);
            List<int> order;
            switch (by)
            {
                case 0: order = all.OrderBy(v).ToList(); break;
                case 1: order = all.OrderBy(u).ToList(); break;
                case 2: order = all.OrderBy(angle).ToList(); break;
                case 3: order = all.OrderBy(i => Math.Abs(signed(i))).ToList(); break;
                case 4: order = all.OrderBy(i => Sq(u(i)) + Sq(v(i))).ToList(); break;
                case 5: order = GridOrder(all.OrderBy(v).ToList(), v, i => extent(i, false), u); break;
                case 6: order = GridOrder(all.OrderBy(u).ToList(), u, i => extent(i, true), v); break;
                case 7: order = all.OrderByDescending(i => b.Items[i]["width"]).ToList(); break;
                default: order = all.OrderByDescending(i => b.Items[i]["height"]).ToList(); break;
            }
            order = order.Take(Math.Max(1, (int)Arg(av, 1, 0))).ToList();
            return BVal.S(new BStruct { Type = "Blobs", Items = order.Select(i => b.Items[i]).ToList(), Outlines = order.Select(i => b.Outlines[i]).ToList(), F = b.F });
        }

        /// <summary>Rows (or columns) of a grid sort: blobs in the order of the grid's axis, a blob joining the row of the
        /// one before it while it lies closer to it than the smaller of the two is wide; each row is then sorted along the
        /// other axis.</summary>
        static List<int> GridOrder(List<int> along, Func<int, double> pos, Func<int, double> extent, Func<int, double> across)
        {
            var order = new List<int>();
            var row = new List<int>();
            foreach (var i in along)
            {
                if (row.Count > 0 && pos(i) - pos(row[row.Count - 1]) >= Math.Min(extent(i), extent(row[row.Count - 1])))
                {
                    order.AddRange(row.OrderBy(across));
                    row.Clear();
                }
                row.Add(i);
            }
            order.AddRange(row.OrderBy(across));
            return order;
        }

        /// <summary>GetPixelValue(Image, Fixture X, Y, Theta, Point X, Y): the grey level of the pixel under the point, which
        /// is given in the fixture's coordinates. Six arguments, X before Y: the help's line (Image, Fixture, Point) names
        /// the groups, and Vision Suite refuses the three-argument form and a Point cell in it (measured 2026-11-10).</summary>
        static BVal PixelValue(BVal[] av)
        {
            if (av.Length != 6) return BVal.E("Error in input arguments: GetPixelValue takes Image, Fixture X, Y, Theta, Point X, Point Y");
            var g = ImageOf(av[0]);
            if (g == null) return av[0].IsError ? av[0] : BVal.E("GetPixelValue: no image");
            for (int i = 1; i < 6; i++) if (av[i].IsError) return av[i];
            var q = Place(new BStruct { Type = "Point", X = Arg(av, 4, 0), Y = Arg(av, 5, 0) }, FixtureOf(av, 1));
            int ix = (int)Math.Floor(q.X), iy = (int)Math.Floor(q.Y);
            if (ix < 0 || iy < 0 || ix >= g.Width || iy >= g.Height) return BVal.E("GetPixelValue: the point is off the image");
            return BVal.N(g.Px[iy * g.Width + ix]);
        }

        /// <summary>The sample points of a region in image coordinates: a rectangle on its own grid, other shapes on the
        /// image's pixels inside them.</summary>
        static void Visit(GrayImage g, BStruct r, Action<double, double> at)
        {
            if (r.Type == "Region")
            {
                int w = (int)Math.Round(r.W), h = (int)Math.Round(r.H);
                double t = Rad(r.Angle), cos = Math.Cos(t), sin = Math.Sin(t);
                for (int v = 0; v < h; v++)
                    for (int u = 0; u < w; u++)
                    {
                        double px = r.X + (u + 0.5) * cos - (v + 0.5) * sin, py = r.Y + (u + 0.5) * sin + (v + 0.5) * cos;
                        if (px < 0 || py < 0 || px > g.Width || py > g.Height) continue;
                        at(px, py);
                    }
                return;
            }
            var b = BoundsAny(r);
            for (int y = Math.Max(0, (int)Math.Floor(b[1])); y <= Math.Min(g.Height - 1, (int)Math.Ceiling(b[3])); y++)
                for (int x = Math.Max(0, (int)Math.Floor(b[0])); x <= Math.Min(g.Width - 1, (int)Math.Ceiling(b[2])); x++)
                    if (InsideAny(r, x + 0.5, y + 0.5)) at(x + 0.5, y + 0.5);
        }

        /// <summary>
        /// ExtractColorHistogram(Image, Fixture X, Y, Theta, Region X, Y, Width, Height, Angle, Curve, External Region, Show):
        /// histograms of R, G, B, H, S and I (channels 0-5) over the region, HSI on a 0-255 scale; HistMean(H, First, Last,
        /// Channel) and the other Hist* getters read one channel. A grey image counts as R = G = B.
        /// </summary>
        static BVal ExtractColorHistogram(BVal[] av)
        {
            var g = ImageOf(av.Length > 0 ? av[0] : null);
            if (g == null) return BVal.E("ExtractColorHistogram: no image");
            BStruct region;
            if (av.Length > 10 && av[10].Kind == BKind.Struct) region = av[10].Obj;
            else region = Place(new BStruct { Type = "Region", X = Arg(av, 4, 0), Y = Arg(av, 5, 0), W = Arg(av, 6, 0), H = Arg(av, 7, 0), Angle = Arg(av, 8, 0), Curve = Arg(av, 9, 0) }, FixtureOf(av, 1));
            var pr = new GrayImage { Width = g.Width, Height = g.Height, Px = g.R ?? g.Px };
            var pg = new GrayImage { Width = g.Width, Height = g.Height, Px = g.G ?? g.Px };
            var pb = new GrayImage { Width = g.Width, Height = g.Height, Px = g.B ?? g.Px };
            var ch = new int[6][];
            for (int k = 0; k < 6; k++) ch[k] = new int[256];
            long n = 0;
            Visit(g, region, (x, y) =>
            {
                int r = Bilinear(pr, x - 0.5, y - 0.5), gg = Bilinear(pg, x - 0.5, y - 0.5), b = Bilinear(pb, x - 0.5, y - 0.5);
                if (r < 0 || gg < 0 || b < 0) return;
                int hue, sat, inten;
                Hsi(r, gg, b, out hue, out sat, out inten);
                ch[0][r]++; ch[1][gg]++; ch[2][b]++; ch[3][hue]++; ch[4][sat]++; ch[5][inten]++;
                n++;
            });
            if (n == 0) return BVal.E("ExtractColorHistogram: the region holds no pixels of the image");
            return BVal.S(new BStruct { Type = "Histogram", Hist = ch[5], Channels = ch, Count = n });
        }

        /// <summary>Hue, saturation and intensity on 0-255 (hue: 0-360 degrees scaled to 0-255).</summary>
        internal static void Hsi(int r, int g, int b, out int h, out int s, out int i)
        {
            double sum = r + g + b, ii = sum / 3, mn = Math.Min(r, Math.Min(g, b));
            i = (int)Math.Round(ii);
            s = sum <= 0 ? 0 : (int)Math.Round(255 * (1 - 3 * mn / sum));
            double num = 0.5 * ((r - g) + (r - b)), den = Math.Sqrt((double)(r - g) * (r - g) + (double)(r - b) * (g - b));
            if (den < 1e-9) { h = 0; return; }
            double th = Deg(Math.Acos(Math.Max(-1, Math.Min(1, num / den))));
            if (b > g) th = 360 - th;
            h = (int)Math.Round(th / 360 * 255) % 256;
        }

        // ================================================================= image filters

        /// <summary>
        /// Filter(Image, Fixture X, Y, Theta, Region X, Y, Width, Height, Angle, Filter Type, Kernel Rows, Kernel Columns,
        /// Auto Threshold, Threshold, Min, Max, Gain, Smoothness, Show): a new image, the region filtered and the rest as it
        /// was. Kernel Rows is the height, Kernel Columns the width. Every documented type (0-15, 17-26), as the Filter help
        /// words them: Fill Dark (Light) Holes turn dark (light) pixels surrounded by lighter (darker) ones into the level
        /// around them, reaching back from the region's edge; Greyscale Distance is the distance from the threshold level
        /// (the region's mean with Auto Threshold; GetThresh reads it); Local Median Normalization is (pixel - local
        /// median) shifted right by one, plus 128; Optical Density inverts the pixel values on a logarithmic scale; Sharpen
        /// adds Gain times the difference from a smoothed copy. Checked against Vision Suite on two test images
        /// (2026-11-10, function-notes card): the gradients are plain differences of the two neighbours (11 across rows:
        /// horizontal edges; 12 across columns; 10 the larger of the two), High Pass is (pixel - local mean) shifted right
        /// by one, plus 128, Threshold Range puts white outside Min to Max (black when Min is above Max), Stretch rounds
        /// down, Greyscale Distance's automatic level is the automatic Binarize threshold, an even kernel is #ERR for every
        /// type, and GetThresh reads only a Binarize filter's Threshold parameter. Cognex's edge handling at the region's
        /// border is its own.
        /// </summary>
        static BVal FilterImage(BVal[] av, BenchEval ev)
        {
            var g = ImageOf(av.Length > 0 ? av[0] : null);
            if (g == null) return BVal.E("Filter: no image");
            var r = Place(new BStruct { Type = "Region", X = Arg(av, 4, 0), Y = Arg(av, 5, 0), W = Arg(av, 6, 0), H = Arg(av, 7, 0), Angle = Arg(av, 8, 0) }, FixtureOf(av, 1));
            int type = (int)Arg(av, 9, 0);
            int kr = Math.Max(1, Math.Min(25, (int)Arg(av, 10, 3))), kc = Math.Max(1, Math.Min(25, (int)Arg(av, 11, 3)));
            // an even kernel is an error whatever the type, the columns named first (as Vision Suite words it)
            if (kc % 2 == 0) return BVal.E("The Kernel Columns parameter must be an odd number.");
            if (kr % 2 == 0) return BVal.E("The Kernel Rows parameter must be an odd number.");
            bool auto = Arg(av, 12, 0) != 0;
            double thr = Arg(av, 13, 128), mn = Arg(av, 14, 0), mx = Arg(av, 15, 255), gain = Arg(av, 16, 1);
            // every documented type (function catalog): 0-15 and 17-26, there is no 16
            if (type < 0 || type > 26 || type == 16) return BVal.E("Input argument is out of range: Filter type " + type + " (0-15 or 17-26; there is no 16)");
            var b = Bounds(r);
            int pad = Math.Max(kr, kc) * 2 + 2;
            int x0 = Math.Max(0, (int)Math.Floor(b[0]) - pad), y0 = Math.Max(0, (int)Math.Floor(b[1]) - pad);
            int x1 = Math.Min(g.Width - 1, (int)Math.Ceiling(b[2]) + pad), y1 = Math.Min(g.Height - 1, (int)Math.Ceiling(b[3]) + pad);
            if (x1 < x0 || y1 < y0) return BVal.E("Filter: the region is off the image");
            int w = x1 - x0 + 1, h = y1 - y0 + 1;
            var src = new float[w * h];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) src[y * w + x] = g.Px[(y0 + y) * g.Width + x0 + x];
            var inside = new bool[w * h];
            var hist = new int[256];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    if (!Inside(r, x0 + x + 0.5, y0 + y + 0.5)) continue;
                    inside[y * w + x] = true;
                    hist[(int)src[y * w + x]]++;
                }
            float[] dst;
            double usedThr = double.NaN;
            switch (type)
            {
                case 0:
                    {
                        // GetThresh reads the Threshold parameter, also when the automatic one decides
                        double level = auto ? ImageTools.Otsu(hist) + 1 : thr;
                        usedThr = thr;
                        dst = src.Select(v => v >= level ? 255f : 0f).ToArray();
                        break;
                    }
                case 1: dst = Sub(Close(src, w, h, kr, kc), src); break;
                case 2: dst = src.Select(v => (float)Math.Max(mn, Math.Min(mx, v))).ToArray(); break;
                case 3: dst = Close(src, w, h, kr, kc); break;
                case 4: dst = MinMax(src, w, h, kr, kc, true); break;
                // Edge Magnitude: the difference between a dilation and an erosion
                case 5: dst = Sub(MinMax(src, w, h, kr, kc, true), MinMax(src, w, h, kr, kc, false)); break;
                case 10: dst = Gradient(src, w, h, 0); break;
                case 11: dst = Gradient(src, w, h, 1); break;
                case 12: dst = Gradient(src, w, h, 2); break;
                case 6:
                    {
                        var cdf = new double[256];
                        double total = hist.Sum(), acc = 0;
                        for (int k = 0; k < 256; k++) { acc += hist[k]; cdf[k] = total > 0 ? acc / total : 0; }
                        dst = src.Select(v => (float)Math.Round(255 * cdf[(int)v])).ToArray();
                        break;
                    }
                case 7: dst = MinMax(src, w, h, kr, kc, false); break;
                case 8: dst = FillHoles(src, inside, w, h, true); break;
                case 9: dst = FillHoles(src, inside, w, h, false); break;
                case 13:
                    {
                        // Greyscale Distance: each pixel's distance from the threshold level, either side of it (the help's
                        // example: 100 at threshold 25 gives 75); Auto Threshold takes the automatic Binarize threshold of the
                        // region (not its mean); GetThresh gives #ERR on this type
                        double level = auto ? ImageTools.Otsu(hist) + 1 : thr;
                        dst = src.Select(v => (float)Math.Abs(v - level)).ToArray();
                        break;
                    }
                // High Pass: the local mean (rounded) subtracted, the difference shifted right by one, plus 128
                case 14: { var lp = Box(src, w, h, kr, kc); dst = src.Select((v, k) => (float)(Math.Floor((v - Math.Round(lp[k], MidpointRounding.AwayFromZero)) / 2.0) + 128)).ToArray(); break; }
                case 15: dst = src.Select(v => 255 - v).ToArray(); break;
                case 17: dst = Median(src, w, h, kr, kc); break;
                // Local Median Normalization: the local median subtracted, the difference shifted right by one, plus 128
                case 18: { var med = Median(src, w, h, kr, kc); dst = src.Select((v, k) => (float)(Math.Floor((v - med[k]) / 2.0) + 128)).ToArray(); break; }
                case 19: dst = Box(src, w, h, kr, kc); break;
                case 20: { var top = Sub(src, Open(src, w, h, kr, kc)); var bot = Sub(Close(src, w, h, kr, kc), src); dst = top.Select((v, k) => Math.Max(v, bot[k])).ToArray(); break; }
                case 21: dst = Open(src, w, h, kr, kc); break;
                case 22:
                    {
                        // Optical Density, as the help writes it: 100 * log(255) - 100 * log(pixel)
                        dst = src.Select(v => (float)(100 * Math.Log10(255) - 100 * Math.Log10(Math.Max(1.0, v)))).ToArray();
                        break;
                    }
                case 23:
                    {
                        // Sharpen: Gain 0-10 (default 1) times the difference from a smoothed copy, which is rounded first;
                        // Smoothness 1-4 (default 1) is the reach of the smoothing in pixels (SharpenKernel). The Threshold
                        // changed nothing in Vision Suite (0, 40 and 255 gave the same picture)
                        int smooth = (int)Math.Max(1, Math.Min(4, Math.Round(Arg(av, 17, 1))));
                        var lp = Smooth(src, w, h, SharpenKernel(smooth));
                        double gn = Math.Max(0, Math.Min(10, gain));
                        dst = src.Select((v, k) => (float)(v + gn * (v - Math.Floor(lp[k] + 0.5)))).ToArray();
                        break;
                    }
                case 24:
                    {
                        // Stretch: Min to Max onto 0 to 255, rounded down (Auto Threshold is not one of its parameters)
                        double span = Math.Max(1, mx - mn);
                        dst = src.Select(v => (float)Math.Floor(255 * (v - mn) / span)).ToArray();
                        break;
                    }
                case 25:
                    {
                        // Threshold Range: from Min to Max (both included) a pixel keeps its value and the rest turns white;
                        // with Auto Threshold the band turns black instead. Min above Max swaps the two colours
                        double lo = Math.Min(mn, mx), hi = Math.Max(mn, mx);
                        float outside = mn > mx ? 0f : 255f;
                        dst = src.Select(v => v >= lo && v <= hi ? (auto ? 255f - outside : v) : outside).ToArray();
                        break;
                    }
                default: dst = Sub(src, Open(src, w, h, kr, kc)); break;   // 26 top hat
            }
            var outImg = new GrayImage { Width = g.Width, Height = g.Height, Px = (byte[])g.Px.Clone(), Format = g.Format };
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    if (!inside[y * w + x]) continue;
                    double v = dst[y * w + x];
                    outImg.Px[(y0 + y) * g.Width + x0 + x] = (byte)Math.Max(0, Math.Min(255, Math.Floor(v + 0.5)));
                }
            var res = new BStruct { Type = "Image", Image = outImg, F = new Dictionary<string, double>() };
            if (!double.IsNaN(usedThr)) res.F["thresh"] = usedThr;
            return BVal.S(res);
        }

        /// <summary>Fill Dark Holes (dark = true) or Fill Light Holes: a hole is a darker (lighter) area that does not
        /// reach the edge of the filter region; it is raised (lowered) to the level around it. A grey reconstruction from
        /// the region's edge, in forward and backward passes until nothing changes.</summary>
        static float[] FillHoles(float[] s, bool[] inside, int w, int h, bool dark)
        {
            var src = dark ? s : s.Select(v => 255f - v).ToArray();
            var m = new float[src.Length];
            Func<int, int, bool> edge = (x, y) => x == 0 || y == 0 || x == w - 1 || y == h - 1 ||
                                                  !inside[y * w + x - 1] || !inside[y * w + x + 1] || !inside[(y - 1) * w + x] || !inside[(y + 1) * w + x];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int k = y * w + x;
                    m[k] = !inside[k] || edge(x, y) ? src[k] : 255f;
                }
            for (int pass = 0; pass < 500; pass++)
            {
                bool changed = false;
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int k = y * w + x;
                        if (!inside[k]) continue;
                        float v = m[k];
                        if (x > 0 && inside[k - 1]) v = Math.Min(v, m[k - 1]);
                        if (y > 0 && inside[k - w]) v = Math.Min(v, m[k - w]);
                        v = Math.Max(v, src[k]);
                        if (v != m[k]) { m[k] = v; changed = true; }
                    }
                for (int y = h - 1; y >= 0; y--)
                    for (int x = w - 1; x >= 0; x--)
                    {
                        int k = y * w + x;
                        if (!inside[k]) continue;
                        float v = m[k];
                        if (x < w - 1 && inside[k + 1]) v = Math.Min(v, m[k + 1]);
                        if (y < h - 1 && inside[k + w]) v = Math.Min(v, m[k + w]);
                        v = Math.Max(v, src[k]);
                        if (v != m[k]) { m[k] = v; changed = true; }
                    }
                if (!changed) break;
            }
            return dark ? m : m.Select(v => 255f - v).ToArray();
        }

        /// <summary>A Gaussian smoothing of standard deviation sigma (pixels), in two passes, edges repeated.</summary>
        static float[] Sub(float[] a, float[] b) { var r = new float[a.Length]; for (int k = 0; k < a.Length; k++) r[k] = a[k] - b[k]; return r; }
        static float[] Open(float[] s, int w, int h, int kr, int kc) { return MinMax(MinMax(s, w, h, kr, kc, false), w, h, kr, kc, true); }
        static float[] Close(float[] s, int w, int h, int kr, int kc) { return MinMax(MinMax(s, w, h, kr, kc, true), w, h, kr, kc, false); }

        /// <summary>Grey dilation (max) or erosion (min) over a kr x kc rectangle, in two passes.</summary>
        static float[] MinMax(float[] s, int w, int h, int kr, int kc, bool max)
        {
            var t = new float[s.Length];
            int rc = kc / 2, rr = kr / 2;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float m = s[y * w + x];
                    for (int d = -rc; d <= rc; d++) { int xx = Math.Max(0, Math.Min(w - 1, x + d)); float v = s[y * w + xx]; m = max ? Math.Max(m, v) : Math.Min(m, v); }
                    t[y * w + x] = m;
                }
            var o = new float[s.Length];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float m = t[y * w + x];
                    for (int d = -rr; d <= rr; d++) { int yy = Math.Max(0, Math.Min(h - 1, y + d)); float v = t[yy * w + x]; m = max ? Math.Max(m, v) : Math.Min(m, v); }
                    o[y * w + x] = m;
                }
            return o;
        }

        /// <summary>The mean over a kr x kc rectangle (low pass), in two running-sum passes.</summary>
        static float[] Box(float[] s, int w, int h, int kr, int kc)
        {
            var t = new float[s.Length];
            int rc = kc / 2, rr = kr / 2;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    double a = 0;
                    for (int d = -rc; d <= rc; d++) a += s[y * w + Math.Max(0, Math.Min(w - 1, x + d))];
                    t[y * w + x] = (float)(a / kc);
                }
            var o = new float[s.Length];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    double a = 0;
                    for (int d = -rr; d <= rr; d++) a += t[Math.Max(0, Math.Min(h - 1, y + d)) * w + x];
                    o[y * w + x] = (float)(a / kr);
                }
            return o;
        }

        /// <summary>The median over a kr x kc rectangle, with a histogram slid along each row.</summary>
        static float[] Median(float[] s, int w, int h, int kr, int kc)
        {
            var o = new float[s.Length];
            int rc = kc / 2, rr = kr / 2, total = kr * kc, half = total / 2;
            var hist = new int[256];
            for (int y = 0; y < h; y++)
            {
                Array.Clear(hist, 0, 256);
                for (int dy = -rr; dy <= rr; dy++)
                    for (int dx = -rc; dx <= rc; dx++)
                        hist[(int)s[Math.Max(0, Math.Min(h - 1, y + dy)) * w + Math.Max(0, Math.Min(w - 1, dx))]]++;
                for (int x = 0; x < w; x++)
                {
                    if (x > 0)
                        for (int dy = -rr; dy <= rr; dy++)
                        {
                            int row = Math.Max(0, Math.Min(h - 1, y + dy)) * w;
                            hist[(int)s[row + Math.Max(0, Math.Min(w - 1, x - rc - 1))]]--;
                            hist[(int)s[row + Math.Max(0, Math.Min(w - 1, x + rc))]]++;
                        }
                    int acc = 0, m = 0;
                    for (; m < 255; m++) { acc += hist[m]; if (acc > half) break; }
                    o[y * w + x] = m;
                }
            }
            return o;
        }

        /// <summary>Sobel magnitude (0), |horizontal| (1) or |vertical| (2) gradient, scaled to 0-255.</summary>
        /// <summary>The gradient filters as Vision Suite makes them: the difference of the two neighbours across the rows
        /// (which 1: Gradient Horizontal, bright on horizontal edges), across the columns (2: Gradient Vertical), or the
        /// larger of the two (0: Gradient Full). A step of 100 grey levels reads 100 on both sides of it.</summary>
        static float[] Gradient(float[] s, int w, int h, int which)
        {
            var o = new float[s.Length];
            Func<int, int, float> at = (x, y) => s[Math.Max(0, Math.Min(h - 1, y)) * w + Math.Max(0, Math.Min(w - 1, x))];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float gx = Math.Abs(at(x + 1, y) - at(x - 1, y)), gy = Math.Abs(at(x, y + 1) - at(x, y - 1));
                    o[y * w + x] = which == 1 ? gy : which == 2 ? gx : Math.Max(gx, gy);
                }
            return o;
        }

        /// <summary>
        /// Sharpen's smoothing, from the picture of one bright pixel in Vision Suite: Smoothness 1 is 1-6-1 over 8,
        /// 2 is 1-4-6-4-1 over 16 (both exact), 3 reaches three pixels (6-15-27-32-27-15-6 over 128 fits every value
        /// read) and 4 four pixels (close to a Gaussian of sigma 2.3). Used along the rows, then along the columns.
        /// </summary>
        static double[] SharpenKernel(int smoothness)
        {
            double[] k;
            switch (smoothness)
            {
                case 1: k = new double[] { 1, 6, 1 }; break;
                case 2: k = new double[] { 1, 4, 6, 4, 1 }; break;
                case 3: k = new double[] { 6, 15, 27, 32, 27, 15, 6 }; break;
                default: k = Enumerable.Range(-4, 9).Select(i => Math.Exp(-i * i / (2 * 2.3 * 2.3))).ToArray(); break;
            }
            double total = k.Sum();
            return k.Select(x => x / total).ToArray();
        }

        static float[] Smooth(float[] s, int w, int h, double[] k)
        {
            int r = k.Length / 2;
            var t = new float[s.Length];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    double a = 0;
                    for (int i = -r; i <= r; i++) a += k[i + r] * s[y * w + Math.Max(0, Math.Min(w - 1, x + i))];
                    t[y * w + x] = (float)a;
                }
            var o = new float[s.Length];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    double a = 0;
                    for (int i = -r; i <= r; i++) a += k[i + r] * t[Math.Max(0, Math.Min(h - 1, y + i)) * w + x];
                    o[y * w + x] = (float)a;
                }
            return o;
        }
    }
}
