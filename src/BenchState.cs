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
        /// <summary>An event fires on every image when it is the acquisition ($A$0); an Event(code) cell when the bench
        /// raises that event on this image (BenchComms.cs); a Button or an input while its value is not 0.</summary>
        static bool Fires(BVal e)
        {
            if (e == null || e.IsError) return false;
            if (e.Kind == BKind.Struct) return e.Obj.Type != "Event" || e.Obj.Field("fires", 0) != 0;
            return Num(e) != 0;
        }

        static double NumOr(BVal v, double fallback)
        {
            if (v == null || v.IsError) return fallback;
            double d = Num(v);
            return double.IsNaN(d) ? fallback : d;
        }

        /// <summary>The Value a register read before this event updated it: what the cell held on the image before. On the
        /// first image that is a counter's Preset (Count, Accumulate and the clocked registers start there) and otherwise
        /// the value itself: exact for a constant or a setting, while Vision Suite takes what the cell held when the job
        /// was saved.</summary>
        static BVal Before(BenchEval ev, string key, BVal[] av, List<Node> args)
        {
            object prev;
            var now = av.Length > 1 ? av[1] : null;
            BVal before;
            if (ev.State.TryGetValue("before|" + key, out prev)) before = prev as BVal;
            else before = StartOf(ev, args.Count > 1 ? args[1] : null) ?? now;
            ev.State["before|" + key] = now;
            return before;
        }

        /// <summary>What a referenced counter or register holds before the first image: its Preset. Null for any other cell.</summary>
        static BVal StartOf(BenchEval ev, Node value)
        {
            var r = value as RefNode;
            var cell = r == null ? null : ev.Sheet.CellAt(Norm(r.Addr));
            if (cell == null || string.IsNullOrEmpty(cell.Expression)) return null;
            CallNode call;
            try { call = Parse(cell.Expression) as CallNode; } catch (ToolException) { return null; }
            if (call == null) return null;
            switch (call.Name.ToLowerInvariant())
            {
                case "count": case "accumulate": case "clockedsum":
                    return call.Args.Count > 3 && call.Args[3] is NumNode ? BVal.N(((NumNode)call.Args[3]).V) : BVal.N(0);
                default: return null;
            }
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
                case "clockedsum":
                    {
                        // ClockedSum(Event, Value, Reset, Preset): adds the value the cell held before this event updated it
                        // (measured in Vision Suite, 2026-11-10: a counter going 1..5 summed to 10, a constant 7 to 35)
                        double preset = NumOr(av.Length > 3 ? av[3] : null, 0), sum = held is double ? (double)held : preset;
                        if (NumOr(av.Length > 2 ? av[2] : null, 0) != 0) { ev.State[key] = preset; Before(ev, key, av, args); return BVal.N(preset); }
                        if (fires)
                        {
                            var before = Before(ev, key, av, args);
                            if (before != null && !before.IsError) sum = Math.Max(-9999999, Math.Min(9999999, sum + NumOr(before, 0)));
                            ev.State[key] = sum;
                        }
                        return BVal.N(sum);
                    }
                case "clockedmax":
                case "clockedmin":
                    {
                        // ClockedMax / ClockedMin(Event, Value, Reset, Preset): running extremes of the value as it was before
                        // this event updated it, so they are one image behind (measured: a counter at 5 gave 4 and 0). The
                        // help words it the other way round, as it does for Maximum and Minimum
                        bool max = fn == "clockedmax";
                        double preset = NumOr(av.Length > 3 ? av[3] : null, max ? -9999999 : 9999999), ext = held is double ? (double)held : preset;
                        if (fires)
                        {
                            var before = Before(ev, key, av, args);
                            if (NumOr(av.Length > 2 ? av[2] : null, 0) != 0) ext = preset;
                            else if (before != null && !before.IsError) { double v = NumOr(before, ext); ext = max ? Math.Max(ext, v) : Math.Min(ext, v); }
                            ev.State[key] = ext;
                        }
                        return BVal.N(ext);
                    }
                case "maximum":
                case "minimum":
                    {
                        // Maximum / Minimum(Event, Value, Reset, Preset): running extremes that include this image's value
                        // (measured: a counter at 5 gave 5 and 1)
                        bool max = fn == "maximum";
                        double preset = NumOr(av.Length > 3 ? av[3] : null, max ? -9999999 : 9999999), ext = held is double ? (double)held : preset;
                        if (fires)
                        {
                            if (NumOr(av.Length > 2 ? av[2] : null, 0) != 0) ext = preset;
                            else if (av.Length > 1 && !av[1].IsError) { double v = NumOr(av[1], ext); ext = max ? Math.Max(ext, v) : Math.Min(ext, v); }
                            ev.State[key] = ext;
                        }
                        return BVal.N(ext);
                    }
                case "storedata":
                    {
                        // StoreData(Event, Data, Steps 1-5000, Reset): the values stored, newest at index 0; a Reset (GetLoopReset
                        // in a loop) empties it before this value is stored; emptied on every job load
                        int steps = (int)Math.Max(1, Math.Min(5000, NumOr(av.Length > 2 ? av[2] : null, 10)));
                        var list = held as List<BVal> ?? new List<BVal>();
                        if (fires && av.Length > 1)
                        {
                            list = NumOr(av.Length > 3 ? av[3] : null, 0) != 0 ? new List<BVal>() : new List<BVal>(list);
                            list.Insert(0, av[1]);
                            if (list.Count > steps) list.RemoveRange(steps, list.Count - steps);
                            ev.State[key] = list;
                        }
                        var st = StatsOf("Store", list.Select(x => x.IsError ? double.NaN : Num(x)).ToList(), list.Count(x => x.IsError), list.Count > 0 && !list[0].IsError ? Num(list[0]) : double.NaN);
                        st.Held = list;
                        return BVal.S(st);
                    }
                case "getloopcount":
                case "getloopreset":
                    {
                        // GetLoopCount(Loop): this pass's index, from 0; GetLoopReset(Loop): 1 in the first pass
                        if (av.Length != 1) return BVal.E(name + " takes the Repeat or RepeatUntil cell");
                        var o = av[0].Kind == BKind.Struct ? av[0].Obj : null;
                        if (o == null || o.Type != "Loop") return av[0].IsError ? av[0] : BVal.E(name + " reads a Repeat or RepeatUntil cell");
                        return BVal.N(o.Field(fn == "getloopcount" ? "index" : "reset", 0));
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

        /// <summary>The range a loop repeats (its last argument): a range, or one cell; null when it is neither.</summary>
        internal static RangeNode LoopRange(Node n)
        {
            var r = n as RangeNode;
            if (r != null) return r;
            var c = n as RefNode;
            if (c == null) return null;
            int col, row;
            CellAddr.TryParse(c.Addr, out col, out row);
            return new RangeNode { C1 = col, R1 = row, C2 = col, R2 = row };
        }

        internal static bool InRange(RangeNode r, string addr)
        {
            int col, row;
            return CellAddr.TryParse(addr, out col, out row) && col >= r.C1 && col <= r.C2 && row >= r.R1 && row <= r.R2;
        }

        static BVal LoopValue(int index, int reset, int passes)
        {
            return BVal.S(new BStruct
            {
                Type = "Loop",
                F = new Dictionary<string, double> { { "index", index }, { "reset", reset }, { "count", passes }, { "value", passes } }
            });
        }

        /// <summary>
        /// Repeat(Event, Iterations 0-5000, Cells) runs the cells Iterations + 1 times; RepeatUntil(Event, Exit, Max, Cells)
        /// runs them until the Exit cell is not 0 after a pass, at most Max + 1 times (the help: the iterations are the
        /// repetitions after the first execution). Each
        /// pass works out the cells of the range again in address order, with GetLoopCount the pass's index (from 0) and
        /// GetLoopReset 1 in the first pass; a StoreData or a counter inside keeps what each pass gave it. The cells
        /// outside read the last pass. The loop cell holds the number of passes run.
        /// </summary>
        static BVal Loop(string name, string fn, List<Node> args, BenchEval ev)
        {
            bool until = fn == "repeatuntil";
            int need = until ? 4 : 3;
            if (args.Count != need)
                return BVal.E("Error in input arguments: " + (until ? "RepeatUntil takes Event, Exit Condition, Max Iterations, Cells" : "Repeat takes Event, Iterations, Cells"));
            var range = LoopRange(args[need - 1]);
            if (range == null) return BVal.E("Error in input arguments: the cells to repeat are a range such as B5:F12");
            var self = Norm(ev.CurrentAddr ?? "");
            if (InRange(range, self)) return BVal.E("Error in input arguments: the loop's own cell is inside the range it repeats");
            var e = Eval(args[0], ev);
            object held;
            ev.State.TryGetValue("loop|" + self, out held);
            if (!Fires(e)) return held as BVal ?? LoopValue(0, 0, 0);
            var nv = Eval(args[until ? 2 : 1], ev);
            if (nv.IsError) return nv;
            double n = Num(nv);
            if (double.IsNaN(n) || n < 0 || n > 5000) return BVal.E("Input argument is out of range: " + (until ? "Max Iterations " : "Iterations ") + nv.Show() + " (0-5000)");
            int passes = (int)n + 1, done = 0;
            var inside = ev.Sheet.Cells.Where(c => !c.IsText && c.Expression.Length > 0 && InRange(range, Norm(c.Address)))
                                     .OrderBy(c => c.Row).ThenBy(c => c.Col).Select(c => Norm(c.Address)).ToList();
            try
            {
                for (int i = 0; i < passes; i++)
                {
                    ev.ActiveLoops[self] = LoopValue(i, i == 0 ? 1 : 0, i + 1);
                    foreach (var a in inside) ev.Forget(a);
                    foreach (var a in inside) ev.Value(a);
                    done = i + 1;
                    if (until)
                    {
                        var x = Eval(args[1], ev);
                        if (!x.IsError && Num(x) != 0) break;
                    }
                }
            }
            finally { ev.ActiveLoops.Remove(self); }
            var res = LoopValue(done - 1, 0, done);
            ev.State["loop|" + self] = res;
            return res;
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
            if (o.Type != "Delay" && o.Type != "Stats" && o.Type != "Counts" && o.Type != "Count" && o.Type != "Store") return null;
            if (fn == "getvalue" && o.Held != null)
            {
                int j = (int)Arg(av, 1, 0);
                if (j < 0 || j >= o.Held.Count) return BVal.E(name + ": no value " + j + " (" + o.Held.Count + " stored)");
                return o.Held[j];
            }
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
