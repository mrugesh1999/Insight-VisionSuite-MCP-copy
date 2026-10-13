using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace IsvsMcp
{
    /// <summary>
    /// The saved state of interactive spreadsheet controls (CheckBox, Button, ListBox, EditRegion, EditCompositeRegion),
    /// in the byte layout Vision Suite itself writes - reverse-engineered from jobs saved by In-Sight 26.2 and checked
    /// byte for byte by --selftest. With it a design can place a region where the part is and a checkbox that starts
    /// ticked, and the engineer then adjusts them by dragging in Vision Suite instead of editing numbers.
    ///
    ///   CheckBox   int32 value, label
    ///   Button     20 zero bytes, label
    ///   ListBox    int32 selected, 16 zero bytes, int32 total bytes of the items, int32 item count, items (0-terminated), 3 zero bytes
    ///   EditRegion 7 floats relative to the fixture (y, x, height, width, angle, curve, 0), the same 7 in image
    ///              coordinates, int32 name length, name, 4 zero bytes
    ///   EditCompositeRegion  byte shape count, per shape: byte add (1) / subtract (0), byte type (1 rectangle: y, x,
    ///              height, width, angle, curve; 3 circle: y, x, radius; 4 annulus: y, x, inner, outer), all of that
    ///              relative to the fixture and again in image coordinates, int32 name length, name, 0
    ///   label      int32 length incl. the terminating 0 (0 when empty), the characters, the 0, 3 zero bytes
    /// Angles are degrees.
    /// </summary>
    public static class ControlStates
    {
        public static JsonObject Bytes(byte[] b)
        {
            return Json.Obj("$type", "Byte[]", "sz", b.Length, "base64", Convert.ToBase64String(b));
        }

        static void Label(BinaryWriter w, string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text ?? "");
            w.Write(bytes.Length == 0 ? 0 : bytes.Length + 1);
            w.Write(bytes);
            if (bytes.Length > 0) w.Write((byte)0);
            w.Write(new byte[3]);
        }

        public static byte[] CheckBox(string label, bool value)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write(value ? 1 : 0);
                Label(w, label);
                w.Flush();
                return ms.ToArray();
            }
        }

        public static byte[] Button(string label)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write(new byte[20]);
                Label(w, label);
                w.Flush();
                return ms.ToArray();
            }
        }

        public static byte[] ListBox(IList<string> items, int selected)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write(selected);
                w.Write(new byte[16]);
                var all = new List<byte>();
                foreach (var it in items) { all.AddRange(Encoding.UTF8.GetBytes(it ?? "")); all.Add(0); }
                w.Write(all.Count);
                w.Write(items.Count);
                w.Write(all.ToArray());
                w.Write(new byte[3]);
                w.Flush();
                return ms.ToArray();
            }
        }

        /// <summary>A shape of a region, in image pixels (x right, y down, angle in degrees).</summary>
        public sealed class Shape
        {
            public string Kind = "rect";     // rect, circle, annulus
            public bool Add = true;
            public double X, Y, W, H, Angle, Curve, R, Inner, Outer;

            public static Shape From(JsonObject o)
            {
                var s = new Shape
                {
                    Kind = (o.Str("shape") ?? o.Str("type") ?? (o.Has("r") || o.Has("radius") ? "circle" : o.Has("inner") || o.Has("r_inner") ? "annulus" : "rect")).ToLowerInvariant(),
                    Add = !o.Has("add") || o.Bool("add"),
                    X = o.Num("x"), Y = o.Num("y"), W = o.Num("w", o.Num("width")), H = o.Num("h", o.Num("height")), Angle = o.Num("angle"), Curve = o.Num("curve"),
                    R = o.Num("r", o.Num("radius")), Inner = o.Num("inner", o.Num("r_inner")), Outer = o.Num("outer", o.Num("r_outer"))
                };
                if (o.Has("subtract") && o.Bool("subtract")) s.Add = false;
                if (s.Kind == "rectangle" || s.Kind == "region") s.Kind = "rect";
                if (s.Kind != "rect" && s.Kind != "circle" && s.Kind != "annulus") throw new ToolException("Region shape '" + s.Kind + "' is not supported: use rect, circle or annulus.");
                if (s.Kind == "rect" && (s.W <= 0 || s.H <= 0)) throw new ToolException("A rect region needs w and h (pixels).");
                if (s.Kind == "circle" && s.R <= 0) throw new ToolException("A circle region needs r (radius in pixels).");
                if (s.Kind == "annulus" && (s.Outer <= s.Inner || s.Inner < 0)) throw new ToolException("An annulus region needs inner < outer radius.");
                return s;
            }

            /// <summary>The same shape seen from a fixture at (fx, fy, angle fa): the region moves and turns with the fixture.</summary>
            public Shape RelativeTo(double fx, double fy, double fa)
            {
                double t = -fa * Math.PI / 180, dx = X - fx, dy = Y - fy;
                var s = (Shape)MemberwiseClone();
                s.X = dx * Math.Cos(t) - dy * Math.Sin(t);
                s.Y = dx * Math.Sin(t) + dy * Math.Cos(t);
                s.Angle = Angle - fa;
                return s;
            }
        }

        static void Floats(BinaryWriter w, params double[] v) { foreach (var x in v) w.Write((float)x); }

        public static byte[] EditRegion(Shape s, Shape relative, string name)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                Floats(w, relative.Y, relative.X, relative.H, relative.W, relative.Angle, relative.Curve, 0);
                Floats(w, s.Y, s.X, s.H, s.W, s.Angle, s.Curve, 0);
                var nb = Encoding.UTF8.GetBytes(name ?? "");
                w.Write(nb.Length);
                w.Write(nb);
                w.Write(new byte[4]);
                w.Flush();
                return ms.ToArray();
            }
        }

        static void CompositeBlock(BinaryWriter w, IList<Shape> shapes)
        {
            w.Write((byte)shapes.Count);
            foreach (var s in shapes)
            {
                w.Write((byte)(s.Add ? 1 : 0));
                switch (s.Kind)
                {
                    case "circle": w.Write((byte)3); Floats(w, s.Y, s.X, s.R); break;
                    case "annulus": w.Write((byte)4); Floats(w, s.Y, s.X, s.Inner, s.Outer); break;
                    default: w.Write((byte)1); Floats(w, s.Y, s.X, s.H, s.W, s.Angle, s.Curve); break;
                }
            }
        }

        public static byte[] EditCompositeRegion(IList<Shape> shapes, IList<Shape> relative, string name)
        {
            if (shapes.Count == 0 || shapes.Count > 255) throw new ToolException("A composite region needs 1 to 255 shapes.");
            if (!shapes[0].Add) throw new ToolException("The first shape of a composite region must add area (subtract shapes come after it).");
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                CompositeBlock(w, relative);
                CompositeBlock(w, shapes);
                var nb = Encoding.UTF8.GetBytes(name ?? "");
                w.Write(nb.Length);
                w.Write(nb);
                w.Write((byte)0);
                w.Flush();
                return ms.ToArray();
            }
        }

        /// <summary>--selftest: the encoders reproduce controls saved by Vision Suite 26.2 byte for byte.</summary>
        public static List<string> SelfTest()
        {
            var fails = new List<string>();
            Action<string, byte[], string> check = (what, got, b64) =>
            {
                if (Convert.ToBase64String(got) != b64) fails.Add(what + ": got " + Convert.ToBase64String(got) + " expected " + b64);
            };
            check("CheckBox", CheckBox("ShowModelRegion", false), "AAAAABAAAABTaG93TW9kZWxSZWdpb24AAAAA");
            check("CheckBox on", CheckBox("ShowGraphics", true), "AQAAAA0AAABTaG93R3JhcGhpY3MAAAAA");
            check("CheckBox empty", CheckBox("", false), "AAAAAAAAAAAAAAA=");
            check("Button", Button("Train"), "AAAAAAAAAAAAAAAAAAAAAAAAAAAGAAAAVHJhaW4AAAAA");
            check("ListBox", ListBox(new[] { "Off", "On" }, 1), "AQAAAAAAAAAAAAAAAAAAAAAAAAAHAAAAAgAAAE9mZgBPbgAAAAA=");
            var rect = new Shape { Kind = "rect", X = 299.2699890136719, Y = 517.5733032226563, W = 901.7928466796875, H = 249.64981079101563 };
            check("EditRegion", EditRegion(rect, rect, "Search Region"), "sWQBRI+ilUNapnlDvnJhRAAAAAAAAAAAAAAAALFkAUSPopVDWqZ5Q75yYUQAAAAAAAAAAAAAAAANAAAAU2VhcmNoIFJlZ2lvbgAAAAA=");
            var search = new Shape { Kind = "rect", X = 277.26971435546877, Y = 535.3204956054688, W = 911.9992065429688, H = 569.164306640625, Angle = 355.99853515625, Curve = 13.170734405517579 };
            check("EditCompositeRegion", EditCompositeRegion(new[] { search }, new[] { search }, "Search"), "AQEBg9QFRIaiikOESg5E8/9jRND/sUNUu1JBAQEBg9QFRIaiikOESg5E8/9jRND/sUNUu1JBBgAAAFNlYXJjaAA=");
            return fails;
        }
    }
}
