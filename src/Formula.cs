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
            var toks = Tokenize(Body(expr), null);
            var refs = new List<string>();
            for (int k = 0; k < toks.Count; k++)
            {
                var t = toks[k];
                if (t.Kind != TokKind.Ident || !IsCellRef(t.Text)) continue;
                if (k + 1 < toks.Count && toks[k + 1].Kind == TokKind.LParen) continue;
                if (k + 2 < toks.Count && toks[k + 1].Kind == TokKind.Colon && toks[k + 2].Kind == TokKind.Ident && IsCellRef(toks[k + 2].Text))
                {
                    try { refs.AddRange(CellAddr.Expand(t.Text.Replace("$", "") + ":" + toks[k + 2].Text.Replace("$", ""))); }
                    catch (ArgumentException) { }
                    k += 2;
                    continue;
                }
                refs.Add(CellAddr.Normalize(t.Text.Replace("$", "")));
            }
            return refs;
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
        }

        /// <summary>Parses a documented parameter list: bracketed parameters are optional, "..." means repeatable.</summary>
        public static Signature ParseSignature(string name, string paramList)
        {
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
            return new Signature
            {
                Text = name + "(" + paramList.Trim() + ")",
                Required = real.Count(p => !p.Value && !p.Key.Contains("...")),
                Max = variadic ? -1 : real.Count
            };
        }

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
        /// rejected a multi-column range. (severity, message) pairs.
        /// </summary>
        public static List<KeyValuePair<string, string>> PasteCompatibility(string expr)
        {
            var list = new List<KeyValuePair<string, string>>();
            var body = Body(expr);
            if (body.Length == 0) return list;
            if (Regex.IsMatch(body, @"\b(GetJobTimeOut(Elapsed|Remaining)|SetJobTimeOut|GetJobTimedOut)\s*\(", RegexOptions.IgnoreCase) &&
                !Regex.IsMatch(body.Trim(), @"^(GetJobTimeOut(Elapsed|Remaining)|SetJobTimeOut|GetJobTimedOut)\s*\([^()]*\)$", RegexOptions.IgnoreCase))
                list.Add(new KeyValuePair<string, string>("error", "Job-timer functions must be the whole formula of their cell (Vision Suite rejects e.g. GetJobTimeOutElapsed(A1)-B2): put the timer in its own cell and do the arithmetic in another"));
            foreach (Match m in TimerCallRx.Matches(body))
                if (RangeRx.IsMatch(m.Groups[2].Value))
                    list.Add(new KeyValuePair<string, string>("error", "GetJobTimeOut" + m.Groups[1].Value + "() does not accept ranges (Vision Suite rejects the paste): list single cells, e.g. point it at one cell that depends on the whole stage such as Sum(ErrFree(O22:O201))"));
            foreach (Match m in CountErrorRx.Matches(body))
                foreach (Match r in RangeRx.Matches(m.Groups[1].Value))
                    if (!string.Equals(r.Groups[1].Value, r.Groups[2].Value, StringComparison.OrdinalIgnoreCase))
                        list.Add(new KeyValuePair<string, string>("warning", "CountError() with a multi-column range (" + r.Value + ") was rejected by Vision Suite in testing; use single-column ranges or single cells"));
            return list;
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

        /// <summary>Whole-sheet checks: syntax, references to empty cells, self/circular references,
        /// unknown functions and argument counts (against the In-Sight help signature and the user's own jobs).</summary>
        public static List<Issue> ValidateSheet(Sheet sheet, Func<string, bool> isKnownFunction,
            Func<string, int[]> observedArity, IEnumerable<string> onlyCells = null, Func<string, Signature> documented = null)
        {
            var issues = new List<Issue>();
            var cells = sheet.Cells.ToList();
            var byAddr = new Dictionary<string, Cell>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in cells) byAddr[c.Address] = c;
            var filter = onlyCells == null ? null : new HashSet<string>(onlyCells, StringComparer.OrdinalIgnoreCase);

            var graph = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var cell in cells)
            {
                var refs = CellRefs(cell.Expression);
                var enableRef = cell.Enable as string;
                if (!string.IsNullOrEmpty(enableRef) && IsCellRef(enableRef)) refs.Add(CellAddr.Normalize(enableRef.Replace("$", "")));
                graph[cell.Address] = refs;
                if (filter != null && !filter.Contains(cell.Address)) continue;

                foreach (var e in CheckSyntax(cell.Expression))
                    issues.Add(new Issue { Severity = "error", Cell = cell.Address, Message = e });

                foreach (var r in refs.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    if (string.Equals(r, cell.Address, StringComparison.OrdinalIgnoreCase))
                        issues.Add(new Issue { Severity = "error", Cell = cell.Address, Message = "Cell references itself" });
                    else if (!byAddr.ContainsKey(r) || byAddr[r].Expression.Length == 0)
                        issues.Add(new Issue { Severity = "warning", Cell = cell.Address, Message = "References empty cell " + r });
                }

                foreach (var issue in PasteCompatibility(cell.Expression))
                    issues.Add(new Issue { Severity = issue.Key, Cell = cell.Address, Message = issue.Value });

                foreach (var call in Calls(cell.Expression))
                {
                    if (isKnownFunction != null && !isKnownFunction(call.Name))
                        issues.Add(new Issue { Severity = "warning", Cell = cell.Address, Message = "Function '" + call.Name + "' not found in the In-Sight help index or any scanned job (check spelling)" });
                    var ar = observedArity == null ? null : observedArity(call.Name);
                    var sig = documented == null ? null : documented(call.Name);
                    if (sig != null && Regex.IsMatch(sig.Text, "Fixture|Region|Structure|Pattern|Model|Calib", RegexOptions.IgnoreCase)) sig = null;
                    if (sig != null)
                    {
                        bool seenInJobs = ar != null && call.ArgCount >= ar[0] && call.ArgCount <= ar[1];
                        if (sig.Max >= 0 && call.ArgCount > sig.Max && !seenInJobs)
                            issues.Add(new Issue { Severity = "error", Cell = cell.Address, Message = string.Format(CultureInfo.InvariantCulture,
                                "{0}() called with {1} argument(s) but the In-Sight help syntax takes at most {2}: {3}", call.Name, call.ArgCount, sig.Max, sig.Text) });
                        else if (call.ArgCount < sig.Required && !seenInJobs)
                            issues.Add(new Issue { Severity = "warning", Cell = cell.Address, Message = string.Format(CultureInfo.InvariantCulture,
                                "{0}() called with {1} argument(s); the In-Sight help syntax lists {2} required: {3}", call.Name, call.ArgCount, sig.Required, sig.Text) });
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
