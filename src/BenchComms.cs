using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace IsvsMcp
{
    /// <summary>One field of a FormatOutputBuffer / FormatInputBuffer: where it sits, its type and what it holds.</summary>
    public sealed class BenchField
    {
        public int Offset, Bytes;
        public string Type;
        public double Num;
        public string Text;
        /// <summary>What the type does to the value: the fraction dropped, out of the type's range, cut to N bytes.</summary>
        public string Note;

        public string Show()
        {
            var v = Text != null ? "\"" + Text + "\"" : Bench.Fmt(Num);
            return Offset + ":" + Type + "=" + v + (Note != null ? " (" + Note + ")" : "");
        }
    }

    /// <summary>
    /// Events and communications on the bench (events-registers and communications cards). The bench runs the images
    /// one after another as the camera does Online: $A$0 and Event(1) (Acquisition Job Complete) fire on every image,
    /// Event(35) (Job Load Complete) before the first one, and the other events (discrete inputs, external events,
    /// serial, buttons) only where inputs= says so. The output cells are worked out to what the camera would send Online
    /// (the emulator shows #ERR in them): the discrete lines, the PLC result buffer field by field, the file names and
    /// data of WriteImage and WriteData, the TCP and serial strings, and the events SetEvent queues. Nothing is sent.
    /// The read cells (ReadDiscrete, ReadUserDataBuffer, ReadDevice, ReadSerial) take their value from inputs=.
    /// </summary>
    public static partial class Bench
    {
        /// <summary>Communication functions the bench works out (exactly: they compute, they send nothing).</summary>
        static readonly HashSet<string> CommsFns = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Event", "SetEvent", "WriteDiscrete", "FormatOutputBuffer", "CombineOutputBuffers", "WriteResultsBuffer", "FormatInputBuffer",
            "GetBufferData", "WriteImage", "WriteData", "TCPClient", "TCPServer", "WriteDevice", "WriteSerial",
        };

        /// <summary>Functions that send something when their event fires: the camera does it Online, the emulator shows #ERR.</summary>
        static readonly HashSet<string> SendFns = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "SetEvent", "WriteDiscrete", "WriteResultsBuffer", "WriteImage", "WriteData", "WriteDevice", "WriteSerial", "TCPClient", "TCPServer",
        };

        /// <summary>Reads of data from outside the camera: their value comes from inputs= on the bench.</summary>
        static readonly HashSet<string> InputFns = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "ReadDiscrete", "ReadUserDataBuffer", "ReadLatchedUserDataBuffer", "ReadDevice", "ReadSerial",
        };

        public static bool IsComms(string name) { return CommsFns.Contains(name); }
        public static bool IsSend(string name) { return SendFns.Contains(name); }
        public static bool IsInput(string name) { return InputFns.Contains(name); }

        /// <summary>The documented event codes (events-registers card, Event codes).</summary>
        static string EventName(int code)
        {
            switch (code)
            {
                case 0: return "Acquisition Missed";
                case 1: return "Acquisition Job Complete";
                case 2: return "Encoder Overrun";
                case 3: return "AutoFocus Complete";
                case 22: return "Network Error";
                case 32: return "Manual Acquire";
                case 33: return "Online/Offline";
                case 35: return "Job Load Complete";
                case 36: return "Serial";
            }
            if (code >= 100 && code <= 107) return "Discrete " + (code - 100);
            if (code >= 200 && code <= 207) return "External " + (code - 200);
            return null;
        }

        static readonly Regex BufferTypeRx = new Regex(@"^([0-9]+)?(b|i|u|il|ul|uq|d|f|~?s([0-9]{1,6}))$", RegexOptions.IgnoreCase);

        static BVal Comms(string name, string fn, List<Node> args, BenchEval ev)
        {
            var av = args.Select(a => Eval(a, ev)).ToArray();
            switch (fn)
            {
                case "event": return EventValue(av, ev);
                case "setevent": return SetEventValue(av, ev);
                case "writediscrete": return WriteDiscreteValue(av, ev);
                case "formatoutputbuffer": return OutputBuffer(av);
                case "combineoutputbuffers": return CombineBuffers(av);
                case "writeresultsbuffer": return WriteResults(av, ev);
                case "formatinputbuffer": return InputFormat(av);
                case "getbufferdata": return BufferData(av);
                case "writeimage": return WriteImageValue(av, ev);
                case "writedata": return WriteDataValue(av, ev);
                case "tcpclient":
                case "tcpserver": return DeviceValue(fn, av);
                case "writedevice": return WriteDeviceValue(av, ev);
                case "writeserial": return WriteSerialValue(av, ev);
            }
            return BVal.E(name + " is not modelled on the bench");
        }

        // ----------------------------------------------------------------- events

        static BVal EventValue(BVal[] av, BenchEval ev)
        {
            // Event(Trigger): a given input (inputs=) says whether it fired on this image; that is handled before here
            if (av.Length != 1 || av[0].IsError) return av.Length == 1 ? av[0] : BVal.E("Event takes one event code");
            double d = Num(av[0]);
            int code = (int)d;
            var what = double.IsNaN(d) || d != code ? null : EventName(code);
            if (what == null) return BVal.E("Input argument is out of range: " + av[0].Show() + " is not an event code (0, 1, 2, 3, 22, 32, 33, 35, 36, 100-107, 200-207)");
            bool fires = code == 1;
            if (code == 35)
            {
                // Job Load Complete: once, before the first image of the run
                var key = "event35|" + Norm(ev.CurrentAddr ?? "");
                fires = !ev.State.ContainsKey(key);
                ev.State[key] = true;
            }
            return BVal.S(new BStruct { Type = "Event", Text = what, F = new Dictionary<string, double> { { "code", code }, { "fires", fires ? 1 : 0 } } });
        }

        static BVal SetEventValue(BVal[] av, BenchEval ev)
        {
            // SetEvent(Trigger): -1, 32 or 200-207, queued to run after the current job
            if (av.Length != 1) return BVal.E("SetEvent takes one event code");
            if (av[0].IsError) return av[0];
            double d = Num(av[0]);
            int code = (int)d;
            if (double.IsNaN(d) || d != code || !(code == -1 || code == 32 || (code >= 200 && code <= 207)))
                return BVal.E("Input argument is out of range: SetEvent takes -1 (none), 32 (manual acquire) or 200-207 (External 0-7)");
            if (code == -1) return Sent(ev, "SetEvent", "no event (-1)", true);
            return Sent(ev, "SetEvent", "queues " + (code == 32 ? "a manual acquisition (32): one more image" : "External " + (code - 200) + " (Event(" + code + "))") +
                                        " after this image", true);
        }

        // ----------------------------------------------------------------- outputs

        /// <summary>An output cell's value; the line is listed in the bench's outputs of this image.</summary>
        static BVal Sent(BenchEval ev, string fn, string what, bool sent)
        {
            if (ev.CurrentAddr != null) ev.Result.Outputs[Norm(ev.CurrentAddr)] = fn + ": " + what;
            return BVal.S(new BStruct { Type = "Output", Text = what, F = new Dictionary<string, double> { { "sent", sent ? 1 : 0 } } });
        }

        /// <summary>Its event did not fire on this image: nothing is sent and the cell keeps its value.</summary>
        static BVal NotSent(BenchEval ev, string fn)
        {
            if (ev.CurrentAddr != null) ev.Result.Outputs[Norm(ev.CurrentAddr)] = fn + ": -";
            return BVal.S(new BStruct { Type = "Output", Text = "not sent (its event did not fire)", F = new Dictionary<string, double> { { "sent", 0 } } });
        }

        static BVal FirstErrorFrom(BVal[] av, int from)
        {
            for (int i = from; i < av.Length; i++)
            {
                if (av[i].IsError) return av[i];
                if (av[i].Kind == BKind.List) { var e = FirstError(av[i].Items); if (e != null) return e; }
            }
            return null;
        }

        /// <summary>An output whose argument is #ERR sends nothing and shows that error.</summary>
        static BVal NotWritten(BenchEval ev, string fn, BVal err)
        {
            if (ev.CurrentAddr != null) ev.Result.Outputs[Norm(ev.CurrentAddr)] = fn + ": nothing sent (#ERR: " + err.Text + ")";
            return err;
        }

        static bool IsInt(double d) { return !double.IsNaN(d) && d == Math.Floor(d); }

        static BVal WriteDiscreteValue(BVal[] av, BenchEval ev)
        {
            // WriteDiscrete(Event, StartBit, NumberOfBits, Value[, OverrideOutputDelay, OutputDelayMs]); Online only. Value is a
            // positive integer, the decimal of the bits written; the cell holds the value written, #ERR for an invalid input
            if (av.Length < 4 || av.Length > 6)
                return BVal.E("Error in input arguments: WriteDiscrete takes Event, Start Bit, Number of Bits, Value[, Override Output Delay, Output Delay] (the help's syntax line leaves Value out)");
            object last;
            ev.State.TryGetValue("written|" + Norm(ev.CurrentAddr ?? ""), out last);
            if (!Fires(av[0])) { NotSent(ev, "WriteDiscrete"); return last as BVal ?? BVal.N(0); }
            var err = FirstErrorFrom(av, 1);
            if (err != null) return NotWritten(ev, "WriteDiscrete", err);
            double s = Num(av[1]), n = Num(av[2]), v = Num(av[3]);
            if (!IsInt(s) || !IsInt(n) || s < 0 || n < 1 || s + n > 16) return BVal.E("Input argument is out of range: start bit " + av[1].Show() + ", " + av[2].Show() + " bit(s)");
            if (double.IsNaN(v)) return BVal.E("Error in input arguments: the Value '" + av[3].Show() + "' is not a number");
            if (v < 0) return NotWritten(ev, "WriteDiscrete", BVal.E("Input argument is out of range: the Value " + av[3].Show() + " is negative (a positive integer, the decimal of the bits)"));
            long word = (long)Math.Truncate(v);
            var notes = new List<string>();
            if (v != word) notes.Add("the fraction of " + Fmt(v) + " is dropped");
            long max = (1L << (int)n) - 1;
            // help 26.2: the maximum value depends on the bits written, and the function returns #ERR for any invalid input
            if (word < 0 || word > max) return NotWritten(ev, "WriteDiscrete", BVal.E("Input argument is out of range: the Value " + word + " does not fit in " + Fmt(n) + " bit(s) (0-" + max + ")"));
            var lines = new StringBuilder();
            for (int i = 0; i < (int)n; i++) lines.Append(i == 0 ? "" : " ").Append("OUT").Append((int)s + i).Append('=').Append((word >> i) & 1);
            if (av.Length > 4 && Num(av[4]) != 0) notes.Add("output delay " + Fmt(Arg(av, 5, 0)) + " ms, which needs Output Delay enabled in Discrete I/O Settings (else #ERR)");
            Sent(ev, "WriteDiscrete", lines + " (value " + word + ")" + (notes.Count > 0 ? "; " + string.Join("; ", notes.ToArray()) : ""), true);
            var written = BVal.N(word);
            ev.State["written|" + Norm(ev.CurrentAddr ?? "")] = written;
            return written;
        }

        static BVal OutputBuffer(BVal[] av)
        {
            // FormatOutputBuffer(WithErr, Format, Value1, ...): one type per value, b i u il ul d f uq sN ~sN, colon separated.
            // WithErr 0 (the default) puts the data in the buffer even when an input is #ERR; 1 makes the cell #ERR and
            // stores nothing (help)
            if (av.Length < 2) return BVal.E("Error in input arguments: FormatOutputBuffer takes WithErr, Format, Value1, ...");
            if (av[1].IsError) return av[1];
            var format = av[1].Kind == BKind.Text ? av[1].Text : null;
            if (format == null) return BVal.E("Error in input arguments: the Format must be a text such as \"d:d:f\"");
            if (format.Length > 256) return BVal.E("Error in input arguments: the Format is " + format.Length + " characters; it takes at most 256");
            var values = Flat(av.Skip(2));
            var fields = new List<BenchField>();
            if (format.Trim().Length == 0) return BVal.S(new BStruct { Type = "Buffer", Text = "", Fields = fields, F = new Dictionary<string, double> { { "bytes", 0 } } });
            var types = format.Split(':').Select(t => t.Trim()).ToList();
            if (types.Count != values.Count)
                return BVal.E("Error in input arguments: the format lists " + types.Count + " type(s) for " + values.Count + " value(s); give one type per value, in order");
            var e = FirstError(values);
            bool withErr = av[0].IsError || Num(av[0]) != 0;
            if (e != null && withErr) return e;
            int at = 0;
            for (int i = 0; i < types.Count; i++)
            {
                // with WithErr 0 an #ERR value still takes its place; what the camera puts there is not documented, 0 is shown
                var f = TypedField(types[i], values[i].IsError ? BVal.N(0) : values[i], ref at);
                if (f != null && values[i].IsError) f.Note = "#ERR: WithErr 0 still sends the buffer; the help does not say what this field holds";
                if (f == null) return BVal.E("Error in input arguments: format type '" + types[i] + "' is not one of b, i, u, il, ul, d, f, uq, sN or ~sN");
                if (f.Type == "?") return BVal.E("Error in input arguments: '" + values[i].Show() + "' is not a number for type " + types[i]);
                fields.Add(f);
            }
            return BVal.S(new BStruct { Type = "Buffer", Text = format, Fields = fields, F = new Dictionary<string, double> { { "bytes", at }, { "count", fields.Count } } });
        }

        /// <summary>One value packed as its type; null for an unknown type, Type "?" for text in a number type.</summary>
        static BenchField TypedField(string type, BVal value, ref int at)
        {
            var m = BufferTypeRx.Match(type);
            if (!m.Success) return null;
            var ty = m.Groups[2].Value.ToLowerInvariant();
            var f = new BenchField { Type = type, Offset = m.Groups[1].Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : at };
            if (m.Groups[3].Success)
            {
                f.Bytes = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
                var s = value == null ? "" : value.Show();
                var bytes = Encoding.UTF8.GetByteCount(s);
                if (bytes > f.Bytes)
                {
                    while (s.Length > 0 && Encoding.UTF8.GetByteCount(s) > f.Bytes) s = s.Substring(0, s.Length - 1);
                    f.Note = "cut to " + f.Bytes + " bytes";
                }
                f.Text = s;
            }
            else
            {
                double d = value == null ? 0 : Num(value);
                if (double.IsNaN(d)) { f.Type = "?"; return f; }
                double lo, hi;
                switch (ty)
                {
                    case "b": f.Bytes = 1; lo = 0; hi = 1; d = d != 0 ? 1 : 0; break;
                    case "i": f.Bytes = 1; lo = -128; hi = 127; break;
                    case "u": f.Bytes = 1; lo = 0; hi = 255; break;
                    case "il": f.Bytes = 2; lo = -32768; hi = 32767; break;
                    case "ul": f.Bytes = 2; lo = 0; hi = 65535; break;
                    case "d": f.Bytes = 4; lo = int.MinValue; hi = int.MaxValue; break;
                    case "uq": f.Bytes = 8; lo = 0; hi = 18446744073709551615.0; break;
                    default: f.Bytes = 4; lo = -float.MaxValue; hi = float.MaxValue; break;   // f: float32
                }
                if (ty == "f")
                {
                    // float32 keeps about 7 digits: say so only when that changes the value a PLC reads
                    var fl = (float)d;
                    if (Math.Abs(fl - d) > 1e-6 * Math.Max(1, Math.Abs(d))) f.Note = "float32 keeps " + ((double)fl).ToString("R", CultureInfo.InvariantCulture);
                    d = Math.Abs(fl - d) > 1e-6 * Math.Max(1, Math.Abs(d)) ? fl : d;
                }
                else if (ty != "b")
                {
                    if (d != Math.Truncate(d)) { f.Note = "the fraction of " + Fmt(d) + " is dropped: scale it, or send it as f"; d = Math.Truncate(d); }
                    if (d < lo || d > hi) f.Note = (f.Note != null ? f.Note + "; " : "") + Fmt(d) + " is out of the range of " + ty + " (" + Fmt(lo) + " to " + Fmt(hi) + "): check what the camera sends";
                }
                f.Num = d;
            }
            if (!m.Groups[1].Success) at += f.Bytes; else at = Math.Max(at, f.Offset + f.Bytes);
            return f;
        }

        static BVal CombineBuffers(BVal[] av)
        {
            // CombineOutputBuffers(Buffer1, ...): one packet, at most 128 elements and 4,000 bytes
            var bufs = Flat(av);
            var e = FirstError(bufs);
            if (e != null) return e;
            var fields = new List<BenchField>();
            int at = 0;
            foreach (var b in bufs)
            {
                if (b.Kind != BKind.Struct || b.Obj.Type != "Buffer") return BVal.E("Error in input arguments: CombineOutputBuffers takes FormatOutputBuffer cells");
                int size = (int)b.Obj.Field("bytes", 0);
                foreach (var f in b.Obj.Fields)
                    fields.Add(new BenchField { Offset = at + f.Offset, Bytes = f.Bytes, Type = f.Type, Num = f.Num, Text = f.Text, Note = f.Note });
                at += size;
            }
            if (fields.Count > 128 || at > 4000)
                return BVal.E("Input argument is out of range: " + fields.Count + " element(s) and " + at + " bytes; CombineOutputBuffers takes at most 128 elements and 4,000 bytes");
            return BVal.S(new BStruct { Type = "Buffer", Text = "combined", Fields = fields, F = new Dictionary<string, double> { { "bytes", at }, { "count", fields.Count } } });
        }

        static readonly string[] Protocols = { null, "EtherNet/IP", "PROFINET", "SLMP", "Modbus TCP" };

        static string OrderName(int order, int protocol)
        {
            switch (order)
            {
                case 0: return "big endian";
                case 1: return "little endian";
                case 2: return "big endian with 16-bit word swapping";
                case 3: return "little endian with 16-bit word swapping";
            }
            // 100: the protocol's default (communications card)
            if (protocol == 1 || protocol == 3) return "little endian (" + Protocols[protocol] + " default)";
            if (protocol == 2 || protocol == 4) return "big endian (" + Protocols[protocol] + " default)";
            return "the enabled protocol's default order";
        }

        static string FieldsText(List<BenchField> fields, int max)
        {
            return string.Join(", ", fields.Take(max).Select(f => f.Show()).ToArray()) + (fields.Count > max ? " +" + (fields.Count - max) + " more" : "");
        }

        static BVal WriteResults(BVal[] av, BenchEval ev)
        {
            // WriteResultsBuffer(Event, InspectionID, Buffer, ResultCode, Protocol, ByteWordOrder)
            if (av.Length != 6) return BVal.E("Error in input arguments: WriteResultsBuffer takes Event, Inspection ID, Buffer, Result Code, Protocol, Byte/Word Order");
            if (!Fires(av[0])) return NotSent(ev, "WriteResultsBuffer");
            var err = FirstErrorFrom(av, 2);
            if (err != null) return NotWritten(ev, "WriteResultsBuffer", err);
            var buf = av[2];
            if (buf.Kind != BKind.Struct || buf.Obj.Type != "Buffer") return BVal.E("Error in input arguments: the Buffer must be a FormatOutputBuffer or CombineOutputBuffers cell");
            double code = Num(av[3]), p = Num(av[4]), o = Num(av[5]);
            int protocol = (int)p, order = (int)o;
            if (!IsInt(p) || !(protocol >= 1 && protocol <= 4 || protocol == 100)) return BVal.E("Input argument is out of range: protocol " + av[4].Show() + " (1 EtherNet/IP, 2 PROFINET, 3 SLMP, 4 Modbus TCP, 100 the enabled protocol)");
            if (!IsInt(o) || !(order >= 0 && order <= 3 || order == 100)) return BVal.E("Input argument is out of range: byte/word order " + av[5].Show() + " (0-3 or 100)");
            if (double.IsNaN(code)) return BVal.E("Error in input arguments: the Result Code '" + av[3].Show() + "' is not a number");
            int bytes = (int)buf.Obj.Field("bytes", 0);
            var to = protocol == 100 ? "the enabled protocol" : Protocols[protocol];
            var notes = new List<string>();
            if ((protocol == 1 || protocol == 100) && bytes > 484) notes.Add(bytes + " bytes are more than the 484 bytes of EtherNet/IP Inspection Results");
            return Sent(ev, "WriteResultsBuffer", "to " + to + ", result code " + Fmt(Math.Truncate(code)) + ", " + bytes + " bytes, " + OrderName(order, protocol) + ": " +
                                                  FieldsText(buf.Obj.Fields, 16) + (notes.Count > 0 ? "; " + string.Join("; ", notes.ToArray()) : ""), true);
        }

        static BVal InputFormat(BVal[] av)
        {
            // FormatInputBuffer(Format): the layout of the PLC's User Data; "" is an argument error
            if (av.Length != 1) return BVal.E("Error in input arguments: FormatInputBuffer takes one Format");
            if (av[0].IsError) return av[0];
            var format = av[0].Kind == BKind.Text ? av[0].Text.Trim() : "";
            if (format.Length == 0) return BVal.E("Error in input arguments: FormatInputBuffer(\"\") has no fields");
            var fields = new List<BenchField>();
            int at = 0;
            foreach (var t in format.Split(':').Select(x => x.Trim()))
            {
                var f = TypedField(t, BVal.N(0), ref at);
                if (f == null) return BVal.E("Error in input arguments: format type '" + t + "' is not one of b, i, u, il, ul, d, f, uq, sN or ~sN");
                fields.Add(f);
            }
            return BVal.S(new BStruct { Type = "InFormat", Text = format, Fields = fields, F = new Dictionary<string, double> { { "bytes", at }, { "count", fields.Count } } });
        }

        static BVal BufferData(BVal[] av)
        {
            // GetBufferData(ReadBuffer, Index): element Index, from 0
            if (av.Length != 2) return BVal.E("Error in input arguments: GetBufferData takes Read Buffer, Index");
            if (av[0].IsError) return av[0];
            if (av[1].IsError) return av[1];
            double i = Num(av[1]);
            var o = av[0].Kind == BKind.Struct ? av[0].Obj : null;
            if (o == null || o.Type != "UserData" || o.Fields == null) return BVal.E("Error in input arguments: GetBufferData reads a ReadUserDataBuffer cell");
            if (!IsInt(i) || i < 0 || i >= o.Fields.Count) return BVal.E("Input argument is out of range: index " + av[1].Show() + " (the buffer holds " + o.Fields.Count + ")");
            var f = o.Fields[(int)i];
            return f.Text != null ? BVal.T(f.Text) : BVal.N(f.Num);
        }

        static string StorageName(double s)
        {
            switch ((int)s) { case 0: return "the camera (local device)"; case 1: return "FTP"; case 2: return "SFTP"; case 3: return "TCP server"; }
            return null;
        }

        static string Where(BVal[] av, int storage, int server, int path)
        {
            var st = StorageName(Num(av[storage]));
            var host = av[server].Show();
            var folder = av[path].Show().Trim('/', '\\');
            return (st ?? "storage " + av[storage].Show()) + ((int)Num(av[storage]) == 0 ? "" : " " + (host.Length > 0 ? host : "(no server)")) + (folder.Length > 0 ? ", folder " + folder : "");
        }

        static BVal WriteImageValue(BVal[] av, BenchEval ev)
        {
            // 12 arguments (the form Vision Suite stores): Image, Event, Storage, Server, User, Password, File Path, File Name,
            // Format, Max Append, Reset, Overlay Graphics. 18 (the help's syntax line): Block Execution and Timeout after
            // Password, Resolution after the format, three file-cleanup arguments at the end
            bool longForm = av.Length == 18;
            if (av.Length != 12 && !longForm) return BVal.E("Error in input arguments: WriteImage takes 12 arguments (the form Vision Suite stores) or the help's 18");
            if (!Fires(av[1])) return NotSent(ev, "WriteImage");
            var err = FirstErrorFrom(av, 0);
            if (err != null) return NotWritten(ev, "WriteImage", err);
            if (av[0].Kind != BKind.Struct || av[0].Obj.Type != "Image") return BVal.E("Error in input arguments: WriteImage's first argument is the image ($A$0)");
            int path = longForm ? 8 : 6, name = longForm ? 9 : 7, format = longForm ? 10 : 8, append = longForm ? 12 : 9, overlay = longForm ? 14 : 11;
            if (StorageName(Num(av[2])) == null) return BVal.E("Input argument is out of range: Storage " + av[2].Show() + " (0 local, 1 FTP, 2 SFTP, 3 TCP server)");
            int fmt = (int)Num(av[format]);
            var ext = fmt == 0 ? "bmp" : fmt == 1 ? "jpg" : fmt == 2 ? "png" : null;
            if (ext == null || !IsInt(Num(av[format]))) return BVal.E("Input argument is out of range: image format " + av[format].Show() + " (0 BMP, 1 JPEG, 2 PNG)");
            var file = av[name].Show();
            if (file.IndexOfAny(new[] { '/', '\\', ':', '*', '?', '"', '<', '>', '|' }) >= 0)
                return BVal.E("Error in input arguments: the file name '" + file + "' holds a character a file name cannot (use GetClock with \"%Y%m%d_%H%M%S\")");
            double max = Num(av[append]), ov = Num(av[overlay]);
            var graphics = ov == 1 ? ", graphics as an SVG file" : ov == 2 ? ", graphics drawn on the image" : "";
            return Sent(ev, "WriteImage", file + "." + ext + (max >= 0 ? " with a counter (wraps at " + Fmt(max) + ")" : "") + " to " + Where(av, 2, 3, path) + graphics, true);
        }

        static BVal WriteDataValue(BVal[] av, BenchEval ev)
        {
            // 10 arguments (the form Vision Suite stores): Data, Event, Storage, Server, User, Password, File Path, File Name,
            // Data Format, Append. 15 (the help's syntax line): Block Execution and Timeout after Password, Append before
            // Data Format, three file-cleanup arguments at the end
            bool longForm = av.Length == 15;
            if (av.Length != 10 && !longForm) return BVal.E("Error in input arguments: WriteData takes 10 arguments (the form Vision Suite stores) or the help's 15");
            if (!Fires(av[1])) return NotSent(ev, "WriteData");
            var err = FirstErrorFrom(av, 0);
            if (err != null) return NotWritten(ev, "WriteData", err);
            int path = longForm ? 8 : 6, name = longForm ? 9 : 7, format = longForm ? 11 : 8, append = longForm ? 10 : 9;
            if (StorageName(Num(av[2])) == null) return BVal.E("Input argument is out of range: Storage " + av[2].Show() + " (0 local, 1 FTP, 2 SFTP, 3 MQTT in Vision Suite's snippet)");
            var exts = new[] { "txt", "html", "xml", "csv", "json", "" };
            double fd = Num(av[format]);
            if (!IsInt(fd) || fd < 0 || fd > 5) return BVal.E("Input argument is out of range: data format " + av[format].Show() + " (0 TXT, 1 HTML, 2 XML, 3 CSV; 4 JSON and 5 no type in Vision Suite's snippet)");
            var ext = exts[(int)fd];
            var data = av[0].Kind == BKind.Struct && av[0].Obj.Type == "Buffer" ? "buffer " + FieldsText(av[0].Obj.Fields, 8) : av[0].Show();
            if (data.Length > 120) data = data.Substring(0, 117) + "...";
            return Sent(ev, "WriteData", (Num(av[append]) != 0 ? "appends" : "writes") + " \"" + data + "\" to " + av[name].Show() + (ext.Length > 0 ? "." + ext : "") + " on " + Where(av, 2, 3, path), true);
        }

        static string PacketName(int packet)
        {
            switch (packet) { case 0: return "CR+LF"; case 1: return "CR"; case 2: return "LF"; case 3: return "NUL"; case 5: return "the custom terminator"; }
            return null;
        }

        static BVal DeviceValue(string fn, BVal[] av)
        {
            var e = FirstError(av);
            if (e != null) return e;
            if (fn == "tcpclient")
            {
                // TCPClient(Host, Port, Packet, Timeout, Terminator, MaxSize); #ERR only for bad arguments
                if (av.Length != 6) return BVal.E("Error in input arguments: TCPClient takes Host, Port, Packet, Timeout, Terminator, Max Packet Size");
                var host = av[0].Show().Trim();
                if (host.Length == 0) return BVal.E("Error in input arguments: the host is empty");
                double port = Num(av[1]), packet = Num(av[2]), timeout = Num(av[3]);
                if (!IsInt(port) || port < 1 || port > 65535) return BVal.E("Input argument is out of range: port " + av[1].Show());
                if (double.IsNaN(timeout) || timeout < 1000 || timeout > 15000) return BVal.E("Input argument is out of range: timeout " + av[3].Show() + " ms (1000-15000)");
                return BVal.S(new BStruct { Type = "Device", Text = "TCP client to " + host + ":" + Fmt(port), F = new Dictionary<string, double> { { "packet", packet }, { "terminator", Arg(av, 4, 0) } } });
            }
            // TCPServer(Port, Packet, Terminator, MaxSize): one connection at a time
            if (av.Length != 4) return BVal.E("Error in input arguments: TCPServer takes Port, Packet, Terminator, Max Packet Size");
            double sp = Num(av[0]);
            if (!IsInt(sp) || sp < 1 || sp > 65535) return BVal.E("Input argument is out of range: port " + av[0].Show());
            return BVal.S(new BStruct { Type = "Device", Text = "TCP server on port " + Fmt(sp), F = new Dictionary<string, double> { { "packet", Num(av[1]) }, { "terminator", Arg(av, 2, 0) } } });
        }

        static string DataText(BVal v)
        {
            if (v.Kind == BKind.Struct && v.Obj.Type == "Buffer") return "buffer of " + Fmt(v.Obj.Field("bytes", 0)) + " bytes: " + FieldsText(v.Obj.Fields, 8);
            return "\"" + v.Show() + "\"";
        }

        static BVal WriteDeviceValue(BVal[] av, BenchEval ev)
        {
            // WriteDevice(Event, Device, Data1, ...)
            if (av.Length < 3) return BVal.E("Error in input arguments: WriteDevice takes Event, Device, Data1, ...");
            if (!Fires(av[0])) return NotSent(ev, "WriteDevice");
            var err = FirstErrorFrom(av, 1);
            if (err != null) return NotWritten(ev, "WriteDevice", err);
            var dev = av[1];
            if (dev.Kind != BKind.Struct || dev.Obj.Type != "Device") return BVal.E("Error in input arguments: the Device must be a TCPClient or TCPServer cell");
            // measured on the emulator Online against a listener on the PC (2026-11-10): Packet 0 sent "P0" + CR LF and 5 "P5" +
            // its terminator; with Packet 4 or 6 (not in the 26.2 help) the client never connected and nothing was sent, no
            // #ERR; a FormatOutputBuffer buffer through a text packet type went out as the terminator alone
            int packet = (int)dev.Obj.Field("packet", 0);
            var term = PacketName(packet);
            if (term == null)
                return Sent(ev, "WriteDevice", dev.Obj.Text + ": nothing - Packet Type " + packet + " opens no connection (the 26.2 help lists 0-3 and 5)", false);
            var items = Flat(av.Skip(2)).ToList();
            if (items.Any(v => v.Kind == BKind.Struct && v.Obj.Type == "Buffer"))
                return Sent(ev, "WriteDevice", dev.Obj.Text + ": the " + term + " alone - a FormatOutputBuffer buffer goes out empty through a text Packet Type; send text (Stringf)", true);
            var data = string.Join(" + ", items.Select(DataText).ToArray());
            return Sent(ev, "WriteDevice", dev.Obj.Text + ": " + data + " + " + term, true);
        }

        static BVal WriteSerialValue(BVal[] av, BenchEval ev)
        {
            // WriteSerial(Event, Message, SendRawBytes): the output terminator is appended
            if (av.Length < 2 || av.Length > 3) return BVal.E("Error in input arguments: WriteSerial takes Event, Message, Send Raw Bytes");
            if (!Fires(av[0])) return NotSent(ev, "WriteSerial");
            var err = FirstErrorFrom(av, 1);
            if (err != null) return NotWritten(ev, "WriteSerial", err);
            return Sent(ev, "WriteSerial", DataText(av[1]) + " + the output terminator" + (Arg(av, 2, 0) != 0 ? " (raw bytes)" : " (UTF-8)"), true);
        }

        // ----------------------------------------------------------------- inputs (inputs=)

        /// <summary>A read cell with its value from inputs=: ReadDiscrete a word, ReadUserDataBuffer the values in the
        /// FormatInputBuffer's types, ReadDevice and ReadSerial a text.</summary>
        static BVal InputValue(string name, string fn, List<Node> args, BenchEval ev, BVal given)
        {
            var av = args.Select(a => Eval(a, ev)).ToArray();
            if (given.IsError) return given;
            switch (fn)
            {
                case "readdiscrete":
                    {
                        // ReadDiscrete(Event, StartBit, NumberOfBits): the decimal of the input bits
                        if (av.Length != 3) return BVal.E("Error in input arguments: ReadDiscrete takes Event, Start Bit, Number of Bits");
                        var e = FirstErrorFrom(av, 1);
                        if (e != null) return e;
                        double n = Num(av[2]), v = Num(given);
                        if (!IsInt(v) || v < 0 || !IsInt(n) || n < 1 || v > (1L << (int)Math.Min(30, n)) - 1)
                            return BVal.E("inputs: " + given.Show() + " is not a word of " + av[2].Show() + " input bit(s)");
                        return BVal.N(v);
                    }
                case "readuserdatabuffer":
                case "readlatcheduserdatabuffer":
                    {
                        // ReadUserDataBuffer(Event, FormatInputBuffer, Protocol, ValidateConnection, ByteWordOrder); the latched one's
                        // help (26.2) lists Protocol 0-3 or 100 (any) and Byte/Word Order 0-3 or 100 (the protocol's default)
                        if (fn == "readlatcheduserdatabuffer")
                        {
                            Func<int, bool> listed = i => { if (av.Length <= i) return true; double x = Num(av[i]); return x == 100 || (x >= 0 && x <= 3 && x == Math.Floor(x)); };
                            if (!listed(2) || !listed(4)) return BVal.E("Input argument is out of range: ReadLatchedUserDataBuffer takes Protocol and Byte/Word Order 0-3 or 100");
                        }
                        var fmt = av.Length > 1 && av[1].Kind == BKind.Struct && av[1].Obj.Type == "InFormat" ? av[1].Obj : null;
                        if (fmt == null) return av.Length > 1 && av[1].IsError ? av[1] : BVal.E("Error in input arguments: the second argument is a FormatInputBuffer cell");
                        var vals = given.Kind == BKind.List ? Flat(given.Items) : new List<BVal> { given };
                        if (vals.Count != fmt.Fields.Count)
                            return BVal.E("inputs: " + vals.Count + " value(s) for the " + fmt.Fields.Count + " field(s) of \"" + fmt.Text + "\"");
                        var fields = new List<BenchField>();
                        int at = 0;
                        for (int i = 0; i < vals.Count; i++)
                        {
                            var f = TypedField(fmt.Fields[i].Type, vals[i], ref at);
                            if (f == null || f.Type == "?") return BVal.E("inputs: '" + vals[i].Show() + "' is not a value of type " + fmt.Fields[i].Type);
                            fields.Add(f);
                        }
                        return BVal.S(new BStruct { Type = "UserData", Text = fmt.Text, Fields = fields, F = new Dictionary<string, double> { { "count", fields.Count } } });
                    }
                default:
                    // ReadDevice(Device), ReadSerial(Event): the text received
                    return BVal.T(given.Show());
            }
        }

        /// <summary>A canonical text of an input, for the content hash.</summary>
        internal static string CanonInput(BVal v)
        {
            if (v.Kind == BKind.List) return "[" + string.Join(",", v.Items.Select(CanonInput).ToArray()) + "]";
            return CanonValue(v);
        }
    }
}
