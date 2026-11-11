using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace IsvsMcp
{
    /// <summary>The bench's function library: what each In-Sight function computes, for the ones the bench works out.</summary>
    public static partial class Bench
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        internal static double Num(BVal v)
        {
            switch (v.Kind)
            {
                case BKind.Number: return v.Num;
                case BKind.Empty: return 0;
                case BKind.Text:
                    double d;
                    return double.TryParse(v.Text, NumberStyles.Float, Inv, out d) ? d : double.NaN;
                case BKind.Struct:
                    // a Count reads as its count in arithmetic
                    return v.Obj.F != null && v.Obj.F.ContainsKey("value") ? v.Obj.F["value"] : double.NaN;
                default: return double.NaN;
            }
        }

        static BVal FirstError(IEnumerable<BVal> vals)
        {
            foreach (var v in vals)
            {
                if (v.IsError) return v;
                if (v.Kind == BKind.List) { var e = FirstError(v.Items); if (e != null) return e; }
            }
            return null;
        }

        static List<BVal> Flat(IEnumerable<BVal> vals)
        {
            var res = new List<BVal>();
            foreach (var v in vals) { if (v.Kind == BKind.List) res.AddRange(Flat(v.Items)); else res.Add(v); }
            return res;
        }

        static BVal NumErr(string fn, BVal v) { return BVal.E(fn + ": '" + v.Show() + "' is not a number"); }

        // ================================================================= evaluation

        internal static BVal Eval(Node n, BenchEval ev)
        {
            if (n == null) return BVal.EmptyVal;
            var num = n as NumNode;
            if (num != null) return BVal.N(num.V);
            var str = n as StrNode;
            if (str != null) return BVal.T(str.V);
            var r = n as RefNode;
            if (r != null) return ev.Value(r.Addr);
            var g = n as RangeNode;
            if (g != null)
            {
                var items = new List<BVal>();
                for (int row = g.R1; row <= g.R2; row++) for (int col = g.C1; col <= g.C2; col++) items.Add(ev.Value(CellAddr.Format(col, row)));
                return BVal.L(items);
            }
            var u = n as UnNode;
            if (u != null)
            {
                var x = Eval(u.X, ev);
                if (x.IsError) return x;
                if (u.Op == "+") return x;
                double d = Num(x);
                if (double.IsNaN(d)) return NumErr(u.Op, x);
                switch (u.Op)
                {
                    case "!": return BVal.B(d == 0);
                    default: return BVal.N(-d);
                }
            }
            var b = n as BinNode;
            if (b != null) return Binary(b.Op, Eval(b.A, ev), Eval(b.B, ev));
            var c = (CallNode)n;
            return Call(c.Name, c.Args, ev);
        }

        static BVal Binary(string op, BVal a, BVal b)
        {
            if (a.IsError) return a;
            if (b.IsError) return b;
            if ((op == "==" || op == "!=") && a.Kind == BKind.Text && b.Kind == BKind.Text)
                return BVal.B((a.Text == b.Text) == (op == "=="));
            double x = Num(a), y = Num(b);
            if (double.IsNaN(x)) return NumErr(op, a);
            if (double.IsNaN(y)) return NumErr(op, b);
            switch (op)
            {
                case "+": return BVal.N(x + y);
                case "-": return BVal.N(x - y);
                case "*": return BVal.N(x * y);
                case "/": return y == 0 ? BVal.E("division by zero") : BVal.N(x / y);
                case "==": return BVal.B(x == y);
                case "!=": return BVal.B(x != y);
                case "<": return BVal.B(x < y);
                case ">": return BVal.B(x > y);
                case "<=": return BVal.B(x <= y);
                case ">=": return BVal.B(x >= y);
                case "&&": return BVal.B(x != 0 && y != 0);
                case "||": return BVal.B(x != 0 || y != 0);
                default: return BVal.E("operator " + op + " is not modelled on the bench");
            }
        }

        static BVal[] Args(List<Node> args, BenchEval ev)
        {
            var res = new BVal[args.Count];
            for (int i = 0; i < args.Count; i++) res[i] = Eval(args[i], ev);
            return res;
        }

        static double Arg(BVal[] a, int i, double fallback)
        {
            if (i >= a.Length) return fallback;
            double d = Num(a[i]);
            return double.IsNaN(d) ? fallback : d;
        }

        static List<double> Numbers(IEnumerable<BVal> vals, bool skipEmpty)
        {
            var res = new List<double>();
            foreach (var v in Flat(vals))
            {
                if (v.Kind == BKind.Empty && skipEmpty) continue;
                double d = Num(v);
                if (!double.IsNaN(d)) res.Add(d);
            }
            return res;
        }

        static double Deg(double rad) { return rad * 180 / Math.PI; }
        static double Rad(double deg) { return deg * Math.PI / 180; }

        static BVal Call(string name, List<Node> args, BenchEval ev)
        {
            var fn = name.ToLowerInvariant();
            // loops and values kept between images (BenchState.cs)
            if (fn == "repeat" || fn == "repeatuntil") return Loop(name, fn, args, ev);
            if (IsStateful(name)) return Stateful(name, fn, args, ev);
            // events, outputs and inputs (BenchComms.cs): an Event, a Button or a read takes its value from inputs=
            if (fn == "event" || fn == "button" || IsInput(name))
            {
                var given = ev.Sheet.InputOf(ev.CurrentAddr, ev.Result.Image);
                if (given != null) return IsInput(name) ? InputValue(name, fn, args, ev, given) : given;
                if (IsInput(name)) return BVal.E("no input on the bench: give it with inputs={\"" + (ev.CurrentAddr ?? name) + "\": ...}");
            }
            if (IsComms(name)) return Comms(name, fn, args, ev);
            // functions that look at errors or at the reference itself, not at the value
            switch (fn)
            {
                case "counterror":
                    {
                        int n = 0;
                        foreach (var a in args) foreach (var v in Flat(new[] { Eval(a, ev) })) if (v.IsError) n++;
                        return BVal.N(n);
                    }
                case "errfree":
                    {
                        if (args.Count != 1) return BVal.E("ErrFree takes one cell or range");
                        var v = Eval(args[0], ev);
                        if (v.Kind == BKind.List) return BVal.L(v.Items.Select(x => x.IsError ? BVal.EmptyVal : x).ToList());
                        return v.IsError ? BVal.EmptyVal : v;
                    }
                case "column":
                case "row":
                    {
                        var r = args.Count > 0 ? args[0] as RefNode : null;
                        if (r == null) return BVal.E(name + " takes a cell");
                        int col, row;
                        CellAddr.TryParse(r.Addr, out col, out row);
                        return BVal.N(fn == "row" ? row : col);
                    }
                case "geterrorstring":
                    {
                        var v = args.Count > 0 ? Eval(args[0], ev) : BVal.EmptyVal;
                        return BVal.T(v.IsError ? v.Text : "");
                    }
                case "getstring":
                    return GetString(args, ev);
                case "editregion":
                case "editcompositeregion":
                case "editpoint":
                    return EditRegionValue(fn, args, ev);
            }
            if (IsControl(name))
            {
                var c = ev.Sheet.CellAt(ev.CurrentAddr);
                var o = ev.Sheet.OverrideOf(Norm(ev.CurrentAddr));
                if (o != null) return o;
                return ControlValue(ev.Sheet, c, name) ?? BVal.N(0);
            }
            var av = Args(args, ev);
            // graphics draw only: an error in an argument makes the cell #ERR, nothing reads its value
            if (IsGraphicFunction(fn))
            {
                var e = FirstError(av);
                return e ?? BVal.S(new BStruct { Type = "Graphic" });
            }
            var err = FirstError(av);
            if (err != null) return err;
            switch (fn)
            {
                case "acquireimage": return BVal.S(new BStruct { Type = "Image", Image = ev.Image });
                // ---- logic
                case "and": return BVal.B(Numbers(av, false).All(x => x != 0));
                case "or": return BVal.B(Numbers(av, false).Any(x => x != 0));
                case "not": return BVal.B(Arg(av, 0, 0) == 0);
                case "if":
                    if (av.Length < 2) return BVal.E("If needs a condition and a value");
                    return Arg(av, 0, 0) != 0 ? av[1] : (av.Length > 2 ? av[2] : BVal.N(0));
                case "inrange":
                    {
                        double v = Arg(av, 0, double.NaN), lo = Arg(av, 1, 0), hi = Arg(av, 2, 0);
                        return BVal.B(v >= Math.Min(lo, hi) && v <= Math.Max(lo, hi));
                    }
                case "intolerance":
                    {
                        double act = Arg(av, 0, 0), exp = Arg(av, 1, 0), tol = Arg(av, 2, 0), margin = Arg(av, 3, 0);
                        return BVal.B(Math.Abs(act - exp) <= Math.Abs(exp) * tol / 100 + margin);
                    }
                case "bitand": return BVal.N(Numbers(av, false).Select(x => (long)x).Aggregate(-1L, (p, q) => p & q));
                case "bitor": return BVal.N(Numbers(av, false).Select(x => (long)x).Aggregate(0L, (p, q) => p | q));
                case "bitxor": return BVal.N(Numbers(av, false).Select(x => (long)x).Aggregate(0L, (p, q) => p ^ q));
                case "bitnot": return BVal.N(~(int)Arg(av, 0, 0));
                // ---- lookup
                case "choose":
                    {
                        int i = (int)Math.Floor(Arg(av, 0, -1));
                        return i >= 0 && i + 1 < av.Length ? av[i + 1] : BVal.E("Choose: index " + i + " is outside the " + (av.Length - 1) + " values");
                    }
                case "switch":
                    {
                        if (av.Length < 2) return BVal.E("Switch needs a case and a default");
                        for (int k = 2; k + 1 < av.Length; k += 2)
                            if (Same(av[0], av[k])) return av[k + 1];
                        return av[1];
                    }
                case "maxi":
                case "mini":
                    {
                        var xs = Numbers(av, true);
                        if (xs.Count == 0) return BVal.E(name + " has no values");
                        double best = fn == "maxi" ? xs.Max() : xs.Min();
                        return BVal.N(xs.IndexOf(best));
                    }
                case "nthmaxi":
                case "nthmini":
                case "nthmax":
                case "nthmin":
                    {
                        int k = (int)Arg(av, 0, 0);
                        var xs = Numbers(av.Skip(1), true);
                        if (k < 0 || k >= xs.Count) return BVal.E(name + ": N is outside the values");
                        var order = Enumerable.Range(0, xs.Count).OrderBy(i => fn.Contains("max") ? -xs[i] : xs[i]).ToList();
                        return fn.EndsWith("i") ? BVal.N(order[k]) : BVal.N(xs[order[k]]);
                    }
                // ---- math
                case "abs": return BVal.N(Math.Abs(Arg(av, 0, 0)));
                case "exp": return BVal.N(Math.Exp(Arg(av, 0, 0)));
                case "int":
                case "rounddown": return BVal.N(Math.Floor(Arg(av, 0, 0)));
                case "roundup": return BVal.N(Math.Ceiling(Arg(av, 0, 0)));
                case "round": return BVal.N(Math.Round(Arg(av, 0, 0), MidpointRounding.AwayFromZero));
                case "trunc": return BVal.N(Math.Truncate(Arg(av, 0, 0)));
                case "mod":
                    {
                        double y = Arg(av, 1, 0);
                        return y == 0 ? BVal.E("Mod by zero") : BVal.N(Arg(av, 0, 0) % y);
                    }
                case "power": return BVal.N(Math.Pow(Arg(av, 0, 0), Arg(av, 1, 1)));
                case "sqrt":
                    {
                        double x = Arg(av, 0, 0);
                        return x < 0 ? BVal.E("Sqrt of a negative number") : BVal.N(Math.Sqrt(x));
                    }
                case "sum": return BVal.N(Numbers(av, false).Sum());
                // ---- statistics
                case "max":
                case "min":
                case "mean":
                case "sdev":
                case "sdevunbiased":
                    {
                        var xs = Numbers(av, true);
                        if (xs.Count == 0) return BVal.E(name + " has no values");
                        if (fn == "max") return BVal.N(xs.Max());
                        if (fn == "min") return BVal.N(xs.Min());
                        double m = xs.Average();
                        if (fn == "mean") return BVal.N(m);
                        double ss = xs.Sum(x => (x - m) * (x - m));
                        // as the In-Sight catalog words them: SDev divides by N-1, SDevUnbiased by N
                        int div = fn == "sdev" ? xs.Count - 1 : xs.Count;
                        return div <= 0 ? BVal.N(0) : BVal.N(Math.Sqrt(ss / div));
                    }
                // ---- trigonometry (degrees)
                case "sin": return BVal.N(Math.Sin(Rad(Arg(av, 0, 0))));
                case "cos": return BVal.N(Math.Cos(Rad(Arg(av, 0, 0))));
                case "tan": return BVal.N(Math.Tan(Rad(Arg(av, 0, 0))));
                case "asin": return BVal.N(Deg(Math.Asin(Arg(av, 0, 0))));
                case "acos": return BVal.N(Deg(Math.Acos(Arg(av, 0, 0))));
                case "atan": return BVal.N(Deg(Math.Atan(Arg(av, 0, 0))));
                case "atan2": return BVal.N(Deg(Math.Atan2(Arg(av, 0, 0), Arg(av, 1, 1))));
                case "degrees": return BVal.N(Deg(Arg(av, 0, 0)));
                case "radians": return BVal.N(Rad(Arg(av, 0, 0)));
                // ---- text
                case "concatenate": return BVal.T(string.Concat(Flat(av).Select(x => x.Show()).ToArray()));
                case "stringf":
                case "formatstring":
                    if (av.Length == 0 || av[0].Kind != BKind.Text) return BVal.E(name + " needs a format text");
                    return Printf(av[0].Text, av.Skip(1).ToList());
                case "len": return BVal.N(Text(av, 0).Length);
                case "lower": return BVal.T(Text(av, 0).ToLowerInvariant());
                case "upper": return BVal.T(Text(av, 0).ToUpperInvariant());
                case "trim": return BVal.T(System.Text.RegularExpressions.Regex.Replace(Text(av, 0), @"[\s\x00-\x1f]+", " ").Trim());
                case "exact": return BVal.B(Text(av, 0) == Text(av, 1));
                case "left": { var s = Text(av, 0); int k = Math.Max(0, Math.Min(s.Length, (int)Arg(av, 1, 1))); return BVal.T(s.Substring(0, k)); }
                case "right": { var s = Text(av, 0); int k = Math.Max(0, Math.Min(s.Length, (int)Arg(av, 1, 1))); return BVal.T(s.Substring(s.Length - k)); }
                case "mid":
                    {
                        var s = Text(av, 0);
                        int st = Math.Max(0, (int)Arg(av, 1, 0)), k = Math.Max(0, (int)Arg(av, 2, 1));
                        return st >= s.Length ? BVal.T("") : BVal.T(s.Substring(st, Math.Min(k, s.Length - st)));
                    }
                case "find":
                    {
                        int at = Text(av, 1).IndexOf(Text(av, 0), Math.Max(0, Math.Min(Text(av, 1).Length, (int)Arg(av, 2, 0))), StringComparison.Ordinal);
                        return at < 0 ? BVal.E("Find: not found") : BVal.N(at);
                    }
                case "replace":
                    {
                        var s = Text(av, 0);
                        int st = Math.Max(0, Math.Min(s.Length, (int)Arg(av, 1, 0))), k = Math.Max(0, Math.Min(s.Length - st, (int)Arg(av, 2, 0)));
                        return BVal.T(s.Substring(0, st) + Text(av, 3) + s.Substring(st + k));
                    }
                case "substitute":
                    {
                        var s = Text(av, 0);
                        var old = Text(av, 1);
                        if (old.Length == 0) return BVal.T(s);
                        if (av.Length < 4) return BVal.T(s.Replace(old, Text(av, 2)));
                        int nth = (int)Arg(av, 3, 0), from = 0;
                        for (int k = 0; k <= nth; k++)
                        {
                            int at = s.IndexOf(old, from, StringComparison.Ordinal);
                            if (at < 0) return BVal.T(s);
                            if (k == nth) return BVal.T(s.Substring(0, at) + Text(av, 2) + s.Substring(at + old.Length));
                            from = at + old.Length;
                        }
                        return BVal.T(s);
                    }
                case "token":
                    {
                        var parts = Text(av, 0).Split(new[] { Text(av, 1) }, StringSplitOptions.None);
                        int k = (int)Arg(av, 2, 0);
                        return k >= 0 && k < parts.Length ? BVal.T(parts[k]) : BVal.E("Token: no field " + k);
                    }
                case "code":
                    {
                        var s = Text(av, 0);
                        int k = (int)Arg(av, 1, 0);
                        return k >= 0 && k < s.Length ? BVal.N(s[k]) : BVal.E("Code: no character " + k);
                    }
                case "value":
                    {
                        double d;
                        return double.TryParse(Text(av, 0).Trim(), NumberStyles.Float, Inv, out d) ? BVal.N(d) : BVal.E("Value: '" + Text(av, 0) + "' is not a number");
                    }
                case "strtol":
                    {
                        var s = Text(av, 0).Trim();
                        try
                        {
                            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) return BVal.N(Convert.ToInt64(s.Substring(2), 16));
                            if (s.Length > 1 && s.StartsWith("0")) return BVal.N(Convert.ToInt64(s.Substring(1), 8));
                            return BVal.N(long.Parse(s, Inv));
                        }
                        catch (Exception) { return BVal.E("Strtol: '" + s + "' is not an integer"); }
                    }
                // ---- structures
                case "region":
                    {
                        var f = FixtureOf(av, 1);
                        return BVal.S(Place(new BStruct { Type = "Region", X = Arg(av, 4, 0), Y = Arg(av, 5, 0), W = Arg(av, 6, 0), H = Arg(av, 7, 0), Angle = Arg(av, 8, 0), Curve = Arg(av, 9, 0) }, f));
                    }
                case "annulus":
                    return BVal.S(Place(new BStruct { Type = "Annulus", X = Arg(av, 4, 0), Y = Arg(av, 5, 0), R1 = Arg(av, 6, 0), R2 = Arg(av, 7, 0) }, FixtureOf(av, 1)));
                case "circle":
                    return BVal.S(Place(new BStruct { Type = "Circle", X = Arg(av, 4, 0), Y = Arg(av, 5, 0), R1 = Arg(av, 6, 0) }, FixtureOf(av, 1)));
                case "point":
                    return BVal.S(Place(new BStruct { Type = "Point", X = Arg(av, 4, 0), Y = Arg(av, 5, 0) }, FixtureOf(av, 1)));
                case "cross":
                    return BVal.S(Place(new BStruct { Type = "Cross", X = Arg(av, 4, 0), Y = Arg(av, 5, 0), Angle = Arg(av, 6, 0), W = Arg(av, 7, 0), H = Arg(av, 8, 0) }, FixtureOf(av, 1)));
                case "line":
                    return BVal.S(Place(new BStruct { Type = "Line", X = Arg(av, 4, 0), Y = Arg(av, 5, 0), X1 = Arg(av, 6, 0), Y1 = Arg(av, 7, 0) }, FixtureOf(av, 1)));
                case "fixture":
                    return BVal.S(new BStruct { Type = "Fixture", X = Arg(av, 1, 0), Y = Arg(av, 2, 0), Angle = Arg(av, 3, 0) });
                // ---- geometry from numbers
                case "pointtopointdistance":
                    return BVal.N(Math.Sqrt(Sq(Arg(av, 2, 0) - Arg(av, 0, 0)) + Sq(Arg(av, 3, 0) - Arg(av, 1, 0))));
                case "pointtopointangle":
                    return BVal.N(Deg(Math.Atan2(Arg(av, 3, 0) - Arg(av, 1, 0), Arg(av, 2, 0) - Arg(av, 0, 0))));
                case "pointtopoint":
                    {
                        double x0 = Arg(av, 1, 0), y0 = Arg(av, 2, 0), x1 = Arg(av, 3, 0), y1 = Arg(av, 4, 0);
                        return BVal.S(new BStruct { Type = "Distance", X = (x0 + x1) / 2, Y = (y0 + y1) / 2, Dist = Math.Sqrt(Sq(x1 - x0) + Sq(y1 - y0)), Angle = Deg(Math.Atan2(y1 - y0, x1 - x0)) });
                    }
                case "pointtocircle":
                    {
                        double d = Math.Sqrt(Sq(Arg(av, 1, 0) - Arg(av, 3, 0)) + Sq(Arg(av, 2, 0) - Arg(av, 4, 0))) - Arg(av, 5, 0);
                        return BVal.S(new BStruct { Type = "Distance", Dist = d, X = Arg(av, 1, 0), Y = Arg(av, 2, 0) });
                    }
                case "circletocircle":
                    {
                        double d = Math.Sqrt(Sq(Arg(av, 1, 0) - Arg(av, 4, 0)) + Sq(Arg(av, 2, 0) - Arg(av, 5, 0))) - Arg(av, 3, 0) - Arg(av, 6, 0);
                        return BVal.S(new BStruct { Type = "Distance", Dist = d });
                    }
                case "pointtoline":
                    {
                        if (av.Length < 4 || av[3].Kind != BKind.Struct || av[3].Obj.Type != "Line") return BVal.E("PointToLine needs a Line");
                        var l = av[3].Obj;
                        double dx = l.X1 - l.X, dy = l.Y1 - l.Y, len = Math.Sqrt(dx * dx + dy * dy);
                        if (len == 0) return BVal.E("PointToLine: the line has no length");
                        double d = Math.Abs((Arg(av, 1, 0) - l.X) * dy - (Arg(av, 2, 0) - l.Y) * dx) / len;
                        return BVal.S(new BStruct { Type = "Distance", Dist = d, X = Arg(av, 1, 0), Y = Arg(av, 2, 0) });
                    }
                // ---- getters
                case "getx": case "gety": case "getangle": case "getwidth": case "getheight": case "getcurve": case "getradius":
                case "getnfound": case "getscore": case "getscale": case "getdistance": case "getarea": case "getcount": case "getnsubregions":
                case "gettrained": case "getperimeter": case "getelongation": case "getholes": case "getcolor": case "getminx": case "getmaxx":
                case "getminy": case "getmaxy": case "getthresh": case "getchi2": case "getsigma": case "getnpointsused": case "getnpointused":
                case "getmaxdist": case "getmaxdistindex": case "getcontrast":
                case "getvalue": case "getlatest": case "getmean": case "getmin": case "getmax": case "getsum": case "getsdev":
                case "getrange": case "getvariance": case "getnumsamples": case "geterrorcount": case "getpasscount": case "getfailcount":
                case "gettotalcount":
                    return Getter(name, fn, av);
                case "extracthistogram":
                    return ExtractHistogram(av, ev);
                // ---- the bench's own versions of Cognex tools (BenchTools.cs)
                case "trainpatmaxredline": return TrainPattern(av, ev);
                case "findpatmaxredline": return FindPattern(av, ev);
                case "detectblobs": return DetectBlobs(av, ev);
                case "boundingrectangle": return BoundingRectangle(av);
                case "findline": return FindLine(av, ev);
                case "findcircle": return FindCircle(av);
                case "filter": return FilterImage(av, ev);
                case "linefromnpoints": return LineFromPoints(av);
                case "circlefromnpoints": return CircleFromPoints(av);
                case "linetoline": return LineToLine(av);
                case "linetocircle": return LineToCircle(av);
                case "midlinetomidline": return MidLineToMidLine(av);
                case "segmentfromlines": return SegmentFromLines(av);
                case "fixtures": return FixturesOf(av);
                case "sortblobs": return SortBlobs(av, ev);
                case "getpixelvalue": return PixelValue(av);
                case "extractcolorhistogram": return ExtractColorHistogram(av);
            }
            if (fn.StartsWith("hist")) return HistFunction(name, fn, av);
            return BVal.E("needs Vision Suite: " + name);
        }

        static double Sq(double x) { return x * x; }

        static bool Same(BVal a, BVal b)
        {
            if (a.Kind == BKind.Text || b.Kind == BKind.Text) return a.Show() == b.Show();
            return Num(a) == Num(b);
        }

        static string Text(BVal[] a, int i)
        {
            if (i >= a.Length) return "";
            return a[i].Kind == BKind.Text ? a[i].Text : a[i].Show();
        }

        // ================================================================= controls

        /// <summary>A control's value as the design or the saved job holds it (null when it cannot be read).</summary>
        internal static BVal ControlValue(BenchSheet bs, Cell c, string name)
        {
            if (c == null) return null;
            var fn = name.ToLowerInvariant();
            var st = c.State as JsonObject;
            switch (fn)
            {
                case "editint":
                case "editfloat":
                    if (st != null && st.Has("value")) return BVal.N(st.Num("value"));
                    if (c.Result is JsonNumber) return BVal.N(((JsonNumber)c.Result).Value);
                    return null;
                case "checkbox":
                case "listbox":
                    {
                        var bytes = StateBytes(st);
                        if (bytes != null && bytes.Length >= 4) return BVal.N(BitConverter.ToInt32(bytes, 0));
                        if (c.Result is JsonNumber) return BVal.N(((JsonNumber)c.Result).Value);
                        return null;
                    }
                case "button": return BVal.N(0);
                case "editstring":
                    if (c.Result is string) return BVal.T((string)c.Result);
                    return BVal.T("");
                case "editregion":
                case "editcompositeregion":
                    {
                        // the region relative to its fixture: what the engineer dragged, whatever the image
                        var rel = DecodeRegion(fn, StateBytes(st), false);
                        return rel == null ? null : BVal.S(rel);
                    }
                case "editpoint":
                    {
                        var call = SafeNode(bs, c) as CallNode;
                        var nameArg = call != null && call.Args.Count > 5 ? call.Args[5] as StrNode : null;
                        var p = DecodePoint(StateBytes(st), nameArg == null ? null : nameArg.V);
                        return p == null ? null : BVal.S(p);
                    }
            }
            return null;
        }

        /// <summary>
        /// An EditPoint state, read only when it has exactly the layout of an EditRegion's with two floats a set: Y, X
        /// relative to the fixture, Y, X in the image, int32 name length, the name the formula gives, int32 0. The
        /// playbook decodes EditRegion and EditCompositeRegion states, not EditPoint's, so the point is marked
        /// approximate (Note) until a Vision Suite recording confirms it; any other layout is not read.
        /// </summary>
        /// <summary>
        /// An EditPoint state: the point's Y and X relative to its fixture (floats), the same in image coordinates, the
        /// name's length and bytes, and 0. Checked on two of the user's jobs against the GetX and GetY cells beside the
        /// control (2026-11-11: 598.333 / 155 and 561.34 / 502.423). A name given in the formula must match the stored
        /// one; a name from another cell is taken as stored.
        /// </summary>
        internal static BStruct DecodePoint(byte[] b, string name)
        {
            if (b == null || b.Length < 24) return null;
            int n = BitConverter.ToInt32(b, 16);
            if (n < 0 || b.Length != 24 + n || BitConverter.ToInt32(b, 20 + n) != 0) return null;
            if (name != null)
            {
                var nb = Encoding.UTF8.GetBytes(name);
                if (n != nb.Length) return null;
                for (int i = 0; i < n; i++) if (b[20 + i] != nb[i]) return null;
            }
            double y = BitConverter.ToSingle(b, 0), x = BitConverter.ToSingle(b, 4);
            if (double.IsNaN(x) || double.IsNaN(y) || Math.Abs(x) > 1e6 || Math.Abs(y) > 1e6) return null;
            return new BStruct { Type = "Point", X = x, Y = y };
        }

        static byte[] StateBytes(JsonObject st)
        {
            if (st == null || st.Str("$type") != "Byte[]" || st.Str("base64") == null) return null;
            try { return Convert.FromBase64String(st.Str("base64")); } catch (FormatException) { return null; }
        }

        /// <summary>An EditRegion or EditCompositeRegion state (ControlStates' layout): the shapes relative to the fixture
        /// (<paramref name="image"/> false) or in image coordinates.</summary>
        internal static BStruct DecodeRegion(string fn, byte[] b, bool image)
        {
            if (b == null) return null;
            try
            {
                if (fn == "editregion")
                {
                    if (b.Length < 56) return null;
                    int o = image ? 28 : 0;
                    Func<int, double> f = k => BitConverter.ToSingle(b, o + 4 * k);
                    return new BStruct { Type = "Region", Y = f(0), X = f(1), H = f(2), W = f(3), Angle = f(4), Curve = f(5) };
                }
                int p = 0;
                var blocks = new List<List<KeyValuePair<bool, BStruct>>>();
                for (int blk = 0; blk < 2; blk++)
                {
                    int n = b[p++];
                    var shapes = new List<KeyValuePair<bool, BStruct>>();
                    for (int k = 0; k < n; k++)
                    {
                        bool add = b[p++] != 0;
                        int type = b[p++];
                        // 1 Region, 3 Circle, 4 Annulus: all the 362 subregions of the user's 113 composite cells (2026-11-11);
                        // a Polygon (probably 2, with a point list) is in none of them and is not decoded
                        if (type != 1 && type != 3 && type != 4) return new BStruct { Type = "Unsupported", Note = "a subregion of type " + type + " (a Polygon?)" };
                        int nf = type == 3 ? 3 : type == 4 ? 4 : 6;
                        var v = new double[nf];
                        for (int q = 0; q < nf; q++) { v[q] = BitConverter.ToSingle(b, p); p += 4; }
                        BStruct s;
                        if (type == 3) s = new BStruct { Type = "Circle", Y = v[0], X = v[1], R1 = v[2] };
                        else if (type == 4) s = new BStruct { Type = "Annulus", Y = v[0], X = v[1], R1 = v[2], R2 = v[3] };
                        else s = new BStruct { Type = "Region", Y = v[0], X = v[1], H = v[2], W = v[3], Angle = v[4], Curve = v[5] };
                        shapes.Add(new KeyValuePair<bool, BStruct>(add, s));
                    }
                    blocks.Add(shapes);
                }
                return new BStruct { Type = "Composite", Shapes = blocks[image ? 1 : 0] };
            }
            catch (ArgumentException) { return null; }
            catch (IndexOutOfRangeException) { return null; }
        }

        static BVal EditRegionValue(string fn, List<Node> args, BenchEval ev)
        {
            var addr = Norm(ev.CurrentAddr);
            var o = ev.Sheet.OverrideOf(addr);
            BStruct rel = o != null && o.Kind == BKind.Struct ? o.Obj : null;
            if (rel == null)
            {
                var v = ControlValue(ev.Sheet, ev.Sheet.CellAt(addr), fn);
                if (v == null)
                    return fn == "editpoint" ? ev.NeedsVisionSuite("EditPoint (its saved position is not read on the bench: give it with settings={\"<name>\": {\"x\": .., \"y\": ..}})")
                         : BVal.E(fn == "editregion" ? "EditRegion: no saved region" : "EditCompositeRegion: no saved region");
                rel = v.Obj;
                if (rel.Type == "Unsupported") return ev.NeedsVisionSuite("EditCompositeRegion with " + rel.Note);
                if (rel.Note != null) ev.Raise(BenchSheet.Approx);
            }
            // EditRegion(Image, X, Y, Theta, ...): the region follows its fixture on every image
            var av = new BVal[Math.Min(4, args.Count)];
            for (int i = 1; i < av.Length; i++) av[i] = Eval(args[i], ev);
            av[0] = BVal.EmptyVal;
            var err = FirstError(av);
            if (err != null) return err;
            var f = FixtureOf(av, 1);
            if (rel.Type == "Composite")
                return BVal.S(new BStruct { Type = "Composite", Shapes = rel.Shapes.Select(s => new KeyValuePair<bool, BStruct>(s.Key, Place(s.Value.Copy(), f))).ToList() });
            return BVal.S(Place(rel.Copy(), f));
        }

        static BVal GetString(List<Node> args, BenchEval ev)
        {
            if (args.Count == 0) return BVal.E("GetString needs a cell");
            var r = args[0] as RefNode;
            var v = Eval(args[0], ev);
            if (v.IsError) return v;
            if (r != null)
            {
                var c = ev.Sheet.CellAt(r.Addr);
                var call = c == null ? null : SafeNode(ev.Sheet, c) as CallNode;
                if (call != null && string.Equals(call.Name, "ListBox", StringComparison.OrdinalIgnoreCase))
                {
                    int i = (int)Num(v);
                    var item = i >= 0 && i < call.Args.Count ? call.Args[i] as StrNode : null;
                    return item != null ? BVal.T(item.V) : BVal.E("GetString: the list has no item " + i);
                }
            }
            return v.Kind == BKind.Text ? v : BVal.T(v.Show());
        }

        static Node SafeNode(BenchSheet bs, Cell c)
        {
            try { return bs.FormulaNode(c); } catch (ToolException) { return null; }
        }

        // ================================================================= geometry

        static double[] FixtureOf(BVal[] av, int at)
        {
            // a Fixture structure in the X slot stands for all three
            if (at < av.Length && av[at].Kind == BKind.Struct)
            {
                var o = av[at].Obj;
                return new[] { o.X, o.Y, o.Angle };
            }
            return new[] { Arg(av, at, 0), Arg(av, at + 1, 0), Arg(av, at + 2, 0) };
        }

        /// <summary>A shape given relative to a fixture, in image coordinates (angles clockwise on screen, image Y down).</summary>
        static BStruct Place(BStruct s, double[] f)
        {
            double t = Rad(f[2]), cos = Math.Cos(t), sin = Math.Sin(t);
            double x = s.X, y = s.Y, x1 = s.X1, y1 = s.Y1;
            s.X = f[0] + x * cos - y * sin;
            s.Y = f[1] + x * sin + y * cos;
            if (s.Type == "Line")
            {
                s.X1 = f[0] + x1 * cos - y1 * sin;
                s.Y1 = f[1] + x1 * sin + y1 * cos;
            }
            s.Angle += f[2];
            return s;
        }

        static BVal Getter(string name, string fn, BVal[] av)
        {
            if (av.Length == 0) return BVal.E(name + " needs a structure");
            if (av[0].Kind != BKind.Struct) return BVal.E(name + ": '" + av[0].Show() + "' is not a structure");
            var o = av[0].Obj;
            int i = (int)Arg(av, 1, 0);
            var sg = StateGetter(name, fn, o, av);
            if (sg != null) return sg;
            if (fn == "gettrained") return o.Type == "Pattern" ? BVal.N(o.Field("trained", 1)) : BVal.E(name + " does not read a " + o.Type);
            if (o.Items != null)
            {
                // blobs: one item each, largest first
                if (fn == "getnfound") return BVal.N(o.Items.Count);
                if (fn == "getthresh") return BVal.N(o.Field("thresh", -1));
                if (i < 0 || i >= o.Items.Count) return BVal.E(name + ": no blob " + i + " (" + o.Items.Count + " found)");
                var key = fn.Substring(3);
                double bv;
                if (o.Items[i].TryGetValue(key, out bv)) return BVal.N(bv);
                return BVal.E(name + " is not modelled for blobs on the bench");
            }
            switch (fn)
            {
                case "getthresh": if (o.F != null && o.F.ContainsKey("thresh")) return BVal.N(o.F["thresh"]); break;
                case "getchi2": if (o.F != null && o.F.ContainsKey("chi2")) return BVal.N(o.F["chi2"]); break;
                case "getsigma": if (o.F != null && o.F.ContainsKey("sigma")) return BVal.N(o.F["sigma"]); break;
                case "getnpointsused":
                case "getnpointused": if (o.F != null && o.F.ContainsKey("npoints")) return BVal.N(o.F["npoints"]); break;
                case "getmaxdist": if (o.F != null && o.F.ContainsKey("maxdist")) return BVal.N(o.F["maxdist"]); break;
                case "getmaxdistindex": if (o.F != null && o.F.ContainsKey("maxdistindex")) return BVal.N(o.F["maxdistindex"]); break;
                case "getcontrast": if (o.F != null && o.F.ContainsKey("contrast")) return BVal.N(o.F["contrast"]); break;
                case "getdistance":
                    if (o.Dists != null && av.Length > 1)
                        return i >= 0 && i < o.Dists.Length ? BVal.N(o.Dists[i]) : BVal.E(name + ": no point " + i);
                    break;
                case "getscore": if (o.Found == null && o.F != null && o.F.ContainsKey("score")) return BVal.N(o.F["score"]); break;
                case "getwidth": if (o.Type == "Image" && o.Image != null) return BVal.N(o.Image.Width); break;
                case "getheight": if (o.Type == "Image" && o.Image != null) return BVal.N(o.Image.Height); break;
            }
            if (o.Found != null)
            {
                if (fn == "getnfound") return BVal.N(o.Found.Count);
                if (i < 0 || i >= o.Found.Count) return BVal.E(name + ": no item " + i + " (" + o.Found.Count + " found)");
                var p = o.Found[i];
                switch (fn)
                {
                    case "getx": return BVal.N(p[0]);
                    case "gety": return BVal.N(p[1]);
                    case "getangle": return BVal.N(p[2]);
                    case "getscore": return BVal.N(p[3]);
                    case "getscale": return BVal.N(p.Length > 4 ? p[4] : 1);
                }
                return BVal.E(name + " does not read found " + o.Type);
            }
            switch (fn)
            {
                case "getx": return BVal.N(o.Type == "Line" && i == 1 ? o.X1 : o.X);
                case "gety": return BVal.N(o.Type == "Line" && i == 1 ? o.Y1 : o.Y);
                case "getangle": return o.Type == "Line" ? BVal.N(Deg(Math.Atan2(o.Y1 - o.Y, o.X1 - o.X))) : BVal.N(o.Angle);
                case "getwidth": return o.Type == "Region" || o.Type == "Cross" ? BVal.N(o.W) : BVal.E(name + " does not read a " + o.Type);
                case "getheight": return o.Type == "Region" || o.Type == "Cross" ? BVal.N(o.H) : BVal.E(name + " does not read a " + o.Type);
                case "getcurve": return BVal.N(o.Curve);
                case "getradius": return o.Type == "Circle" ? BVal.N(o.R1) : o.Type == "Annulus" ? BVal.N(i == 1 ? o.R2 : o.R1) : BVal.E(name + " does not read a " + o.Type);
                case "getdistance": return o.Type == "Distance" ? BVal.N(o.Dist) : BVal.E(name + " does not read a " + o.Type);
                case "getarea":
                case "getcount": return o.Type == "Histogram" ? BVal.N(o.Count) : BVal.E(name + " does not read a " + o.Type);
                case "getnsubregions": return o.Shapes != null ? BVal.N(o.Shapes.Count) : BVal.E(name + " does not read a " + o.Type);
            }
            return BVal.E(name + " does not read a " + o.Type);
        }

        // ================================================================= histograms

        /// <summary>
        /// ExtractHistogram(Image, Fixture X, Y, Theta, Region X, Y, Width, Height, Angle, Curve, External Region, Show),
        /// measured on this PC: the region is sampled on its own grid (one sample per pixel of its width and height, the
        /// grey level read with bilinear interpolation), as a rotated region is read; an External Region (Region, Annulus,
        /// Circle or a composite) replaces fixture and region. Close to Cognex's numbers, not identical: approximate.
        /// </summary>
        static BVal ExtractHistogram(BVal[] av, BenchEval ev)
        {
            var g = av.Length > 0 && av[0].Kind == BKind.Struct ? av[0].Obj.Image : null;
            if (g == null) return BVal.E("ExtractHistogram: the bench reads only the acquired image ($A$0)");
            BStruct region;
            if (av.Length > 10 && av[10].Kind == BKind.Struct) region = av[10].Obj;
            else
            {
                region = Place(new BStruct { Type = "Region", X = Arg(av, 4, 0), Y = Arg(av, 5, 0), W = Arg(av, 6, 0), H = Arg(av, 7, 0), Angle = Arg(av, 8, 0), Curve = Arg(av, 9, 0) },
                               FixtureOf(av, 1));
            }
            var hist = new int[256];
            long n = Sample(g, region, hist);
            if (n == 0) return BVal.E("ExtractHistogram: the region holds no pixels of the image");
            return BVal.S(new BStruct { Type = "Histogram", Hist = hist, Count = n });
        }

        /// <summary>The pixels whose centres lie inside a shape (a bent region), into the histogram.</summary>
        static long SampleMasked(GrayImage g, BStruct r, int[] hist)
        {
            var b = Bounds(r);
            long n = 0;
            for (int y = Math.Max(0, (int)Math.Floor(b[1])); y <= Math.Min(g.Height - 1, (int)Math.Ceiling(b[3])); y++)
                for (int x = Math.Max(0, (int)Math.Floor(b[0])); x <= Math.Min(g.Width - 1, (int)Math.Ceiling(b[2])); x++)
                {
                    if (!Inside(r, x + 0.5, y + 0.5)) continue;
                    hist[g.Px[y * g.Width + x]]++;
                    n++;
                }
            return n;
        }

        static long Sample(GrayImage g, BStruct r, int[] hist)
        {
            switch (r.Type)
            {
                case "Region":
                    {
                        if (IsCurved(r)) return SampleMasked(g, r, hist);
                        int w = (int)Math.Round(r.W), h = (int)Math.Round(r.H);
                        if (w <= 0 || h <= 0) return 0;
                        double t = Rad(r.Angle), cos = Math.Cos(t), sin = Math.Sin(t);
                        long n = 0;
                        for (int v = 0; v < h; v++)
                            for (int u = 0; u < w; u++)
                            {
                                double px = r.X + (u + 0.5) * cos - (v + 0.5) * sin, py = r.Y + (u + 0.5) * sin + (v + 0.5) * cos;
                                int level = Bilinear(g, px - 0.5, py - 0.5);
                                if (level < 0) continue;
                                hist[level]++;
                                n++;
                            }
                        return n;
                    }
                case "Annulus":
                case "Circle":
                    {
                        double ro = r.Type == "Circle" ? r.R1 : Math.Max(r.R1, r.R2), ri = r.Type == "Circle" ? -1 : Math.Min(r.R1, r.R2);
                        long n = 0;
                        int x0 = Math.Max(0, (int)Math.Floor(r.X - ro)), x1 = Math.Min(g.Width - 1, (int)Math.Ceiling(r.X + ro));
                        int y0 = Math.Max(0, (int)Math.Floor(r.Y - ro)), y1 = Math.Min(g.Height - 1, (int)Math.Ceiling(r.Y + ro));
                        for (int y = y0; y <= y1; y++)
                            for (int x = x0; x <= x1; x++)
                            {
                                double d = Math.Sqrt(Sq(x + 0.5 - r.X) + Sq(y + 0.5 - r.Y));
                                if (d > ro || d < ri) continue;
                                hist[g.Px[y * g.Width + x]]++;
                                n++;
                            }
                        return n;
                    }
                case "Composite":
                    {
                        if (r.Shapes == null || r.Shapes.Count == 0) return 0;
                        double bx0 = double.MaxValue, by0 = double.MaxValue, bx1 = double.MinValue, by1 = double.MinValue;
                        foreach (var s in r.Shapes.Where(s => s.Key))
                        {
                            var b = Bounds(s.Value);
                            bx0 = Math.Min(bx0, b[0]); by0 = Math.Min(by0, b[1]); bx1 = Math.Max(bx1, b[2]); by1 = Math.Max(by1, b[3]);
                        }
                        long n = 0;
                        for (int y = Math.Max(0, (int)Math.Floor(by0)); y <= Math.Min(g.Height - 1, (int)Math.Ceiling(by1)); y++)
                            for (int x = Math.Max(0, (int)Math.Floor(bx0)); x <= Math.Min(g.Width - 1, (int)Math.Ceiling(bx1)); x++)
                            {
                                bool inside = false;
                                foreach (var s in r.Shapes) if (Inside(s.Value, x + 0.5, y + 0.5)) inside = s.Key;
                                if (!inside) continue;
                                hist[g.Px[y * g.Width + x]]++;
                                n++;
                            }
                        return n;
                    }
            }
            return 0;
        }

        /// <summary>A region with a Curve is bent (spreadsheet playbook, Full rings with Curve +/-360): its centre line,
        /// Width long, becomes an arc of Curve degrees, Height across it, the arc's centre on the region's +Y side for a
        /// positive Curve and its -Y side for a negative one; +/-360 closes it into a ring of centre-line radius
        /// Width / 2 pi and width Height. The user's ring cells (ExtractHistogram Curve 360, InspectEdge Curve -360) put
        /// that centre within 2 px of their fixture, which the other readings miss by 4-6 px.</summary>
        internal static bool IsCurved(BStruct s) { return s.Type == "Region" && Math.Abs(s.Curve) > 1e-6 && s.W > 0; }

        /// <summary>A bent region's arc centre (cx, cy), centre-line radius, the bend's sign and the start direction from
        /// the centre (dx, dy).</summary>
        internal static void CurvedFrame(BStruct s, out double cx, out double cy, out double radius, out int sign, out double dx, out double dy)
        {
            double t = Rad(s.Angle), ux = Math.Cos(t), uy = Math.Sin(t), vx = -uy, vy = ux;
            double theta = Rad(Math.Max(-360, Math.Min(360, s.Curve)));
            sign = theta > 0 ? 1 : -1;
            radius = s.W / Math.Abs(theta);
            double off = s.H / 2 + sign * radius;
            cx = s.X + off * vx; cy = s.Y + off * vy;
            dx = -sign * vx; dy = -sign * vy;
        }

        /// <summary>Image coordinates of the point (u along Width, v across Height) of a bent region.</summary>
        internal static void CurvedPoint(BStruct s, double u, double v, out double x, out double y)
        {
            double cx, cy, radius, dx, dy;
            int sign;
            CurvedFrame(s, out cx, out cy, out radius, out sign, out dx, out dy);
            double a = sign * u / radius, r = Math.Max(0, radius - sign * (v - s.H / 2));
            double c = Math.Cos(a), sn = Math.Sin(a);
            x = cx + r * (dx * c - dy * sn);
            y = cy + r * (dx * sn + dy * c);
        }

        static bool InsideCurved(BStruct s, double x, double y)
        {
            double cx, cy, radius, dx, dy;
            int sign;
            CurvedFrame(s, out cx, out cy, out radius, out sign, out dx, out dy);
            double qx = x - cx, qy = y - cy, r = Math.Sqrt(qx * qx + qy * qy);
            double v = s.H / 2 + sign * (radius - r);
            if (v < 0 || v > s.H) return false;
            double b = Math.Atan2(dx * qy - dy * qx, dx * qx + dy * qy) * sign;
            if (b < 0) b += 2 * Math.PI;
            return b * radius <= s.W + 1e-9;
        }

        static double[] Bounds(BStruct s)
        {
            if (IsCurved(s))
            {
                double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
                const int steps = 96;
                for (int i = 0; i <= steps; i++)
                    foreach (var v in new[] { 0.0, s.H })
                    {
                        double x, y;
                        CurvedPoint(s, s.W * i / steps, v, out x, out y);
                        x0 = Math.Min(x0, x); y0 = Math.Min(y0, y); x1 = Math.Max(x1, x); y1 = Math.Max(y1, y);
                    }
                return new[] { x0 - 1, y0 - 1, x1 + 1, y1 + 1 };
            }
            if (s.Type == "Region")
            {
                double t = Rad(s.Angle), cos = Math.Cos(t), sin = Math.Sin(t);
                var xs = new[] { 0.0, s.W, s.W, 0 }.Zip(new[] { 0.0, 0, s.H, s.H }, (u, v) => new[] { s.X + u * cos - v * sin, s.Y + u * sin + v * cos }).ToList();
                return new[] { xs.Min(p => p[0]), xs.Min(p => p[1]), xs.Max(p => p[0]), xs.Max(p => p[1]) };
            }
            double r = s.Type == "Annulus" ? Math.Max(s.R1, s.R2) : s.R1;
            return new[] { s.X - r, s.Y - r, s.X + r, s.Y + r };
        }

        static bool Inside(BStruct s, double x, double y)
        {
            if (IsCurved(s)) return InsideCurved(s, x, y);
            if (s.Type == "Region")
            {
                double t = Rad(s.Angle), dx = x - s.X, dy = y - s.Y;
                double u = dx * Math.Cos(t) + dy * Math.Sin(t), v = -dx * Math.Sin(t) + dy * Math.Cos(t);
                return u >= 0 && u < s.W && v >= 0 && v < s.H;
            }
            double d = Math.Sqrt(Sq(x - s.X) + Sq(y - s.Y));
            if (s.Type == "Annulus") return d >= Math.Min(s.R1, s.R2) && d <= Math.Max(s.R1, s.R2);
            return d <= s.R1;
        }

        static int Bilinear(GrayImage g, double x, double y)
        {
            if (x < -0.5 || y < -0.5 || x > g.Width - 0.5 || y > g.Height - 0.5) return -1;
            int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y);
            double fx = x - x0, fy = y - y0;
            int xa = x0 < 0 ? 0 : x0 >= g.Width ? g.Width - 1 : x0, xb = x0 + 1 >= g.Width ? g.Width - 1 : x0 + 1 < 0 ? 0 : x0 + 1;
            int ya = y0 < 0 ? 0 : y0 >= g.Height ? g.Height - 1 : y0, yb = y0 + 1 >= g.Height ? g.Height - 1 : y0 + 1 < 0 ? 0 : y0 + 1;
            byte[] px = g.Px;
            int w = g.Width;
            double v = px[ya * w + xa] * (1 - fx) * (1 - fy) + px[ya * w + xb] * fx * (1 - fy) + px[yb * w + xa] * (1 - fx) * fy + px[yb * w + xb] * fx * fy;
            int iv = (int)(v + 0.5);
            return iv < 0 ? 0 : iv > 255 ? 255 : iv;
        }

        static BVal HistFunction(string name, string fn, BVal[] av)
        {
            if (av.Length == 0 || av[0].Kind != BKind.Struct || av[0].Obj.Hist == null) return BVal.E(name + " needs a histogram (ExtractHistogram)");
            var h = av[0].Obj.Hist;
            bool pct = fn == "histheadpercentage" || fn == "histtailpercentage";
            int a0 = pct ? 2 : 1;
            // a colour histogram: the channel follows First and Last (0 R, 1 G, 2 B, 3 H, 4 S, 5 I)
            if (av[0].Obj.Channels != null && av.Length > a0 + 2)
            {
                int ch = (int)Arg(av, a0 + 2, 5);
                if (ch < 0 || ch > 5) return BVal.E(name + ": channel " + ch + " (0 R, 1 G, 2 B, 3 H, 4 S, 5 I)");
                h = av[0].Obj.Channels[ch];
            }
            int first = (int)Math.Max(0, Math.Min(255, Arg(av, a0, 0))), last = (int)Math.Max(0, Math.Min(255, Arg(av, a0 + 1, 255)));
            if (first > last) { var t = first; first = last; last = t; }
            long count = 0;
            double sum = 0, sum2 = 0;
            for (int k = first; k <= last; k++) { count += h[k]; sum += (double)k * h[k]; sum2 += (double)k * k * h[k]; }
            switch (fn)
            {
                case "histcount": return BVal.N(count);
                case "histsum": return BVal.N(sum);
                case "histsumsquare": return BVal.N(sum2);
            }
            if (count == 0) return BVal.E(name + ": no pixels between " + first + " and " + last);
            switch (fn)
            {
                case "histmean": return BVal.N(sum / count);
                case "histsdev": return BVal.N(Math.Sqrt(Math.Max(0, sum2 / count - Sq(sum / count))));
                case "histhead": for (int k = first; k <= last; k++) if (h[k] > 0) return BVal.N(k); break;
                case "histtail": for (int k = last; k >= first; k--) if (h[k] > 0) return BVal.N(k); break;
                case "histmax":
                    {
                        int best = first;
                        for (int k = first; k <= last; k++) if (h[k] > h[best]) best = k;
                        return BVal.N(best);
                    }
                case "histmin":
                    {
                        int best = -1;
                        for (int k = first; k <= last; k++) if (h[k] > 0 && (best < 0 || h[k] < h[best])) best = k;
                        return BVal.N(best);
                    }
                case "histheadpercentage":
                    {
                        double target = count * Arg(av, 1, 0) / 100.0;
                        long acc = 0;
                        for (int k = first; k <= last; k++) { acc += h[k]; if (acc >= target && acc > 0) return BVal.N(k); }
                        return BVal.N(last);
                    }
                case "histtailpercentage":
                    {
                        double target = count * Arg(av, 1, 0) / 100.0;
                        long acc = 0;
                        for (int k = last; k >= first; k--) { acc += h[k]; if (acc >= target && acc > 0) return BVal.N(k); }
                        return BVal.N(first);
                    }
                case "histthresh":
                case "histcontrast":
                    {
                        var sub = new int[256];
                        for (int k = first; k <= last; k++) sub[k] = h[k];
                        // the first level of the bright class, as Vision Suite's own result table counts dark below it
                        int t = ImageTools.Otsu(sub) + 1;
                        if (fn == "histthresh") return BVal.N(t);
                        long nb = 0, na = 0;
                        double sb = 0, sa = 0;
                        for (int k = first; k <= last; k++) { if (k < t) { nb += h[k]; sb += (double)k * h[k]; } else { na += h[k]; sa += (double)k * h[k]; } }
                        return BVal.N(na == 0 || nb == 0 ? 0 : sa / na - sb / nb);
                    }
            }
            return BVal.E(name + " is not modelled on the bench");
        }

        // ================================================================= stand-ins

        /// <summary>A locator's found list from a stand-in, best score first (as PatMax sorts its matches).</summary>
        internal static BVal StandInValue(BenchStandIn s, GrayImage g, string imageName)
        {
            List<double[]> found;
            switch (s.Kind)
            {
                case "rings":
                    {
                        if (g == null) return BVal.E("rings stand-in: no image");
                        found = ImageTools.FindRings(g, s.Radius, s.MinSpacing, s.MinScore)
                            .Select(r => new[] { r[0], r[1], 0, Math.Round(r[3] * 100, 1), 1 }).ToList();
                        break;
                    }
                case "blobs":
                    {
                        if (g == null) return BVal.E("blobs stand-in: no image");
                        var res = ImageTools.Blobs(g, s.Threshold, s.Dark, s.MinArea, s.MaxItems);
                        found = (res.Arr("blobs") ?? new List<object>()).OfType<JsonObject>()
                            .Select(b => new[] { b.Num("cx"), b.Num("cy"), 0, 100, 1, b.Num("area") }).ToList();
                        break;
                    }
                default:
                    {
                        List<double[]> list = null;
                        if (s.FoundByImage != null && !s.FoundByImage.TryGetValue(System.IO.Path.GetFileNameWithoutExtension(imageName ?? ""), out list))
                            s.FoundByImage.TryGetValue("*", out list);
                        found = (list ?? s.Found ?? new List<double[]>()).Select(p => (double[])p.Clone()).ToList();
                        break;
                    }
            }
            found = found.OrderByDescending(p => p[3]).Take(Math.Max(1, s.MaxItems)).ToList();
            return BVal.S(new BStruct { Type = "Patterns", Found = found, Note = s.Describe() });
        }

        // ================================================================= Stringf / FormatString

        /// <summary>C-style formatting as Stringf and FormatString do it: %d %i %u %f %e %g %x %X %o %s %c and %%, with
        /// flags, width and precision.</summary>
        internal static BVal Printf(string fmt, List<BVal> args)
        {
            var sb = new StringBuilder();
            int ai = 0;
            for (int i = 0; i < fmt.Length; i++)
            {
                char ch = fmt[i];
                if (ch != '%') { sb.Append(ch); continue; }
                if (i + 1 < fmt.Length && fmt[i + 1] == '%') { sb.Append('%'); i++; continue; }
                int j = i + 1;
                string flags = "";
                while (j < fmt.Length && "-+ #0".IndexOf(fmt[j]) >= 0) flags += fmt[j++];
                int width = 0;
                while (j < fmt.Length && char.IsDigit(fmt[j])) width = width * 10 + (fmt[j++] - '0');
                int prec = -1;
                if (j < fmt.Length && fmt[j] == '.') { j++; prec = 0; while (j < fmt.Length && char.IsDigit(fmt[j])) prec = prec * 10 + (fmt[j++] - '0'); }
                while (j < fmt.Length && "hlLqjzt".IndexOf(fmt[j]) >= 0) j++;
                if (j >= fmt.Length) { sb.Append(fmt.Substring(i)); break; }
                char conv = fmt[j];
                i = j;
                var a = ai < args.Count ? args[ai++] : BVal.EmptyVal;
                string body;
                switch (conv)
                {
                    case 'd': case 'i': case 'u':
                        body = ((long)Math.Truncate(Num(a))).ToString(Inv);
                        break;
                    case 'f': case 'F':
                        body = Num(a).ToString("F" + (prec < 0 ? 6 : prec), Inv);
                        break;
                    case 'e': case 'E':
                        body = Num(a).ToString((conv == 'e' ? "e" : "E") + (prec < 0 ? 6 : prec), Inv);
                        body = System.Text.RegularExpressions.Regex.Replace(body, @"([eE][+-])0*(\d\d)", "$1$2");
                        break;
                    case 'g': case 'G':
                        body = Num(a).ToString("G" + (prec <= 0 ? 6 : prec), Inv);
                        break;
                    case 'x': body = ((long)Num(a)).ToString("x", Inv); break;
                    case 'X': body = ((long)Num(a)).ToString("X", Inv); break;
                    case 'o': body = Convert.ToString((long)Num(a), 8); break;
                    case 'c': body = ((char)(int)Num(a)).ToString(); break;
                    case 's':
                        body = a.Kind == BKind.Text ? a.Text : a.Show();
                        if (prec >= 0 && body.Length > prec) body = body.Substring(0, prec);
                        break;
                    default:
                        body = "%" + conv;
                        break;
                }
                if ("dfFeEgGi".IndexOf(conv) >= 0 && flags.Contains("+") && Num(a) >= 0) body = "+" + body;
                if (body.Length < width)
                {
                    if (flags.Contains("-")) body = body.PadRight(width);
                    else if (flags.Contains("0") && "dfFeEgGixXo".IndexOf(conv) >= 0)
                    {
                        bool neg = body.StartsWith("-") || body.StartsWith("+");
                        body = neg ? body[0] + body.Substring(1).PadLeft(width - 1, '0') : body.PadLeft(width, '0');
                    }
                    else body = body.PadLeft(width);
                }
                sb.Append(body);
            }
            return BVal.T(sb.ToString());
        }
    }
}
