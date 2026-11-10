using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace IsvsMcp
{
    public enum TokKind { Number, String, Ident, Op, LParen, RParen, Comma, Colon, LBrace, RBrace }

    public sealed class Token
    {
        public TokKind Kind;
        public string Text;
        public int Pos;
        public override string ToString() { return Kind + ":" + Text; }
    }

    public sealed class FunctionCall
    {
        public string Name;
        public int ArgCount;
    }

    public sealed class Issue
    {
        public string Severity;   // error | warning
        public string Cell;
        public string Message;

        public override string ToString() { return Severity.ToUpperInvariant() + " " + Cell + ": " + Message; }
    }

    /// <summary>Tokenizer and static checks for In-Sight spreadsheet expressions.</summary>
    public static class Formula
    {
        private static readonly Regex RefRx = new Regex(@"^\$?([A-Za-z]{1,2})\$?(\d{1,4})$");
        private const string OpChars = "+-*/%^&|!~<>=?";

        public static List<Token> Tokenize(string expr, List<string> errors)
        {
            var toks = new List<Token>();
            if (expr == null) return toks;
            int i = 0, n = expr.Length;
            while (i < n)
            {
                char c = expr[i];
                if (char.IsWhiteSpace(c)) { i++; continue; }
                int start = i;
                if (c == '"')
                {
                    i++;
                    bool closed = false;
                    while (i < n)
                    {
                        if (expr[i] == '\\' && i + 1 < n) { i += 2; continue; }
                        if (expr[i] == '"')
                        {
                            if (i + 1 < n && expr[i + 1] == '"') { i += 2; continue; }
                            closed = true; i++; break;
                        }
                        i++;
                    }
                    if (!closed && errors != null) errors.Add("Unterminated string starting at position " + start);
                    toks.Add(new Token { Kind = TokKind.String, Text = expr.Substring(start, i - start), Pos = start });
                    continue;
                }
                if (char.IsDigit(c) || (c == '.' && i + 1 < n && char.IsDigit(expr[i + 1])))
                {
                    if (c == '0' && i + 1 < n && (expr[i + 1] == 'x' || expr[i + 1] == 'X'))
                    {
                        i += 2;
                        while (i < n && Uri.IsHexDigit(expr[i])) i++;
                    }
                    else
                    {
                        while (i < n && (char.IsDigit(expr[i]) || expr[i] == '.')) i++;
                        if (i < n && (expr[i] == 'e' || expr[i] == 'E'))
                        {
                            int save = i;
                            i++;
                            if (i < n && (expr[i] == '+' || expr[i] == '-')) i++;
                            if (i < n && char.IsDigit(expr[i])) { while (i < n && char.IsDigit(expr[i])) i++; }
                            else i = save;
                        }
                    }
                    toks.Add(new Token { Kind = TokKind.Number, Text = expr.Substring(start, i - start), Pos = start });
                    continue;
                }
                if (char.IsLetter(c) || c == '_' || c == '$')
                {
                    while (i < n && (char.IsLetterOrDigit(expr[i]) || expr[i] == '_' || expr[i] == '$' || expr[i] == '.')) i++;
                    toks.Add(new Token { Kind = TokKind.Ident, Text = expr.Substring(start, i - start), Pos = start });
                    continue;
                }
                switch (c)
                {
                    case '(': toks.Add(new Token { Kind = TokKind.LParen, Text = "(", Pos = i }); i++; continue;
                    case ')': toks.Add(new Token { Kind = TokKind.RParen, Text = ")", Pos = i }); i++; continue;
                    case '{': toks.Add(new Token { Kind = TokKind.LBrace, Text = "{", Pos = i }); i++; continue;
                    case '}': toks.Add(new Token { Kind = TokKind.RBrace, Text = "}", Pos = i }); i++; continue;
                    case ',': toks.Add(new Token { Kind = TokKind.Comma, Text = ",", Pos = i }); i++; continue;
                    case ':': toks.Add(new Token { Kind = TokKind.Colon, Text = ":", Pos = i }); i++; continue;
                }
                if (OpChars.IndexOf(c) >= 0)
                {
                    while (i < n && OpChars.IndexOf(expr[i]) >= 0 && i - start < 2) i++;
                    toks.Add(new Token { Kind = TokKind.Op, Text = expr.Substring(start, i - start), Pos = start });
                    continue;
                }
                if (errors != null) errors.Add("Unexpected character '" + c + "' at position " + i);
                i++;
            }
            return toks;
        }

        public static bool IsCellRef(string ident)
        {
            var m = RefRx.Match(ident);
            if (!m.Success) return false;
            int c, r;
            return CellAddr.TryParse(ident, out c, out r);
        }

        /// <summary>Expression body to analyse: text cells (leading ') are literals; a leading '=' is ignored.</summary>
        public static string Body(string expr)
        {
            if (string.IsNullOrEmpty(expr)) return "";
            if (expr.StartsWith("'")) return "";
            return expr.StartsWith("=") ? expr.Substring(1) : expr;
        }

        public static IEnumerable<string> FunctionNames(string expr)
        {
            return Calls(expr).Select(c => c.Name).Distinct(StringComparer.OrdinalIgnoreCase);
        }

        public static List<FunctionCall> Calls(string expr)
        {
            var toks = Tokenize(Body(expr), null);
            var calls = new List<FunctionCall>();
            for (int k = 0; k + 1 < toks.Count; k++)
            {
                if (toks[k].Kind != TokKind.Ident || toks[k + 1].Kind != TokKind.LParen) continue;
                int depth = 0, args = 0;
                bool any = false;
                for (int j = k + 1; j < toks.Count; j++)
                {
                    var t = toks[j];
                    if (t.Kind == TokKind.LParen || t.Kind == TokKind.LBrace) { depth++; if (depth > 1) any = true; continue; }
                    if (t.Kind == TokKind.RParen || t.Kind == TokKind.RBrace) { depth--; if (depth == 0) break; any = true; continue; }
                    if (depth == 1 && t.Kind == TokKind.Comma) { args++; continue; }
                    any = true;
                }
                calls.Add(new FunctionCall { Name = toks[k].Text, ArgCount = any || args > 0 ? args + 1 : 0 });
            }
            return calls;
        }

        /// <summary>Cell references in an expression, with ranges (A0:B3) expanded.</summary>
        public static List<string> CellRefs(string expr)
        {
            return RefGroups(expr).SelectMany(g => g.Value).ToList();
        }

        /// <summary>The references of an expression as written, e.g. ("B5", [B5]) and ("A3:H11", [A3 ... H11]).</summary>
        public static List<KeyValuePair<string, List<string>>> RefGroups(string expr)
        {
            var toks = Tokenize(Body(expr), null);
            var groups = new List<KeyValuePair<string, List<string>>>();
            for (int k = 0; k < toks.Count; k++)
            {
                var t = toks[k];
                if (t.Kind != TokKind.Ident || !IsCellRef(t.Text)) continue;
                if (k + 1 < toks.Count && toks[k + 1].Kind == TokKind.LParen) continue;
                if (k + 2 < toks.Count && toks[k + 1].Kind == TokKind.Colon && toks[k + 2].Kind == TokKind.Ident && IsCellRef(toks[k + 2].Text))
                {
                    var range = t.Text.Replace("$", "") + ":" + toks[k + 2].Text.Replace("$", "");
                    try { groups.Add(new KeyValuePair<string, List<string>>(range.ToUpperInvariant(), CellAddr.Expand(range))); }
                    catch (ArgumentException) { }
                    k += 2;
                    continue;
                }
                var a = CellAddr.Normalize(t.Text.Replace("$", ""));
                groups.Add(new KeyValuePair<string, List<string>>(a, new List<string> { a }));
            }
            return groups;
        }

        /// <summary>Shifts relative references the way a spreadsheet copy/fill does: A9 -> A10 for
        /// dRow=1, while $-anchored parts ($A$9, A$9, $A9) keep their anchored coordinate.</summary>
        public static string Shift(string expr, int dCol, int dRow)
        {
            if (string.IsNullOrEmpty(expr) || expr.StartsWith("'") || (dCol == 0 && dRow == 0)) return expr;
            bool hasEq = expr.StartsWith("=");
            var body = hasEq ? expr.Substring(1) : expr;
            var toks = Tokenize(body, null);
            var sb = new System.Text.StringBuilder(body);
            for (int k = toks.Count - 1; k >= 0; k--)
            {
                var t = toks[k];
                if (t.Kind != TokKind.Ident || !IsCellRef(t.Text)) continue;
                if (k + 1 < toks.Count && toks[k + 1].Kind == TokKind.LParen) continue;
                var shifted = ShiftRef(t.Text, dCol, dRow);
                sb.Remove(t.Pos, t.Text.Length).Insert(t.Pos, shifted);
            }
            return (hasEq ? "=" : "") + sb;
        }

        public static string ShiftRef(string reference, int dCol, int dRow)
        {
            var m = Regex.Match(reference, @"^(\$?)([A-Za-z]{1,2})(\$?)(\d{1,4})$");
            if (!m.Success) return reference;
            int col = 0;
            foreach (char ch in m.Groups[2].Value.ToUpperInvariant()) col = col * 26 + (ch - 'A' + 1);
            col -= 1;
            int row = int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture);
            if (m.Groups[1].Value != "$") col += dCol;
            if (m.Groups[3].Value != "$") row += dRow;
            if (col < 0 || row < 0) throw new ToolException("Fill would move reference " + reference + " off the sheet.");
            var letters = CellAddr.Format(col, 0);
            letters = letters.Substring(0, letters.Length - 1);
            return m.Groups[1].Value + letters + m.Groups[3].Value + row.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>Checks one expression in isolation (syntax only).</summary>
        public static List<string> CheckSyntax(string expr)
        {
            var errs = new List<string>();
            var body = Body(expr);
            if (body.Length == 0) return errs;
            var toks = Tokenize(body, errs);
            int depth = 0;
            foreach (var t in toks)
            {
                if (t.Kind == TokKind.LParen) depth++;
                else if (t.Kind == TokKind.RParen)
                {
                    depth--;
                    if (depth < 0) { errs.Add("Unmatched ')' at position " + t.Pos); depth = 0; }
                }
            }
            if (depth > 0) errs.Add("Missing " + depth + " closing parenthesis");
            for (int k = 0; k + 1 < toks.Count; k++)
            {
                if (toks[k].Kind == TokKind.Comma && toks[k + 1].Kind == TokKind.RParen)
                    errs.Add("Trailing comma before ')' at position " + toks[k].Pos);
                if (toks[k].Kind == TokKind.LParen && toks[k + 1].Kind == TokKind.Comma)
                    errs.Add("Missing first argument at position " + toks[k + 1].Pos);
            }
            foreach (var t in toks)
            {
                if (t.Kind != TokKind.Ident || !IsCellRef(t.Text)) continue;
                int c, r;
                CellAddr.TryParse(t.Text, out c, out r);
                if (c >= CellAddr.MaxCols || r >= CellAddr.MaxRows)
                    errs.Add("Reference " + t.Text + " is outside the spreadsheet (A0:Z399)");
            }
            return errs;
        }

        /// <summary>A function signature as printed in the In-Sight help, e.g. "PlotCircle(Image, X, Y, Radius, Name, Color, Show)"
        /// or "GetJobTimeOutElapsed(Cell1[,Cell2,...])". Max = -1 means any number of arguments.</summary>
        public sealed class Signature
        {
            public string Text;
            public int Required;
            public int Max;
            /// <summary>How grouped parameters were counted (e.g. "Fixture = X, Y, Theta"), or null.</summary>
            public string Note;
        }

        // an example call such as Sum(C3:C6) or Blobs(default = 100), not a syntax line
        private static readonly Regex ExampleArgsRx = new Regex(@"\$?[A-Za-z]{1,2}\$?\d+\s*:\s*\$?[A-Za-z]{1,2}\$?\d+|=");
        // arithmetic in an argument, as in GetScore(Circles3D, N-1)
        private static readonly Regex ArithmeticArgRx = new Regex(@"[A-Za-z0-9)]\s*[-+*/]\s*[0-9]");
        // "[Edge Index] or [Edge Pair Index]" is one argument
        private static readonly Regex OrBracketsRx = new Regex(@"\]\s*or\s*\[");
        // glossary pop-ups the help prints inline, e.g. "Fixture A fixture is a coordinate location ... fixture."
        private static readonly Regex GlossaryRx = new Regex(@"(?<=[A-Za-z])\s+(?:An?|The)\s+[a-z][^,\[\]]*");

        /// <summary>True when a parameter list is an example call or prose rather than a syntax line: a range
        /// (Sum(C3:C6)), an assignment, arithmetic (GetScore(Circles3D, N-1)), a lower-case word first (Mean(average),
        /// Blob(s)) or a phrase (Script(such as those in the default example script, ...)). A lower-case parameter
        /// after others stays, as in the 3D help's GetFixture(FindPatMax3D, [Index], [relative]).</summary>
        public static bool LooksLikeExample(string paramList)
        {
            if (paramList == null || ExampleArgsRx.IsMatch(paramList) || ArithmeticArgRx.IsMatch(paramList)) return true;
            bool first = true;
            foreach (var raw in paramList.Split(',', '[', ']'))
            {
                var p = raw.Replace("...", " ").Replace("…", " ").Trim();
                if (p.Length == 0) continue;
                int words = p.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Length;
                if ((first && char.IsLower(p[0])) || (words > 1 && char.IsLower(p[0])) || words > 6) return true;
                first = false;
            }
            return false;
        }

        /// <summary>Parses a documented parameter list: bracketed parameters are optional, "..." means repeatable.
        /// In a vision tool's syntax a Fixture is three arguments (X, Y, Theta), its Region five or six
        /// (X, Y, Width, Height, Angle[, Curve]) and External Region is left out by older jobs.</summary>
        public static Signature ParseSignature(string name, string paramList)
        {
            if (paramList == null) return null;
            // the help writes the ellipsis as "..." or as one character, "…" (LineFromNPoints(Image, Point X 0, ...,
            // [Point X 3, Point Y 3, …, Show])): either way the group before it repeats, so there is no maximum
            paramList = paramList.Replace("…", "...");
            paramList = GlossaryRx.Replace(OrBracketsRx.Replace(paramList, " or "), "");
            if (LooksLikeExample(paramList)) return null;
            var parts = new List<KeyValuePair<string, bool>>(); // (text, optional)
            int depth = 0;
            var cur = new StringBuilder();
            bool curOptional = false;
            Action flush = () =>
            {
                var t = cur.ToString().Trim();
                if (t.Length > 0) parts.Add(new KeyValuePair<string, bool>(t, curOptional));
                cur.Clear();
                curOptional = depth > 0;
            };
            foreach (var ch in paramList)
            {
                if (ch == '[') { flush(); depth++; curOptional = true; continue; }
                if (ch == ']') { flush(); depth = Math.Max(0, depth - 1); curOptional = depth > 0; continue; }
                if (ch == ',') { flush(); continue; }
                cur.Append(ch);
            }
            flush();
            if (parts.Count == 0) return null;
            bool variadic = parts.Any(p => p.Key.Contains("..."));
            var real = parts.Where(p => !p.Key.Replace(".", "").Trim().Equals("")).ToList();
            bool fixtured = real.Any(p => Regex.IsMatch(p.Key, "^Fixture$", RegexOptions.IgnoreCase));
            // a 3D structure after the first parameter (Fixture3D, Region3D, Point3D ...) stands for several arguments
            bool struct3D = real.Skip(1).Any(p => Regex.IsMatch(p.Key, @"^[A-Za-z]+3D$"));
            if (struct3D) variadic = true;
            int required = 0, max = 0;
            var notes = new List<string>();
            if (struct3D) notes.Add("3D structures such as Fixture3D or Region3D take several arguments");
            foreach (var p in real)
            {
                int lo = 1, hi = 1;
                string note = null;
                if (Regex.IsMatch(p.Key, "^Fixture$", RegexOptions.IgnoreCase)) { lo = hi = 3; note = "Fixture = X, Y, Theta"; }
                else if (Regex.IsMatch(p.Key, "^External Region", RegexOptions.IgnoreCase)) { lo = 0; note = "External Region optional"; }
                else if (fixtured && Regex.IsMatch(p.Key, @"^(\w+ )?Region$", RegexOptions.IgnoreCase)) { lo = 5; hi = 6; note = "Region = X, Y, Width, Height, Angle[, Curve]"; }
                else if (fixtured && Regex.IsMatch(p.Key, "^Point$", RegexOptions.IgnoreCase)) { lo = hi = 2; note = "Point = X, Y"; }
                if (p.Value || p.Key.Contains("...")) lo = 0;
                required += lo;
                max += hi;
                if (note != null && !notes.Contains(note)) notes.Add(note);
            }
            return new Signature
            {
                Text = name + "(" + paramList.Trim() + ")",
                Required = required,
                Max = variadic ? -1 : max,
                Note = notes.Count > 0 ? string.Join("; ", notes.ToArray()) : null
            };
        }

        /// <summary>
        /// Curated argument counts, used before the help's syntax line so the check is the same on every PC (with
        /// or without the help and the user's jobs). Pairs of min, max (several pairs = several forms; max -1 = any
        /// number). Vision tools: counted from the 26.2 help Inputs tables (Fixture = X, Y, Theta; Region = X, Y,
        /// Width, Height, Angle[, Curve]); the lower count leaves out an optional External Region, as older jobs do
        /// (e.g. Filter with 19 arguments), or the Image the help leaves out of the Trans* tools. The rest: the
        /// forms the user's jobs (101 jobs, firmware 24.2-26.2) and Vision Suite's function list use where the help's
        /// syntax line is short, long or prose. LineFromNPoints and CircleFromNPoints take any number of point pairs
        /// (their syntax line lists three points with Point X 1 twice; the text says "two or more" points for a line).
        /// More arguments than the largest form is an error (a warning for getters, which differ per result type);
        /// fewer, or a count between two forms, a warning.
        /// </summary>
        private static readonly Dictionary<string, int[]> Arity = new Dictionary<string, int[]>(StringComparer.OrdinalIgnoreCase)
        {
            // vision tools
            { "DetectBlobs", new[] { 20, 20 } },
            { "EdgeAIAnomalyDetect", new[] { 11, 12 } },
            { "EdgeAIClassify", new[] { 13, 13 } },
            { "EdgeAISegment", new[] { 12, 12 } },
            { "EditCompositeRegion", new[] { 11, 11 } },
            { "EditMaskedRegion", new[] { 13, 13 } },
            { "EditRegion", new[] { 10, 10 } },
            { "ExtractColorHistogram", new[] { 12, 12 } },
            { "ExtractHistogram", new[] { 12, 12 } },
            { "Filter", new[] { 19, 20 } },
            { "FindCircle", new[] { 14, 14 } },
            { "FindCurve", new[] { 17, 17 } },
            { "FindLine", new[] { 17, 17 } },
            { "FindMultiLine", new[] { 18, 18 } },
            { "FindPatMaxRedLine", new[] { 26, 27 } },
            { "FindSegment", new[] { 17, 17 } },
            { "InspectEdge", new[] { 19, 20 } },
            { "InspectEdgeForDefect", new[] { 34, 34 } },
            { "InspectEdgePosition", new[] { 14, 14 } },
            { "SortBlobs", new[] { 7, 7 } },
            { "TrainPatMaxRedLine", new[] { 21, 22 } },
            { "TransFixtureToPixel", new[] { 7, 7 } },
            { "TransFixtureToWorld", new[] { 5, 6 } },
            { "TransPixelToFixture", new[] { 6, 7 } },
            // the same tools before firmware 26.1 (legacy jobs)
            { "ViDiELAnomalyDetect", new[] { 11, 12 } },
            { "ViDiELClassify", new[] { 13, 13 } },
            { "ViDiELRead", new[] { 13, 13 } },
            { "ViDiELSegment", new[] { 12, 12 } },
            // registers and getters whose help line is shorter than what Vision Suite takes
            { "ClockedMax", new[] { 4, 4 } },
            { "ClockedMin", new[] { 4, 4 } },
            { "ClockedSum", new[] { 4, 4 } },
            { "GetPixelValue", new[] { 6, 6 } },
            { "Maximum", new[] { 4, 4 } },
            { "Minimum", new[] { 4, 4 } },
            { "StoreData", new[] { 4, 4 } },
            // graphics, controls and logic
            { "Button", new[] { 1, 2 } },
            { "CircleFromNPoints", new[] { 7, -1 } },
            { "ErrFree", new[] { 1, -1 } },
            { "GetClock", new[] { 2, 3 } },
            { "HistMean", new[] { 3, 4 } },
            { "LineFromNPoints", new[] { 5, -1 } },
            { "Mean", new[] { 1, -1 } },
            { "Mod", new[] { 2, 2 } },
            { "PlotLine", new[] { 10, 10 } },
            { "PlotString", new[] { 8, 8 } },
            { "Script", new[] { 1, -1 } },
            { "Status", new[] { 7, 7 } },
            { "Sum", new[] { 1, -1 } },
            // getters (one name serves several result types)
            { "GetAngle", new[] { 1, 2 } },
            { "GetAnomalyScore", new[] { 1, 2 } },
            { "GetChar", new[] { 1, 3 } },
            { "GetEdgeX", new[] { 1, 4 } },
            { "GetEdgeY", new[] { 1, 4 } },
            { "GetOutputMask", new[] { 1, 2 } },
            { "GetScore", new[] { 1, 3 } },
            { "GetString", new[] { 1, 2 } },
            { "GetX", new[] { 1, 3 } },
            { "GetY", new[] { 1, 3 } },
            // communications and files
            { "ImportData", new[] { 5, 5, 7, 7 } },
            { "ReadDiscrete", new[] { 3, 3 } },
            { "ReadSerial", new[] { 1, 1 } },
            { "ReadUserDataBuffer", new[] { 5, 5 } },
            { "TCPClient", new[] { 6, 6 } },
            { "TCPServer", new[] { 4, 4 } },
            { "WriteData", new[] { 10, 10, 15, 15 } },
            { "WriteDevice", new[] { 3, -1 } },
            { "WriteDiscrete", new[] { 4, 6 } },
            { "WriteImage", new[] { 12, 12, 18, 18 } },
            { "WriteResultsBuffer", new[] { 6, 6 } },
            { "WriteSerial", new[] { 3, 3 } }
        };
        private const string ToolArityNote = "help Inputs table: Fixture = X, Y, Theta; Region = X, Y, Width, Height, Angle[, Curve]";
        // what the arguments are where the note above does not fit
        /// <summary>
        /// Functions Vision Suite 26.2 was seen to refuse with another number of arguments ("WebException: NotFound" on the
        /// paste, 2026-11-10): the count is an error, whatever older jobs hold. DetectBlobs and ExtractHistogram need their
        /// External Region, the registers their Preset, GetPixelValue its fixture and point written out.
        /// </summary>
        private static readonly HashSet<string> RefusedOtherwise = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "ClockedMax", "ClockedMin", "ClockedSum", "DetectBlobs", "ExtractHistogram", "GetPixelValue", "Maximum", "Minimum", "SortBlobs", "StoreData"
        };

        private static readonly Dictionary<string, string> ArityNotes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "DetectBlobs", "Image, Fixture X, Y, Theta, Region X, Y, Width, Height, Angle, Curve, External Region (0 for none), Number to Sort, Threshold, Fill Holes, Boundary Blobs, Color: Blob, Color: Background, Area Min, Area Max, Show" },
            { "ExtractHistogram", "Image, Fixture X, Y, Theta, Region X, Y, Width, Height, Angle, Curve, External Region (0 for none), Show" },
            { "GetPixelValue", "Image, Fixture X, Y, Theta, Point X, Point Y - numbers or cells, not a Point cell" },
            { "ClockedMax", "Event, Value, Reset, Preset - the Preset is not optional" },
            { "ClockedMin", "Event, Value, Reset, Preset - the Preset is not optional" },
            { "ClockedSum", "Event, Value, Reset, Preset - the Preset is not optional" },
            { "Maximum", "Event, Value, Reset, Preset - the Preset is not optional" },
            { "Minimum", "Event, Value, Reset, Preset - the Preset is not optional" },
            { "StoreData", "Event, Data, Number of Steps, Reset" },
            { "EdgeAIClassify", "Image, Fixture X, Y, Theta, Region X, Y, Width, Height, Angle, Collect Samples (a CheckBox cell, unticked), Unclassified Detection, Confidence Threshold, Show" },
            { "ViDiELClassify", "the pre-26.1 name of EdgeAIClassify, same arguments; jobs for firmware 26.2 use EdgeAIClassify" },
            { "ViDiELSegment", "the pre-26.1 name of EdgeAISegment, same arguments" },
            { "ViDiELAnomalyDetect", "the pre-26.1 name of EdgeAIAnomalyDetect, same arguments" },
            { "ViDiELRead", "the pre-26.1 name of EdgeAIRead; copy EdgeAIRead from a job saved by the target firmware" },
            { "EditCompositeRegion", "Image, Fixture X, Y, Theta, Add Subregions, Remove Subregions, Edit Subregions, Move Entire Composite, Rotate, Name, Show" },
            { "EditMaskedRegion", "Image, Fixture X, Y, Theta, Add Masks, Remove Masks, Edit Masks, Move, Size, Rotate, Bend, Name, Show - the syntax line leaves Theta out" },
            { "EditRegion", "Image, Fixture X, Y, Theta, Move, Size, Rotate, Bend, Name, Show" },
            { "SortBlobs", "Blobs, Number to Sort, Sort By, Fixture X, Y, Theta, Show" },
            { "TransFixtureToPixel", "Image, Fixture X, Y, Theta, Point X, Y, Show - the syntax line leaves Image out" },
            { "TransFixtureToWorld", "Image, Calib, Fixture X, Y, Theta, Show - the syntax line leaves Image out" },
            { "TransPixelToFixture", "Image, Fixture X, Y, Theta, Point X, Y, Show - the syntax line leaves Image out" },
            { "Button", "Name[, Event]" },
            { "CircleFromNPoints", "Image, Point X 0, Point Y 0, Point X 1, Point Y 1, Point X 2, Point Y 2[, more Point X, Point Y pairs ...][, Show] - three or more points; the help's syntax line lists Point X 1 twice" },
            { "ErrFree", "Cell or range[, more cells]" },
            { "GetClock", "Time, Format[, Local/GMT: 0 = local time, the default]" },
            { "HistMean", "Hist, First Bin, Last Bin[, Channel 0-5 on an ExtractColorHistogram]" },
            { "LineFromNPoints", "Image, Point X 0, Point Y 0, Point X 1, Point Y 1[, more Point X, Point Y pairs ...][, Show] - two or more points; the help's syntax line lists Point X 1 twice. One #ERR point makes the whole fit #ERR (26.2)" },
            { "Mean", "Value1[, Value2, ...]" },
            { "Mod", "Value1, Value2" },
            { "PlotLine", "Image, X0, Y0, X1, Y1, Name, Color, Show, Start Adornment, End Adornment" },
            { "PlotString", "Image, String, X, Y, Color, Font Size, Font, Show" },
            { "Script", "Script[, inputs ...]" },
            { "Status", "Value, Label Positive, Label Zero, Label Negative, Color Positive, Color Zero, Color Negative" },
            { "Sum", "Value1[, Value2, ...]" },
            { "GetAngle", "Result[, Index]" },
            { "GetAnomalyScore", "EdgeAIAnomalyDetect[, Index]" },
            { "GetChar", "Result[, Index1[, Index2]]" },
            { "GetEdgeX", "Result[, Caliper Index[, Edge Pair Index, Edge Index]]" },
            { "GetEdgeY", "Result[, Caliper Index[, Edge Pair Index, Edge Index]]" },
            { "GetOutputMask", "Tool[, Class Name] - one argument on EdgeAIAnomalyDetect" },
            { "GetScore", "Result[, Index[, Index]]" },
            { "GetString", "Result[, Index]" },
            { "GetX", "Result[, Index[, Point]]" },
            { "GetY", "Result[, Index[, Point]]" },
            { "ImportData", "Event, Storage, Host Name, User Name, Password, File Path, File Name (help table), or the 5-argument form of its syntax line without Storage and File Path" },
            { "ReadDiscrete", "Event, Start Bit, Number of Bits" },
            { "ReadSerial", "Event" },
            { "ReadUserDataBuffer", "Event, FormatInputBuffer, Protocol, Validate Connection, Byte/Word Order" },
            { "TCPClient", "Host Name, Port, Packet, Timeout, Terminator, Max Packet Size" },
            { "TCPServer", "Port, Packet, Terminator, Max Packet Size" },
            { "WriteData", "10 = Data, Event, Storage, Server, User, Password, File Path, File Name, Data Format, Append (the form Vision Suite stores); 15 = the help's syntax line, which puts Block Execution and Timeout before File Path - never mix the two orders" },
            { "WriteDevice", "Event, Device, Data1[, Data2, ...]" },
            { "WriteDiscrete", "Event, Start Bit, Number of Bits, Value[, Override Output Delay, Output Delay] - the syntax line leaves Value out" },
            { "WriteImage", "12 = Image, Event, Storage, Server, User, Password, File Path, File Name, Format, Max Append, Reset, Overlay Graphics (the form Vision Suite stores); 18 = the help's syntax line, which puts Block Execution and Timeout before File Path - never mix the two orders" },
            { "WriteResultsBuffer", "Event, Inspection ID, Buffer, Result Code, Protocol, Byte/Word Order" },
            { "WriteSerial", "Event, Message, Send Raw Bytes" }
        };

        /// <summary>The curated forms of a function (min, max pairs; max -1 = any number), or null.</summary>
        public static int[] CuratedArity(string name)
        {
            int[] f;
            return name != null && Arity.TryGetValue(name, out f) ? f : null;
        }

        /// <summary>The curated signature of a function (see Arity), or null: what HelpIndex.SignatureOf gives first.</summary>
        public static Signature CuratedSignature(string name)
        {
            var f = CuratedArity(name);
            if (f == null) return null;
            string note;
            if (!ArityNotes.TryGetValue(name, out note)) note = ToolArityNote;
            int max = 0;
            for (int i = 1; i < f.Length; i += 2) max = f[i] < 0 || max < 0 ? -1 : Math.Max(max, f[i]);
            return new Signature { Text = name + "(" + note + ")", Required = f[0], Max = max, Note = "curated: " + FormsText(f) + " argument(s)" };
        }

        private static bool FitsForms(int[] f, int n)
        {
            for (int i = 0; i + 1 < f.Length; i += 2) if (n >= f[i] && (f[i + 1] < 0 || n <= f[i + 1])) return true;
            return false;
        }

        /// <summary>"12 or 18", "19-20", "3 or more".</summary>
        private static string FormsText(int[] f)
        {
            var parts = new List<string>();
            for (int i = 0; i + 1 < f.Length; i += 2)
                parts.Add(f[i + 1] < 0 ? f[i] + " or more" : f[i + 1] == f[i] ? f[i].ToString(CultureInfo.InvariantCulture) : f[i] + "-" + f[i + 1]);
            return string.Join(" or ", parts.ToArray());
        }

        /// <summary>Edge AI names before firmware 26.1 and their 26.x names. New jobs target 26.2.</summary>
        public static readonly Dictionary<string, string> LegacyNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "ViDiELClassify", "EdgeAIClassify" }, { "ViDiELSegment", "EdgeAISegment" }, { "ViDiELRead", "EdgeAIRead" },
            { "ViDiELAnomalyDetect", "EdgeAIAnomalyDetect" }, { "ViDiELClassify3D", "EdgeAIClassify3D" }, { "ViDiELSegment3D", "EdgeAISegment3D" }
        };

        /// <summary>Warnings for cells a build wrote that call a pre-26.1 Edge AI name (new jobs target firmware 26.2).</summary>
        public static List<Issue> LegacyIssues(Sheet sheet, IEnumerable<string> touched)
        {
            var issues = new List<Issue>();
            var set = new HashSet<string>(touched ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            foreach (var c in sheet.Cells.Where(x => set.Contains(x.Address) && x.Expression.IndexOf("ViDiEL", StringComparison.OrdinalIgnoreCase) >= 0))
                foreach (var n in FunctionNames(c.Expression))
                {
                    string now;
                    if (LegacyNames.TryGetValue(n, out now))
                        issues.Add(new Issue { Severity = "warning", Cell = c.Address, Message = n + " is the name before firmware 26.1; jobs for firmware 26.2 use " + now });
                }
            return issues;
        }
        /// <summary>The operators In-Sight's spreadsheet knows (function catalog, Mathematics - operators). Everything else
        /// is a function there: Mod, Power, BitAnd/BitOr/BitXor, Concatenate, If.</summary>
        public static readonly HashSet<string> Operators = new HashSet<string> { "+", "-", "*", "/", "=", "==", "<>", "!=", ">", "<", ">=", "<=", "!", "&&", "||" };

        static readonly Dictionary<string, string> OperatorFunctions = new Dictionary<string, string>
        {
            { "%", "Mod(A, B)" }, { "^", "Power(Base, Exp) (or BitXor(A, B) for bits)" }, { "&", "BitAnd(A, B) for bits, Concatenate(A, B) for text" },
            { "|", "BitOr(A, B)" }, { "~", "BitXor(V, -1)" }, { "<<", "V * Power(2, N)" }, { ">>", "Int(V / Power(2, N))" }, { "?", "If(Condition, A, B)" }
        };

        /// <summary>The operators of a tokenized expression one by one: the tokenizer joins two operator characters
        /// (">-" in "x>-1"), which are two operators unless they are one of In-Sight's two-character operators.</summary>
        public static List<Token> SplitOperators(List<Token> toks)
        {
            var res = new List<Token>();
            foreach (var t in toks)
            {
                if (t.Kind == TokKind.Op && t.Text.Length == 2 && !Operators.Contains(t.Text) && t.Text != "<<" && t.Text != ">>")
                {
                    res.Add(new Token { Kind = TokKind.Op, Text = t.Text.Substring(0, 1), Pos = t.Pos });
                    res.Add(new Token { Kind = TokKind.Op, Text = t.Text.Substring(1), Pos = t.Pos + 1 });
                }
                else res.Add(t);
            }
            return res;
        }

        /// <summary>Why an operator is not In-Sight's, with the function to use instead; null when it is one.</summary>
        public static string OperatorProblem(string op)
        {
            if (Operators.Contains(op)) return null;
            string fn;
            return "'" + op + "' is not an In-Sight operator (only + - * /, = == <> != > < >= <=, ! && ||)" +
                   (OperatorFunctions.TryGetValue(op, out fn) ? ": use " + fn : "");
        }

        /// <summary>Errors for cells a build wrote that use an operator In-Sight does not have: Vision Suite would not take
        /// the formula as written. The job's own cells are left alone (Vision Suite saved them).</summary>
        public static List<Issue> OperatorIssues(Sheet sheet, IEnumerable<string> touched)
        {
            var issues = new List<Issue>();
            var set = new HashSet<string>(touched ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            foreach (var c in sheet.Cells.Where(x => set.Contains(x.Address)))
            {
                var body = Body(c.Expression);
                if (body.Length == 0) continue;
                foreach (var op in SplitOperators(Tokenize(body, null)).Where(t => t.Kind == TokKind.Op).Select(t => t.Text).Distinct())
                {
                    var p = OperatorProblem(op);
                    if (p != null) issues.Add(new Issue { Severity = "error", Cell = c.Address, Message = p });
                }
            }
            return issues;
        }

        // vision-tool syntax lines in the help can leave an argument out that their Inputs table lists (Image, Theta),
        // so going over their maximum is a warning; over the curated counts (Arity) it is an error
        private static readonly Regex VisionSyntaxRx = new Regex("Fixture|Region|Structure|Pattern|Model|Calib", RegexOptions.IgnoreCase);
        // a whole argument that is a range such as C11:F42, which can stand for several values
        private static readonly Regex RangeArgRx = new Regex(@"^\$?[A-Za-z]{1,2}\$?\d+\s*:\s*\$?[A-Za-z]{1,2}\$?\d+$");

        /// <summary>
        /// In-Sight cell-name rules (Spreadsheet help, "Cell Name"): letters A-Z/a-z, digits and "_" only, must not
        /// start with a digit, 1-127 characters, must not look like a cell address (B2, AB22222), unique per sheet
        /// regardless of case. Names that break them make Vision Suite reject the paste.
        /// </summary>
        public static string CheckCellName(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (name.Length > 127) return "Cell name '" + name + "' is longer than 127 characters";
            if (!Regex.IsMatch(name, "^[A-Za-z_][A-Za-z0-9_]*$"))
                return "Cell name '" + name + "' is not allowed: use only letters, digits and _ (no dots, spaces or symbols), not starting with a digit — e.g. '" +
                       Regex.Replace(Regex.Replace(name, "[^A-Za-z0-9_]", "_"), "^([0-9])", "_$1") + "'";
            if (Regex.IsMatch(name, "^[A-Za-z]{1,3}[0-9]+$")) return "Cell name '" + name + "' looks like a cell address";
            return null;
        }

        private static readonly Regex TimerCallRx = new Regex(@"\bGetJobTimeOut(Elapsed|Remaining)\s*\(([^()]*)\)", RegexOptions.IgnoreCase);
        private static readonly Regex CountErrorRx = new Regex(@"\bCountError\s*\(([^()]*)\)", RegexOptions.IgnoreCase);
        private static readonly Regex RangeRx = new Regex(@"\$?([A-Za-z]{1,2})\$?\d+\s*:\s*\$?([A-Za-z]{1,2})\$?\d+");

        /// <summary>
        /// Forms Vision Suite 26.2 refuses when cells are pasted ("Unable to complete the requested action:
        /// WebException: NotFound"), found by testing even where the help suggests otherwise:
        /// GetJobTimeOutElapsed/GetJobTimeOutRemaining take single cells only (no A1:B9 ranges), and CountError
        /// rejected a multi-column range over empty cells (saved jobs use it over filled ones; isFilled tells, when
        /// given), and a formula can be too long (FormulaLengthRefused). (severity, message) pairs.
        /// </summary>
        public static List<KeyValuePair<string, string>> PasteCompatibility(string expr, Func<string, bool> isFilled = null)
        {
            var list = new List<KeyValuePair<string, string>>();
            var body = Body(expr);
            if (body.Length == 0) return list;
            if (body.Length >= FormulaLengthRefused)
                list.Add(new KeyValuePair<string, string>("error", "The formula is " + body.Length + " characters long: Vision Suite 26.2 refused a formula of " + FormulaLengthRefused +
                         " characters ('WebException: NotFound') while shorter forms of it pasted. Keep it under " + FormulaLengthWarn + " characters: compute parts in helper cells (e.g. one column per term) and combine those cells"));
            else if (body.Length > FormulaLengthWarn)
                list.Add(new KeyValuePair<string, string>("warning", "The formula is " + body.Length + " characters long: Vision Suite refuses long formulas (" + FormulaLengthRefused +
                         " characters was refused; the limit is not documented). Keep it under " + FormulaLengthWarn + " characters: compute parts in helper cells and combine those cells"));
            if (Regex.IsMatch(body, @"\b(GetJobTimeOut(Elapsed|Remaining)|SetJobTimeOut|GetJobTimedOut)\s*\(", RegexOptions.IgnoreCase) &&
                !Regex.IsMatch(body.Trim(), @"^(GetJobTimeOut(Elapsed|Remaining)|SetJobTimeOut|GetJobTimedOut)\s*\([^()]*\)$", RegexOptions.IgnoreCase))
                list.Add(new KeyValuePair<string, string>("error", "Job-timer functions must be the whole formula of their cell (Vision Suite rejects e.g. GetJobTimeOutElapsed(A1)-B2): put the timer in its own cell and do the arithmetic in another"));
            foreach (Match m in TimerCallRx.Matches(body))
                if (RangeRx.IsMatch(m.Groups[2].Value))
                    list.Add(new KeyValuePair<string, string>("error", "GetJobTimeOut" + m.Groups[1].Value + "() does not accept ranges (Vision Suite rejects the paste): list single cells, e.g. point it at one cell that depends on the whole stage such as Sum(ErrFree(O22:O201))"));
            foreach (Match m in CountErrorRx.Matches(body))
                foreach (Match r in RangeRx.Matches(m.Groups[1].Value))
                    if (!string.Equals(r.Groups[1].Value, r.Groups[2].Value, StringComparison.OrdinalIgnoreCase) && !AllFilled(r.Value, isFilled))
                        list.Add(new KeyValuePair<string, string>("warning", "CountError() with a multi-column range (" + r.Value + ") over empty cells was rejected by Vision Suite in testing (ranges of filled cells work in saved jobs); use single-column ranges or single cells"));
            // ErrFree(Cell or Cell Range): a nested call such as ErrFree(GetScore(A1,0)) is refused at paste time
            if (body.IndexOf("ErrFree", StringComparison.OrdinalIgnoreCase) >= 0)
                foreach (var call in CallArguments(expr))
                    if (string.Equals(call.Key, "ErrFree", StringComparison.OrdinalIgnoreCase) && (call.Value.Count != 1 || !ErrFreeArgRx.IsMatch(call.Value[0].Trim())))
                        list.Add(new KeyValuePair<string, string>("error", "ErrFree() takes one cell or cell range (help: ErrFree(Cell or Cell Range)); Vision Suite rejects the paste for ErrFree(" +
                                 string.Join(",", call.Value.ToArray()) + "): put the expression in its own cell and use ErrFree(<that cell>)"));
            // Get...() functions read a structure (a tool's result, Now's time) from the cell their first argument names:
            // GetClock(Now($A$0),...) was refused at paste time, and none of the user's 11,350 Get calls nests one
            if (body.IndexOf("Get", StringComparison.OrdinalIgnoreCase) >= 0)
                foreach (var call in CallArguments(expr))
                    if (call.Key.StartsWith("Get", StringComparison.OrdinalIgnoreCase) && call.Value.Count > 0 && NestedCallRx.IsMatch(call.Value[0].Trim()))
                        list.Add(new KeyValuePair<string, string>("error", call.Key + "() reads its first argument from a cell (the structure a tool or Now() returns); Vision Suite rejects the paste for " +
                                 call.Key + "(" + call.Value[0].Trim() + ", ...): put " + call.Value[0].Trim() + " in its own cell and use " + call.Key + "(<that cell>, ...)"));
            // EdgeAISegment refuses a region wider or taller than 2448 px (EdgeAIClassify took 4096 x 3000 in the same test);
            // the full form only (Image, Fixture X/Y/Theta, Region X/Y/Width/Height/Angle, ...), where the size is written out
            if (body.IndexOf("Segment", StringComparison.OrdinalIgnoreCase) >= 0)
                foreach (var call in CallArguments(expr))
                {
                    if (!SegmentTools.Contains(call.Key) || call.Value.Count < 12) continue;
                    double w = Literal(call.Value[6]), h = Literal(call.Value[7]);
                    var said = new List<string>();
                    if (w > SegmentRegionMax) said.Add("The ROI Width cannot exceed " + SegmentRegionMax + ".");
                    if (h > SegmentRegionMax) said.Add("The ROI Height cannot exceed " + SegmentRegionMax + ".");
                    if (said.Count > 0)
                        list.Add(new KeyValuePair<string, string>("error", call.Key + " region " + call.Value[6].Trim() + " x " + call.Value[7].Trim() + " px: Vision Suite says \"" +
                                 string.Join(" ", said.ToArray()) + "\" Make the region at most " + SegmentRegionMax + " x " + SegmentRegionMax + " px around the surface to inspect."));
                }
            return list;
        }

        /// <summary>
        /// Formula length. The help gives no limit, but Vision Suite 26.2 refused a 1683-character formula on its own
        /// ('WebException: NotFound', a Checks column of ten Abs/ErrFree terms) while shorter forms of the same expression
        /// pasted. So 1683 characters is the shortest length known to fail (an error), and the real limit lies somewhere
        /// below it: a formula over 1000 characters gets a warning.
        /// </summary>
        public const int FormulaLengthWarn = 1000, FormulaLengthRefused = 1683;

        /// <summary>For a refused cell: " Its formula is N characters long, the likely cause ..." when it is over
        /// FormulaLengthWarn characters, else "".</summary>
        public static string LengthHint(string expr)
        {
            var n = Body(expr).Length;
            return n <= FormulaLengthWarn ? "" : " Its formula is " + n + " characters long, the likely cause: Vision Suite refuses long formulas (" + FormulaLengthRefused +
                   " characters was refused). Keep each formula under " + FormulaLengthWarn + " characters by computing parts in helper cells.";
        }

        /// <summary>The largest region width and height EdgeAISegment accepts (Vision Suite 26.2).</summary>
        public const int SegmentRegionMax = 2448;
        private static readonly HashSet<string> SegmentTools = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "EdgeAISegment", "ViDiELSegment" };

        /// <summary>A plain number written in the formula, or NaN (a cell reference, a name, an expression).</summary>
        private static double Literal(string arg)
        {
            double v;
            return double.TryParse((arg ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : double.NaN;
        }

        private static readonly Regex NestedCallRx = new Regex(@"^[A-Za-z_][A-Za-z0-9_]*\s*\(");

        /// <summary>A cell, a range, or a cell name (the forms the user's 20,000+ ErrFree calls use).</summary>
        private static readonly Regex ErrFreeArgRx = new Regex(@"^(\$?[A-Za-z]{1,2}\$?\d+(\s*:\s*\$?[A-Za-z]{1,2}\$?\d+)?|[A-Za-z_][A-Za-z0-9_.]*)$");

        private static bool AllFilled(string range, Func<string, bool> isFilled)
        {
            if (isFilled == null) return false;
            try { return CellAddr.Expand(range.Replace("$", "").Replace(" ", "")).All(isFilled); }
            catch (ArgumentException) { return false; }
        }

        /// <summary>Each function call in an expression with its top-level argument texts, e.g. ("If", ["A1>2", "1", "0"]).</summary>
        public static List<KeyValuePair<string, List<string>>> CallArguments(string expr)
        {
            var body = Body(expr);
            var toks = Tokenize(body, null);
            var list = new List<KeyValuePair<string, List<string>>>();
            for (int k = 0; k + 1 < toks.Count; k++)
            {
                if (toks[k].Kind != TokKind.Ident || toks[k + 1].Kind != TokKind.LParen) continue;
                var args = new List<string>();
                int depth = 0, start = toks[k + 1].Pos + 1;
                for (int j = k + 1; j < toks.Count; j++)
                {
                    var t = toks[j];
                    if (t.Kind == TokKind.LParen || t.Kind == TokKind.LBrace) { depth++; continue; }
                    if (t.Kind == TokKind.RParen || t.Kind == TokKind.RBrace)
                    {
                        if (--depth > 0) continue;
                        var last = body.Substring(start, t.Pos - start).Trim();
                        if (last.Length > 0 || args.Count > 0) args.Add(last);
                        break;
                    }
                    if (depth == 1 && t.Kind == TokKind.Comma) { args.Add(body.Substring(start, t.Pos - start).Trim()); start = t.Pos + 1; }
                }
                list.Add(new KeyValuePair<string, List<string>>(toks[k].Text, args));
            }
            return list;
        }

        /// <summary>
        /// Functions that return #ERR on the PC emulator for want of a partner or because builds run Offline: PLC
        /// buffers, TCP/serial/Native Mode devices, discrete I/O, (S)FTP files and Online-only triggers (26.2 names).
        /// </summary>
        public static readonly HashSet<string> CommsFunctions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "WriteResultsBuffer", "ReadUserDataBuffer", "ReadLatchedUserDataBuffer", "ClearResultsBuffer", "GetConnectionStatus",
            "TCPClient", "TCPServer", "ReadDevice", "WriteDevice", "ReadSerial", "WriteSerial", "WriteImageSerial", "ReadMessage", "WriteMessage",
            "WriteDiscrete", "ReadDiscrete", "WriteImage", "WriteData", "ReadFile", "ExportData", "ImportData", "Trigger", "Timer"
        };

        // file functions and the argument that holds their Storage (0 = the camera's own storage, or the PC for the
        // emulator, which works without a partner); ImportData's 5-argument form has the Host Name there instead
        private static readonly Dictionary<string, int> StorageArg = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            { "WriteImage", 2 }, { "WriteData", 2 }, { "ReadFile", 1 }, { "ExportData", 1 }, { "ImportData", 1 }
        };
        // #ERR messages that mean a wrong argument, not a missing partner: they always count
        private static readonly Regex ArgumentErrorRx = new Regex("input argument", RegexOptions.IgnoreCase);

        /// <summary>
        /// Cells showing #ERR that are expected on the PC: communications cells (CommsFunctions) whose error is not
        /// about their arguments, and cells whose only #ERR inputs are such cells (e.g. GetBufferData on a
        /// ReadUserDataBuffer with no PLC). Files on local storage (WriteImage / WriteData Storage 0, ReadFile,
        /// ImportData and ExportData without a server) need no partner, so their #ERR counts.
        /// </summary>
        public static HashSet<string> ExpectedErrors(Sheet sheet)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var errs = sheet.Cells.Where(c => c.IsError).ToList();
            if (errs.Count == 0) return set;
            var isErr = new HashSet<string>(errs.Select(c => c.Address), StringComparer.OrdinalIgnoreCase);
            var badInputs = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase); // other #ERR cells -> their #ERR inputs
            foreach (var c in errs)
            {
                if (!ArgumentErrorRx.IsMatch(c.ErrorMessage ?? "") && CallArguments(c.Expression).Any(k => CommsFunctions.Contains(k.Key) && !IsLocalFile(sheet, k.Key, k.Value)))
                {
                    set.Add(c.Address);
                    continue;
                }
                var inputs = CellRefs(c.Expression);
                var en = c.Enable as string;
                if (!string.IsNullOrEmpty(en) && IsCellRef(en)) inputs.Add(CellAddr.Normalize(en.Replace("$", "")));
                var bad = inputs.Where(isErr.Contains).ToList();
                if (bad.Count > 0) badInputs[c.Address] = bad;
            }
            for (bool grew = set.Count > 0; grew; )
            {
                grew = false;
                foreach (var kv in badInputs)
                    if (!set.Contains(kv.Key) && kv.Value.All(set.Contains)) { set.Add(kv.Key); grew = true; }
            }
            return set;
        }

        /// <summary>True when a file function works on local storage: Storage 0 (a literal, or a cell such as a ListBox
        /// whose value is 0), or ImportData's 5-argument form with an empty Host Name. Unknown storage is not local.</summary>
        private static bool IsLocalFile(Sheet sheet, string fn, List<string> a)
        {
            int i;
            if (!StorageArg.TryGetValue(fn, out i) || i >= a.Count) return false;
            if (Is(fn, "ImportData") && a.Count < 7)
            {
                if (a[i] == "\"\"") return true;
                var h = IsCellRef(a[i]) ? sheet.Get(a[i].Replace("$", "")) : null;
                return IsCellRef(a[i]) && (h == null || h.Expression.Length == 0 || (h.Result as string) == "");
            }
            double v;
            if (!NumArg(a, i, out v))
            {
                var c = IsCellRef(a[i]) ? sheet.Get(a[i].Replace("$", "")) : null;
                if (c == null) return false;
                var n = c.Result as JsonNumber;
                if (n != null) v = n.Value;
                else if (!double.TryParse(c.Expression, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return false;
            }
            return v == 0;
        }

        /// <summary>"2800", "3800", "3900", "6900" or "8900" for a camera model such as IS3812M or "In-Sight 6900 Controller", else null.</summary>
        public static string CameraFamily(string model)
        {
            var m = Regex.Match(model ?? "", @"(?<![0-9])(28|38|39|69|89)[0-9]{2}(?![0-9])");
            return m.Success ? m.Groups[1].Value + "00" : null;
        }

        // Discrete lines per camera family (In-Sight 26.2 help, WriteDiscrete and ReadDiscrete): highest output line
        // (outputs start at 0), and lowest/highest input line. The help gives no input range for the 8900.
        private static readonly Dictionary<string, int> OutputLines = new Dictionary<string, int>
        {
            { "2800", 6 }, { "3800", 5 }, { "3900", 5 }, { "8900", 3 }, { "6900", 15 }
        };
        private static readonly Dictionary<string, int[]> InputLines = new Dictionary<string, int[]>
        {
            { "2800", new[] { 1, 3 } }, { "3800", new[] { 1, 3 } }, { "3900", new[] { 1, 3 } }, { "6900", new[] { 2, 5 } }
        };
        // FormatOutputBuffer / FormatInputBuffer types: offset prefix (optional), type, string size
        private static readonly Regex BufferTypeRx = new Regex(@"^([0-9]+)?(b|i|u|il|ul|uq|d|f|~?s([0-9]{1,6}))$", RegexOptions.IgnoreCase);
        private const string ProtocolCodes = "1 EtherNet/IP, 2 PROFINET, 3 SLMP, 4 Modbus TCP or 100 the enabled protocol";
        private const string OrderCodes = "0 big endian, 1 little endian, 2 or 3 with 16-bit word swapping, or 100 default";

        /// <summary>
        /// Communications checks on one cell (In-Sight 26.2 help): FormatOutputBuffer/FormatInputBuffer types, value
        /// count and size against the EtherNet/IP areas (484 bytes of Inspection Results, 488 of User Data); protocol
        /// and byte order codes of WriteResultsBuffer/ReadUserDataBuffer; WriteDiscrete/ReadDiscrete bits, against the
        /// camera family's lines when the model is known; Storage, Format and the other codes of the WriteImage /
        /// WriteData forms Vision Suite stores (12 and 10 arguments). Only literal arguments are checked.
        /// </summary>
        public static List<Issue> CommsIssues(string address, string expr, string cameraModel)
        {
            var issues = new List<Issue>();
            var body = Body(expr);
            if (body.IndexOf("Buffer", StringComparison.OrdinalIgnoreCase) < 0 && body.IndexOf("Discrete", StringComparison.OrdinalIgnoreCase) < 0 &&
                body.IndexOf("Write", StringComparison.OrdinalIgnoreCase) < 0) return issues;
            Action<string, string> add = (sev, msg) => issues.Add(new Issue { Severity = sev, Cell = address, Message = msg });
            foreach (var call in CallArguments(expr))
            {
                var fn = call.Key;
                var a = call.Value;
                if (Is(fn, "WriteImage") && a.Count == 12)
                {
                    // the stored form: Image, Event, Storage, Server, User, Password, File Path, File Name, Format, Max Append, Reset, Overlay Graphics
                    CheckCode(fn, a, 2, new[] { 0, 1, 2, 3 }, "Storage", "0 local, 1 FTP, 2 SFTP or 3 TCP", add);
                    if (StrArg(a, 8) != null) add("warning", "WriteImage argument 9 is text, but in the 12-argument form it is the Format (0 BMP, 1 JPEG, 2 PNG): the order is Image, Event, Storage, Server, User, Password, File Path, File Name, Format, Max Append, Reset, Overlay Graphics");
                    else CheckCode(fn, a, 8, new[] { 0, 1, 2 }, "Format", "0 BMP, 1 JPEG or 2 PNG", add);
                    double m;
                    if (NumArg(a, 9, out m) && m < -1) add("warning", "WriteImage Max Append " + N(m) + " is below -1 (-1 = no counter in the file name)");
                    CheckCode(fn, a, 11, new[] { 0, 1, 2 }, "Overlay Graphics", "0 off, 1 SVG file or 2 drawn on the image", add);
                }
                else if (Is(fn, "WriteData") && a.Count == 10)
                {
                    // the stored form: Data, Event, Storage, Server, User, Password, File Path, File Name, Data Format, Append
                    CheckCode(fn, a, 2, new[] { 0, 1, 2, 3 }, "Storage", "0 local, 1 FTP, 2 SFTP or 3 MQTT (Vision Suite's Write Data snippet)", add);
                    if (StrArg(a, 8) != null) add("warning", "WriteData argument 9 is text, but in the 10-argument form it is the Data Format (0 TXT, 1 HTML, 2 XML, 3 CSV): the order is Data, Event, Storage, Server, User, Password, File Path, File Name, Data Format, Append");
                    else CheckCode(fn, a, 8, new[] { 0, 1, 2, 3, 4, 5 }, "Data Format", "0 TXT, 1 HTML, 2 XML, 3 CSV (4 JSON and 5 no type in Vision Suite's snippet)", add);
                    CheckCode(fn, a, 9, new[] { 0, 1 }, "Append", "0 overwrite or 1 append", add);
                }
                else if (Is(fn, "FormatOutputBuffer") && a.Count >= 2) CheckBuffer(fn, StrArg(a, 1), a.Skip(2).ToList(), 484, "the 484 bytes of EtherNet/IP Inspection Results", add);
                else if (Is(fn, "FormatInputBuffer") && a.Count >= 1) CheckBuffer(fn, StrArg(a, 0), null, 488, "the 488 bytes of EtherNet/IP User Data", add);
                else if (Is(fn, "WriteResultsBuffer")) { CheckCode(fn, a, 4, new[] { 1, 2, 3, 4, 100 }, "protocol", ProtocolCodes, add); CheckCode(fn, a, 5, new[] { 0, 1, 2, 3, 100 }, "byte/word order", OrderCodes, add); }
                else if (Is(fn, "ReadUserDataBuffer")) { CheckCode(fn, a, 2, new[] { 1, 2, 3, 4, 100 }, "protocol", ProtocolCodes, add); CheckCode(fn, a, 4, new[] { 0, 1, 2, 3, 100 }, "byte/word order", OrderCodes, add); }
                else if (Is(fn, "WriteDiscrete") || Is(fn, "ReadDiscrete")) CheckDiscrete(fn, a, CameraFamily(cameraModel), add);
            }
            return issues;
        }

        private static bool Is(string fn, string name) { return string.Equals(fn, name, StringComparison.OrdinalIgnoreCase); }

        /// <summary>True when a call to fn in the expression passes a whole range, e.g. Calibrate(C11:F42) or And(B2:B9).</summary>
        private static bool PassesRange(string expr, string fn)
        {
            return CallArguments(expr).Any(c => Is(c.Key, fn) && c.Value.Any(RangeArgRx.IsMatch));
        }

        private static bool NumArg(List<string> a, int i, out double v)
        {
            v = 0;
            return i < a.Count && double.TryParse(a[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v);
        }

        private static string StrArg(List<string> a, int i)
        {
            if (i >= a.Count) return null;
            var s = a[i];
            return s.Length >= 2 && s[0] == '"' && s[s.Length - 1] == '"' ? s.Substring(1, s.Length - 2).Replace("\"\"", "\"") : null;
        }

        private static string N(double v) { return v.ToString(CultureInfo.InvariantCulture); }

        private static void CheckBuffer(string fn, string format, List<string> values, int budget, string area, Action<string, string> add)
        {
            if (string.IsNullOrEmpty(format)) return;   // a cell reference, or not configured yet ("")
            var types = format.Split(':');
            int bytes = 0;
            bool offsets = false;
            foreach (var t in types)
            {
                var m = BufferTypeRx.Match(t.Trim());
                if (!m.Success)
                {
                    add("warning", fn + " format type '" + t.Trim() + "' is not one of b, i, u, il, ul, uq, d, f, sN or ~sN (N = bytes)");
                    return;
                }
                if (m.Groups[1].Success) offsets = true;
                var ty = m.Groups[2].Value.ToLowerInvariant();
                bytes += m.Groups[3].Success ? int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture)
                       : ty == "il" || ty == "ul" ? 2 : ty == "d" || ty == "f" ? 4 : ty == "uq" ? 8 : 1;
            }
            if (format.Length > 256)
                add("warning", fn + " format is " + format.Length + " characters; the function takes at most 256 (split it over two buffers with the offset form, e.g. \"0il:2il\")");
            if (values != null)
            {
                int n = values.Sum(v => ValueCount(v));
                if (n != types.Length)
                    add("warning", fn + " format lists " + types.Length + " type(s) for " + n + " value(s): give one type per value, in order");
            }
            if (!offsets && bytes > budget)
                add("warning", fn + " format is " + bytes + " bytes, more than " + area + " (other protocols have other sizes): split the data or check the PLC side");
        }

        /// <summary>Values one argument passes: a range such as B5:B8 is one per cell.</summary>
        private static int ValueCount(string arg)
        {
            if (!Regex.IsMatch(arg, @"^\$?[A-Za-z]{1,2}\$?[0-9]{1,3}\s*:\s*\$?[A-Za-z]{1,2}\$?[0-9]{1,3}$")) return 1;
            try { return CellAddr.Expand(arg.Replace("$", "").Replace(" ", "")).Count; }
            catch (ArgumentException) { return 1; }
        }

        private static void CheckCode(string fn, List<string> a, int i, int[] allowed, string what, string codes, Action<string, string> add)
        {
            double v;
            if (NumArg(a, i, out v) && (v != Math.Floor(v) || !allowed.Contains((int)v)))
                add("warning", fn + " " + what + " " + N(v) + " is not one of " + codes);
        }

        private static void CheckDiscrete(string fn, List<string> a, string family, Action<string, string> add)
        {
            bool write = Is(fn, "WriteDiscrete");
            double s, n, v;
            bool hasS = NumArg(a, 1, out s), hasN = NumArg(a, 2, out n);
            if (hasS && s < 0) { add("error", fn + " start bit " + N(s) + " is negative"); return; }
            if (hasN && n < 1) { add("error", fn + " number of bits is " + N(n) + "; it must be at least 1"); return; }
            if (write && hasS && hasN && s + n > 16) { add("error", fn + " writes bits " + N(s) + "-" + N(s + n - 1) + ", beyond line 15 (no In-Sight camera has more than 16 outputs)"); return; }
            if (write && hasN && n <= 30 && NumArg(a, 3, out v) && (v < 0 || v > Math.Pow(2, n) - 1))
                add("warning", fn + " value " + N(v) + " does not fit in " + N(n) + " bit(s) (0-" + N(Math.Pow(2, n) - 1) + ")");
            if (family == null || !hasS) return;
            var cam = " for an In-Sight " + family;
            const string check = "; check the camera's I/O lines";
            if (write)
            {
                int hi;
                if (!OutputLines.TryGetValue(family, out hi)) return;
                if (s > hi) add("warning", fn + " start bit " + N(s) + " is beyond output lines 0-" + hi + ", which the In-Sight help gives" + cam + check);
                else if (hasN && s + n - 1 > hi) add("warning", fn + " writes bits " + N(s) + "-" + N(s + n - 1) + ", but the In-Sight help gives output lines 0-" + hi + cam + " (fewer when lines are set as inputs)" + check);
            }
            else
            {
                int[] r;
                if (!InputLines.TryGetValue(family, out r)) return;
                if (s < r[0] || s > r[1]) add("warning", fn + " start bit " + N(s) + " is outside input lines " + r[0] + "-" + r[1] + ", which the In-Sight help gives" + cam + check);
                else if (hasN && s + n - 1 > r[1]) add("warning", fn + " reads bits " + N(s) + "-" + N(s + n - 1) + ", but the In-Sight help gives input lines " + r[0] + "-" + r[1] + cam + check);
            }
        }

        // names of the cell that decides the job: the layout template's and the Cognex framework's
        private static readonly string[] PassNames = { "Result_Pass", "Job.Pass", "Job_Pass" };

        /// <summary>The cell named Result_Pass or Job.Pass (the job's pass/fail decision), or null.</summary>
        public static Cell PassCell(Sheet sheet)
        {
            foreach (var n in PassNames)
            {
                var c = sheet.Cells.FirstOrDefault(x => string.Equals(x.Name, n, StringComparison.OrdinalIgnoreCase));
                if (c != null) return c;
            }
            return null;
        }

        /// <summary>Where the Job Pass/Fail cell is set in Vision Suite 26.2 (help: Menu Bar - Sensor) and what it drives.</summary>
        public const string PassFailWhere = "in Vision Suite: Sensor menu > Job Status Settings > Watch Cell, with 'Fail cell with #ERR', '< 0' and '= 0' ticked " +
                                            "(it sets the Job Pass bit the factory protocols send; the result queue watches the same cell), or import_to_vision_suite with job_status";

        /// <summary>
        /// Checks the sheet's Job Pass/Fail cell (passFailCell): not set, an empty cell (rows inserted after it was
        /// chosen), a text cell, or not the job's pass cell (Result_Pass / Job.Pass). The result queue's watch cell,
        /// which Vision Suite links to it, gets the same check when it is set to another cell.
        /// </summary>
        public static List<Issue> PassFailIssues(Sheet sheet, string watchCell = null)
        {
            var issues = new List<Issue>();
            var pass = PassCell(sheet);
            var hint = (pass != null ? ": set it to " + pass.Address + " (" + pass.Name + ") " : ": choose the cell that decides the job ") + PassFailWhere;
            var pf = sheet.Root.Has("passFailCell") ? Json.AsString(sheet.Root["passFailCell"]) : null;
            // many hand-built jobs never use the Job Pass bit: only say "not set" when the job has a pass cell to point at
            var problem = string.IsNullOrEmpty(pf) && pass == null ? null : CellProblem(sheet, pf, pass);
            if (problem != null) issues.Add(new Issue { Severity = "warning", Cell = string.IsNullOrEmpty(pf) ? "settings" : pf, Message = "The Job Pass/Fail cell " + problem + hint });
            if (!string.IsNullOrEmpty(watchCell) && !string.Equals(watchCell.Replace("$", ""), (pf ?? "").Replace("$", ""), StringComparison.OrdinalIgnoreCase))
            {
                var wp = CellProblem(sheet, watchCell, pass);
                if (wp != null) issues.Add(new Issue { Severity = "warning", Cell = watchCell, Message = "The result queue's watch cell " + wp + hint });
            }
            return issues;
        }

        private static string CellProblem(Sheet sheet, string addr, Cell pass)
        {
            if (string.IsNullOrEmpty(addr)) return "is not set";
            int c, r;
            if (!CellAddr.TryParse(addr, out c, out r)) return addr + " is not a cell address";
            var cell = sheet.Get(addr);
            if (cell == null || cell.Expression.Length == 0) return addr + " is an empty cell (were rows inserted or deleted after it was chosen?)";
            if (cell.IsText) return addr + " holds the text '" + Cell.Clip(cell.Expression.Substring(1), 30) + "', not a pass value";
            if (pass != null && !string.Equals(pass.Address, cell.Address, StringComparison.OrdinalIgnoreCase)) return addr + " is not the job's pass cell";
            return null;
        }

        /// <summary>Name checks for the cells a build wrote (existing jobs may hold tool-generated names, which are left alone).</summary>
        public static List<Issue> ValidateNames(Sheet sheet, IEnumerable<string> touched)
        {
            var issues = new List<Issue>();
            var set = new HashSet<string>(touched ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in sheet.Cells.Where(x => x.Name.Length > 0))
            {
                string other;
                if (seen.TryGetValue(c.Name, out other) && (set.Contains(c.Address) || set.Contains(other)))
                    issues.Add(new Issue { Severity = "error", Cell = c.Address, Message = "Cell name '" + c.Name + "' is already used by " + other + " (names must be unique per sheet, ignoring case)" });
                else seen[c.Name] = c.Address;
                if (!set.Contains(c.Address)) continue;
                var e = CheckCellName(c.Name);
                if (e != null) issues.Add(new Issue { Severity = "error", Cell = c.Address, Message = e });
            }
            return issues;
        }

        /// <summary>Whole-sheet checks: syntax, references to empty cells, self/circular references, unknown functions,
        /// argument counts (against the In-Sight help and the user's own jobs) and communications settings
        /// (CommsIssues; discrete lines are checked per camera family when cameraModel, e.g. "IS3812M", is given).</summary>
        public static List<Issue> ValidateSheet(Sheet sheet, Func<string, bool> isKnownFunction,
            Func<string, int[]> observedArity, IEnumerable<string> onlyCells = null, Func<string, Signature> documented = null,
            string cameraModel = null)
        {
            var issues = new List<Issue>();
            var cells = sheet.Cells.ToList();
            var byAddr = new Dictionary<string, Cell>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in cells) byAddr[c.Address] = c;
            var filter = onlyCells == null ? null : new HashSet<string>(onlyCells, StringComparer.OrdinalIgnoreCase);

            var graph = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            Func<string, bool> filled = a => { Cell f; return byAddr.TryGetValue(a, out f) && f.Expression.Length > 0; };
            foreach (var cell in cells)
            {
                var groups = RefGroups(cell.Expression);
                var enableRef = cell.Enable as string;
                if (!string.IsNullOrEmpty(enableRef) && IsCellRef(enableRef))
                {
                    var en = CellAddr.Normalize(enableRef.Replace("$", ""));
                    groups.Add(new KeyValuePair<string, List<string>>(en, new List<string> { en }));
                }
                var refs = groups.SelectMany(g => g.Value).ToList();
                graph[cell.Address] = refs;
                if (filter != null && !filter.Contains(cell.Address)) continue;

                foreach (var e in CheckSyntax(cell.Expression))
                    issues.Add(new Issue { Severity = "error", Cell = cell.Address, Message = e });

                if (refs.Contains(cell.Address, StringComparer.OrdinalIgnoreCase))
                    issues.Add(new Issue { Severity = "error", Cell = cell.Address, Message = "Cell references itself" });
                // an empty single cell is suspect; a range only when none of its cells is filled
                // (Sum(B2:B9), ErrFree(C5:H20) or GetTime(A3:H11) skip the empty cells of a block)
                var warned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var g in groups)
                    if (!g.Value.Contains(cell.Address, StringComparer.OrdinalIgnoreCase) && !g.Value.Any(filled) && warned.Add(g.Key))
                        issues.Add(new Issue { Severity = "warning", Cell = cell.Address, Message = (g.Value.Count == 1 ? "References empty cell " : "References empty range ") + g.Key });

                foreach (var issue in PasteCompatibility(cell.Expression, filled))
                    issues.Add(new Issue { Severity = issue.Key, Cell = cell.Address, Message = issue.Value });
                issues.AddRange(CommsIssues(cell.Address, cell.Expression, cameraModel));

                foreach (var call in Calls(cell.Expression))
                {
                    if (isKnownFunction != null && !isKnownFunction(call.Name))
                        issues.Add(new Issue { Severity = "warning", Cell = cell.Address, Message = "Function '" + call.Name + "' not found in the In-Sight help index or any scanned job (check spelling)" });
                    var ar = observedArity == null ? null : observedArity(call.Name);
                    bool seenInJobs = ar != null && call.ArgCount >= ar[0] && call.ArgCount <= ar[1];
                    int[] forms;
                    if (Arity.TryGetValue(call.Name, out forms))
                    {
                        bool refused = RefusedOtherwise.Contains(call.Name) && !FitsForms(forms, call.ArgCount);
                        if (refused)
                        {
                            string why;
                            ArityNotes.TryGetValue(call.Name, out why);
                            issues.Add(new Issue { Severity = "error", Cell = cell.Address, Message = string.Format(CultureInfo.InvariantCulture,
                                "{0}() called with {1} argument(s); Vision Suite 26.2 refuses the paste unless it has {2}{3}", call.Name, call.ArgCount, FormsText(forms),
                                why != null ? " (" + why + ")" : "") });
                        }
                        else if (!seenInJobs && !FitsForms(forms, call.ArgCount) && !(call.ArgCount < forms[0] && PassesRange(cell.Expression, call.Name)))
                        {
                            var cur = CuratedSignature(call.Name);
                            bool over = cur.Max >= 0 && call.ArgCount > cur.Max;
                            bool getter = call.Name.StartsWith("Get", StringComparison.OrdinalIgnoreCase);
                            string note;
                            if (!ArityNotes.TryGetValue(call.Name, out note)) note = ToolArityNote;
                            issues.Add(new Issue { Severity = over && !getter ? "error" : "warning", Cell = cell.Address, Message = string.Format(CultureInfo.InvariantCulture,
                                "{0}() called with {1} argument(s); In-Sight 26.2 takes {2} ({3}){4}", call.Name, call.ArgCount, FormsText(forms), note,
                                getter ? " - getters differ per result type, check the help for this one" : "") });
                        }
                        continue;
                    }
                    var sig = documented == null ? null : documented(call.Name);
                    if (sig != null)
                    {
                        var how = sig.Note != null ? " (" + sig.Note + ")" : "";
                        // a getter name is documented for several result types with different arguments
                        bool overloaded = call.Name.StartsWith("Get", StringComparison.OrdinalIgnoreCase);
                        bool vision = !overloaded && VisionSyntaxRx.IsMatch(sig.Text);
                        if (sig.Max >= 0 && call.ArgCount > sig.Max && !seenInJobs)
                            issues.Add(new Issue { Severity = overloaded || vision ? "warning" : "error", Cell = cell.Address, Message = string.Format(CultureInfo.InvariantCulture,
                                "{0}() called with {1} argument(s) but the In-Sight help syntax takes at most {2}: {3}{4}{5}", call.Name, call.ArgCount, sig.Max, sig.Text, how,
                                overloaded ? " - check the help for this result type, getters differ" :
                                vision ? " - check the help's Inputs table, syntax lines can leave an argument out" : "") });
                        else if (call.ArgCount < sig.Required && !seenInJobs && !PassesRange(cell.Expression, call.Name))
                            issues.Add(new Issue { Severity = "warning", Cell = cell.Address, Message = string.Format(CultureInfo.InvariantCulture,
                                "{0}() called with {1} argument(s); the In-Sight help syntax lists {2} required: {3}{4}", call.Name, call.ArgCount, sig.Required, sig.Text, how) });
                        continue;
                    }
                    if (ar != null && (call.ArgCount < ar[0] || call.ArgCount > ar[1]))
                        issues.Add(new Issue
                        {
                            Severity = "warning",
                            Cell = cell.Address,
                            Message = string.Format(CultureInfo.InvariantCulture,
                                "{0}() called with {1} argument(s); scanned jobs use {2}{3}", call.Name, call.ArgCount, ar[0],
                                ar[1] != ar[0] ? "-" + ar[1] : "")
                        });
                }
            }

            // circular dependency detection (iterative DFS)
            var state = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var start in graph.Keys)
            {
                if (state.ContainsKey(start)) continue;
                var stack = new Stack<KeyValuePair<string, int>>();
                var path = new List<string>();
                stack.Push(new KeyValuePair<string, int>(start, 0));
                state[start] = 1;
                path.Add(start);
                while (stack.Count > 0)
                {
                    var top = stack.Pop();
                    List<string> next;
                    graph.TryGetValue(top.Key, out next);
                    if (next != null && top.Value < next.Count)
                    {
                        stack.Push(new KeyValuePair<string, int>(top.Key, top.Value + 1));
                        var nb = next[top.Value];
                        if (string.Equals(nb, top.Key, StringComparison.OrdinalIgnoreCase)) continue;
                        int s;
                        state.TryGetValue(nb, out s);
                        if (s == 1)
                        {
                            int at = path.FindIndex(p => string.Equals(p, nb, StringComparison.OrdinalIgnoreCase));
                            var cycle = at >= 0 ? path.Skip(at).ToList() : new List<string> { nb };
                            if (filter == null || cycle.Any(filter.Contains))
                                issues.Add(new Issue { Severity = "error", Cell = nb, Message = "Circular reference: " + string.Join(" -> ", cycle.ToArray()) + " -> " + nb });
                        }
                        else if (s == 0 && graph.ContainsKey(nb))
                        {
                            state[nb] = 1;
                            path.Add(nb);
                            stack.Push(new KeyValuePair<string, int>(nb, 0));
                        }
                    }
                    else
                    {
                        state[top.Key] = 2;
                        if (path.Count > 0) path.RemoveAt(path.Count - 1);
                    }
                }
            }
            return issues;
        }
    }
}
