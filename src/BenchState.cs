using System;
using System.Collections.Generic;
using System.Linq;

namespace IsvsMcp
{
    /// <summary>
    /// Values kept between images (events-registers card): Count, CountPassFail, Accumulate, ShiftRegister, ComputeStats,
    /// OneShot, Latch and LatchString. The bench runs the images one after another in the order of the run, as the
    /// filmstrip does, so a counter, a register of the last N results or a running statistic builds up across them. Each
    /// sweep combination keeps its own history. A cell whose Event does not fire (a Button that is 0) keeps what it held,
    /// and a disabled cell is not run at all, as on the camera.
    /// </summary>
    public static partial class Bench
    {
        /// <summary>An event fires on every image when it is the acquisition ($A$0), else while its value is not 0.</summary>
        static bool Fires(BVal e)
        {
            if (e == null || e.IsError) return false;
            if (e.Kind == BKind.Struct) return true;
            return Num(e) != 0;
        }

        static double NumOr(BVal v, double fallback)
        {
            if (v == null || v.IsError) return fallback;
            double d = Num(v);
            return double.IsNaN(d) ? fallback : d;
        }

        static BVal Stateful(string name, string fn, List<Node> args, BenchEval ev)
        {
            // the arguments are read as they are: an error in the Value is what CountPassFail counts as an error
            var av = args.Select(a => Eval(a, ev)).ToArray();
            var key = Norm(ev.CurrentAddr ?? name);
            object held;
            ev.State.TryGetValue(key, out held);
            bool fires = fn == "oneshot" || (av.Length > 0 && Fires(av[0]));
            switch (fn)
            {
                case "oneshot":
                    {
                        // 1 only when the value went from 0 to non-zero since its previous evaluation
                        if (av.Length == 0) return BVal.E("OneShot needs a value");
                        if (av[0].IsError) return av[0];
                        double cur = Num(av[0]), prev = held is double ? (double)held : 0;
                        ev.State[key] = cur;
                        return BVal.B(prev == 0 && cur != 0);
                    }
                case "count":
                    {
                        // Count(Event, MaxValue, Reset, Preset): 1 more per event, back to Preset after MaxValue or on Reset
                        double max = NumOr(av.Length > 1 ? av[1] : null, 9999999), preset = NumOr(av.Length > 3 ? av[3] : null, 0);
                        double count = held is double ? (double)held : preset;
                        if (fires)
                        {
                            if (NumOr(av.Length > 2 ? av[2] : null, 0) != 0) count = preset;
                            else { count += 1; if (count > max) count = preset; }
                            ev.State[key] = count;
                        }
                        return BVal.S(new BStruct { Type = "Count", F = new Dictionary<string, double> { { "value", count }, { "count", count } } });
                    }
                case "countpassfail":
                    {
                        // CountPassFail(Event, Value, Reset): Value > 0 a pass, = 0 a fail, < 0 (or #ERR) an error
                        var c = held as long[] ?? new long[3];
                        if (fires)
                        {
                            c = (long[])c.Clone();
                            if (NumOr(av.Length > 2 ? av[2] : null, 0) != 0) c = new long[3];
                            else
                            {
                                var v = av.Length > 1 ? av[1] : BVal.EmptyVal;
                                double d = v.IsError ? -1 : Num(v);
                                if (double.IsNaN(d) || d < 0) c[2]++; else if (d > 0) c[0]++; else c[1]++;
                            }
                            ev.State[key] = c;
                        }
                        return BVal.S(new BStruct
                        {
                            Type = "Counts",
                            F = new Dictionary<string, double> { { "pass", c[0] }, { "fail", c[1] }, { "errors", c[2] }, { "total", c[0] + c[1] + c[2] } }
                        });
                    }
                case "accumulate":
                    {
                        // Accumulate(Event, Value, Reset, Preset): the running total after the update
                        double preset = NumOr(av.Length > 3 ? av[3] : null, 0), total = held is double ? (double)held : preset;
                        if (fires)
                        {
                            if (NumOr(av.Length > 2 ? av[2] : null, 0) != 0) total = preset;
                            else if (av.Length > 1 && !av[1].IsError) total += NumOr(av[1], 0);
                            total = Math.Max(-16777216, Math.Min(16777216, total));
                            ev.State[key] = total;
                        }
                        return BVal.N(total);
                    }
                case "shiftregister":
                    {
                        // ShiftRegister(Event, Value, Steps, Reset): the last N values, newest at index 0; after a Reset (and
                        // at the start) the first value fills every step
                        int steps = (int)Math.Max(1, Math.Min(5000, NumOr(av.Length > 2 ? av[2] : null, 10)));
                        var list = held as List<double> ?? new List<double>();
                        if (fires)
                        {
                            double v = av.Length > 1 && !av[1].IsError ? NumOr(av[1], double.NaN) : double.NaN;
                            bool reset = NumOr(av.Length > 3 ? av[3] : null, 0) != 0;
                            if (reset || list.Count == 0) list = Enumerable.Repeat(v, steps).ToList();
                            else { list = new List<double>(list); list.Insert(0, v); if (list.Count > steps) list.RemoveRange(steps, list.Count - steps); }
                            ev.State[key] = list;
                        }
                        return BVal.S(StatsOf("Delay", list, 0, list.Count > 0 ? list[0] : double.NaN));
                    }
                case "computestats":
                    {
                        // ComputeStats(Event, Value, Reset): statistics of the values since the last reset
                        var st = held as Tuple<List<double>, int> ?? Tuple.Create(new List<double>(), 0);
                        if (fires)
                        {
                            var vals = new List<double>(st.Item1);
                            int errs = st.Item2;
                            if (NumOr(av.Length > 2 ? av[2] : null, 0) != 0) { vals.Clear(); errs = 0; }
                            var v = av.Length > 1 ? av[1] : BVal.EmptyVal;
                            double d = v.IsError ? double.NaN : Num(v);
                            if (double.IsNaN(d)) errs++; else vals.Add(d);
                            st = Tuple.Create(vals, errs);
                            ev.State[key] = st;
                        }
                        return BVal.S(StatsOf("Stats", st.Item1, st.Item2, st.Item1.Count > 0 ? st.Item1[st.Item1.Count - 1] : double.NaN));
                    }
                case "latch":
                case "latchstring":
                    {
                        // Latch(Event, Value): holds the value captured when the event fired last
                        var v = held as BVal ?? (fn == "latch" ? BVal.N(0) : BVal.T(""));
                        if (fires && av.Length > 1 && !av[1].IsError) { v = av[1]; ev.State[key] = v; }
                        return v;
                    }
            }
            return BVal.E(name + " is not modelled on the bench");
        }

        /// <summary>A Delay (ShiftRegister, values newest first) or Stats (ComputeStats) structure with its statistics.</summary>
        static BStruct StatsOf(string type, List<double> values, int errors, double latest)
        {
            var ok = values.Where(v => !double.IsNaN(v)).ToList();
            var f = new Dictionary<string, double> { { "count", values.Count }, { "n", ok.Count }, { "errors", errors }, { "latest", latest } };
            if (ok.Count > 0)
            {
                double mean = ok.Average(), ss = ok.Sum(x => (x - mean) * (x - mean));
                f["mean"] = mean; f["min"] = ok.Min(); f["max"] = ok.Max(); f["sum"] = ok.Sum(); f["range"] = ok.Max() - ok.Min();
                f["variance"] = ok.Count > 1 ? ss / (ok.Count - 1) : 0;
                f["sdev"] = Math.Sqrt(f["variance"]);
            }
            return new BStruct { Type = type, Dists = values.ToArray(), F = f };
        }

        static readonly Dictionary<string, string> StatGetters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "getlatest", "latest" }, { "getmean", "mean" }, { "getmin", "min" }, { "getmax", "max" }, { "getsum", "sum" },
            { "getsdev", "sdev" }, { "getrange", "range" }, { "getvariance", "variance" }, { "getnumsamples", "n" },
            { "geterrorcount", "errors" }, { "getpasscount", "pass" }, { "getfailcount", "fail" }, { "gettotalcount", "total" },
        };

        /// <summary>The getters of counters, registers and statistics; null when the structure is not one of them.</summary>
        static BVal StateGetter(string name, string fn, BStruct o, BVal[] av)
        {
            if (o.Type != "Delay" && o.Type != "Stats" && o.Type != "Counts" && o.Type != "Count") return null;
            if (fn == "getvalue")
            {
                if (o.Dists == null) return BVal.E(name + " reads a ShiftRegister");
                int i = (int)Arg(av, 1, 0);
                if (i < 0 || i >= o.Dists.Length) return BVal.E(name + ": no value " + i + " (" + o.Dists.Length + " held)");
                return double.IsNaN(o.Dists[i]) ? BVal.E(name + ": value " + i + " was #ERR") : BVal.N(o.Dists[i]);
            }
            string k;
            if (fn == "getcount") k = "count";
            else if (!StatGetters.TryGetValue(fn, out k)) return null;
            double v;
            if (o.F != null && o.F.TryGetValue(k, out v) && !double.IsNaN(v)) return BVal.N(v);
            return BVal.E(name + ": no values yet");
        }
    }
}
