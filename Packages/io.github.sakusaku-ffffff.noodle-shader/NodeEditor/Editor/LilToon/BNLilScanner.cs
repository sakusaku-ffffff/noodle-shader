// Noodle Shader — lilToon の HLSL から関数の宣言を拾う（HLSL の完全な解析はしない）
//   コメントを消し、#if の条件は評価せずに、波かっこの外にある「型 名前(引数) {」を関数の宣言として拾う。
//   #if の別の枝にある同じ形の宣言は 1 つにまとめる（呼び出しは HLSL のオーバーロード解決に任せる）。
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace NoodleShader.NodeEditor
{
    public static class BNLilScanner
    {
        /// ノードで受け渡しできる型
        public static readonly HashSet<string> ValueTypes = new HashSet<string> { "float", "float2", "float3", "float4", "bool", "uint", "int" };

        static readonly Regex Header = new Regex(@"^(?:(?:static|inline)\s+)*([A-Za-z_]\w*)\s+([A-Za-z_]\w*)\s*\((.*)\)\s*$", RegexOptions.Singleline);
        static readonly Regex PixelOnly = new Regex(@"\b(ddx|ddy|ddx_fine|ddy_fine|ddx_coarse|ddy_coarse|fwidth|LIL_SAMPLE_2D|LIL_SAMPLE_1D|LIL_SAMPLE_2D_ST|LIL_SAMPLE_2D_BIAS|LIL_SAMPLE_2D_ARRAY|LIL_SAMPLE_3D|clip)\s*\(|\.Sample\s*\(|\.SampleBias\s*\(");
        static readonly Regex Time = new Regex(@"\b(LIL_TIME|_Time|LIL_INTERMEDIATE_TIME)\b");
        static readonly Regex Call = new Regex(@"\b([A-Za-z_]\w*)\s*\(");
        static readonly HashSet<string> Keywords = new HashSet<string> { "if", "for", "while", "switch", "return", "do", "else" };

        /// (関数, 本体) の一覧
        public static List<(BNLilFunc, string)> Scan(string text, string file)
        {
            var src = StripComments(text.Replace("\r\n", "\n").Replace('\r', '\n'));
            var result = new List<(BNLilFunc, string)>();
            var lines = src.Split('\n');
            int depth = 0;
            var header = new StringBuilder();
            int headerLine = 0;
            bool headerText = false;   // header に空白以外が入ったか
            BNLilFunc cur = null;
            var body = new StringBuilder();
            bool continuation = false;   // 前の行が \ で終わるプリプロセッサの行

            for (int li = 0; li < lines.Length; li++)
            {
                var line = lines[li];
                var trimmed = line.TrimStart();
                if (continuation || trimmed.StartsWith("#"))
                {
                    continuation = line.TrimEnd().EndsWith("\\");
                    if (depth == 0) { header.Clear(); headerText = false; }
                    else if (cur != null) body.Append(line).Append('\n');
                    continue;
                }
                for (int i = 0; i < line.Length; i++)
                {
                    char c = line[i];
                    if (depth == 0)
                    {
                        if (c == '{')
                        {
                            var h = header.ToString().Trim();
                            header.Clear();
                            headerText = false;
                            cur = ParseHeader(h, file, headerLine);
                            body.Clear();
                            depth = 1;
                        }
                        else if (c == ';' || c == '}')
                        {
                            header.Clear();
                            headerText = false;
                        }
                        else
                        {
                            if (!headerText && !char.IsWhiteSpace(c)) { headerLine = li + 1; headerText = true; }
                            header.Append(c);
                        }
                    }
                    else
                    {
                        if (c == '{') depth++;
                        else if (c == '}')
                        {
                            depth--;
                            if (depth == 0)
                            {
                                if (cur != null)
                                {
                                    cur.endLine = li + 1;
                                    result.Add((cur, body.ToString()));
                                }
                                cur = null;
                                continue;
                            }
                        }
                        if (cur != null) body.Append(c);
                    }
                }
                if (depth == 0) header.Append(' ');
                else if (cur != null) body.Append('\n');
            }
            return result;
        }

        static BNLilFunc ParseHeader(string h, string file, int line)
        {
            var m = Header.Match(h);
            if (!m.Success) return null;
            var ret = NormalizeType(m.Groups[1].Value);
            var name = m.Groups[2].Value;
            if (ret == "struct" || ret == "return" || Keywords.Contains(name)) return null;
            var f = new BNLilFunc { name = name, ret = ret, file = file, line = line };
            var args = ExpandParamMacros(m.Groups[3].Value);
            bool ok = ret == "void" || ValueTypes.Contains(ret);
            foreach (var raw in SplitTop(args))
            {
                var a = raw.Trim();
                if (a.Length == 0 || a == "void") continue;
                // 既定値・セマンティクスは使わない
                int eq = a.IndexOf('=');
                if (eq >= 0) a = a.Substring(0, eq).Trim();
                int colon = a.IndexOf(':');
                if (colon >= 0) a = a.Substring(0, colon).Trim();
                var toks = a.Split(new[] { ' ', '\t', '\n' }, StringSplitOptions.RemoveEmptyEntries).ToList();
                string mod = "";
                while (toks.Count > 2 && (toks[0] == "in" || toks[0] == "out" || toks[0] == "inout" || toks[0] == "uniform" || toks[0] == "const"))
                {
                    if (toks[0] == "out" || toks[0] == "inout") mod = toks[0];
                    toks.RemoveAt(0);
                }
                if (toks.Count != 2) { ok = false; f.ps.Add(new BNLilParam { mod = mod, type = string.Join(" ", toks), name = "?" }); continue; }
                var type = NormalizeType(toks[0]);
                if (!ValueTypes.Contains(type) || toks[1].Contains("[")) ok = false;   // 配列は扱わない
                f.ps.Add(new BNLilParam { mod = mod, type = type, name = toks[1] });
            }
            f.supported = ok;
            return f;
        }

        static string NormalizeType(string t) => t == "lilBool" ? "uint" : t;

        /// 引数のマクロを展開して読む: TEXTURE2D(x) → Texture2D x、LIL_SAMP_IN_FUNC(s) → , SamplerState s
        static string ExpandParamMacros(string s)
        {
            s = Regex.Replace(s, @"LIL_SAMP_IN_FUNC\s*\(\s*(\w+)\s*\)", ", SamplerState $1");
            s = Regex.Replace(s, @"\bTEXTURE2D_ARRAY\s*\(\s*(\w+)\s*\)", "Texture2DArray $1");
            s = Regex.Replace(s, @"\bTEXTURE2D_FLOAT\s*\(\s*(\w+)\s*\)", "Texture2D $1");
            s = Regex.Replace(s, @"\bTEXTURE2D\s*\(\s*(\w+)\s*\)", "Texture2D $1");
            s = Regex.Replace(s, @"\bTEXTURE3D\s*\(\s*(\w+)\s*\)", "Texture3D $1");
            s = Regex.Replace(s, @"\bTEXTURECUBE\s*\(\s*(\w+)\s*\)", "TextureCube $1");
            s = Regex.Replace(s, @"\bSAMPLER\s*\(\s*(\w+)\s*\)", "SamplerState $1");
            return s;
        }

        static IEnumerable<string> SplitTop(string s)
        {
            int d = 0, start = 0;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '(' || c == '<' || c == '[') d++;
                else if (c == ')' || c == '>' || c == ']') d--;
                else if (c == ',' && d == 0) { yield return s.Substring(start, i - start); start = i + 1; }
            }
            yield return s.Substring(start);
        }

        /// コメントを空白にする（行の数は変えない）
        public static string StripComments(string s)
        {
            var sb = new StringBuilder(s.Length);
            int i = 0;
            while (i < s.Length)
            {
                if (i + 1 < s.Length && s[i] == '/' && s[i + 1] == '/')
                {
                    while (i < s.Length && s[i] != '\n') i++;
                    continue;
                }
                if (i + 1 < s.Length && s[i] == '/' && s[i + 1] == '*')
                {
                    i += 2;
                    while (i + 1 < s.Length && !(s[i] == '*' && s[i + 1] == '/')) { if (s[i] == '\n') sb.Append('\n'); i++; }
                    i += 2;
                    continue;
                }
                sb.Append(s[i]);
                i++;
            }
            return sb.ToString();
        }

        /// 本体の印（ピクセルだけ・時間）を付け、呼び出し先の印を呼び出し元へ伝える
        public static void PropagateFlags(List<BNLilFunc> all, Dictionary<BNLilFunc, string> bodies)
        {
            var byName = new Dictionary<string, List<BNLilFunc>>();
            foreach (var f in all)
            {
                if (!byName.TryGetValue(f.name, out var l)) byName[f.name] = l = new List<BNLilFunc>();
                l.Add(f);
                var b = bodies[f];
                if (PixelOnly.IsMatch(b)) f.pixelOnly = true;
                if (Time.IsMatch(b)) f.time = true;
            }
            var callees = all.ToDictionary(f => f, f => Call.Matches(bodies[f]).Cast<Match>().Select(m => m.Groups[1].Value)
                .Where(n => byName.ContainsKey(n) && n != f.name).Distinct().ToList());
            bool changed = true;
            for (int iter = 0; changed && iter < 32; iter++)
            {
                changed = false;
                foreach (var f in all)
                    foreach (var n in callees[f])
                        foreach (var g in byName[n])
                        {
                            // 同じ名前のどの形を呼ぶかは分からないので、印は足し合わせる（安全側）
                            if (g.pixelOnly && !f.pixelOnly) { f.pixelOnly = true; changed = true; }
                            if (g.time && !f.time) { f.time = true; changed = true; }
                        }
            }
        }

        /// #if の別の枝にある同じ形の宣言を 1 つにまとめる（印は足し合わせる）
        public static List<BNLilFunc> Merge(IEnumerable<BNLilFunc> list)
        {
            var result = new List<BNLilFunc>();
            var byKey = new Dictionary<string, BNLilFunc>();
            foreach (var f in list)
            {
                var key = f.ret + " " + f.name + "(" + string.Join(",", f.ps.Select(p => p.mod + " " + p.type)) + ")";
                if (byKey.TryGetValue(key, out var e))
                {
                    e.pixelOnly |= f.pixelOnly;
                    e.time |= f.time;
                    continue;
                }
                byKey[key] = f;
                result.Add(f);
            }
            return result;
        }
    }
}
