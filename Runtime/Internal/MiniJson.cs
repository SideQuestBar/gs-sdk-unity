// Copyright (c) 2026 SideQuest Bar / Sealman Studio. MIT License.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace SideQuestSDK.Internal
{
    /// <summary>
    /// A small JSON reader and writer. JsonUtility can't read maps or nulls, and
    /// a reflection-free one needs nothing preserved from IL2CPP stripping.
    /// Objects become Dictionary&lt;string, object&gt;, arrays List&lt;object&gt;,
    /// numbers double.
    /// </summary>
    internal static class MiniJson
    {
        public static bool TryParse(string json, out object value)
        {
            value = null;
            if (json == null) return false;
            try
            {
                var index = 0;
                value = ReadValue(json, ref index, 0);
                SkipWhitespace(json, ref index);
                return index == json.Length;
            }
            catch (FormatException)
            {
                value = null;
                return false;
            }
        }

        public static string Write(object value)
        {
            var builder = new StringBuilder();
            WriteValue(builder, value);
            return builder.ToString();
        }

        public static string Number(double value)
        {
            return value.ToString("R", CultureInfo.InvariantCulture);
        }

        static void SkipWhitespace(string s, ref int i)
        {
            while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\n' || s[i] == '\r')) i++;
        }

        static object ReadValue(string s, ref int i, int depth)
        {
            if (depth > 64) throw new FormatException();
            SkipWhitespace(s, ref i);
            if (i >= s.Length) throw new FormatException();
            switch (s[i])
            {
                case '{':
                {
                    var map = new Dictionary<string, object>();
                    i++;
                    SkipWhitespace(s, ref i);
                    if (i < s.Length && s[i] == '}') { i++; return map; }
                    while (true)
                    {
                        SkipWhitespace(s, ref i);
                        var key = ReadString(s, ref i);
                        SkipWhitespace(s, ref i);
                        Expect(s, ref i, ':');
                        map[key] = ReadValue(s, ref i, depth + 1);
                        SkipWhitespace(s, ref i);
                        if (i < s.Length && s[i] == ',') { i++; continue; }
                        Expect(s, ref i, '}');
                        return map;
                    }
                }
                case '[':
                {
                    var list = new List<object>();
                    i++;
                    SkipWhitespace(s, ref i);
                    if (i < s.Length && s[i] == ']') { i++; return list; }
                    while (true)
                    {
                        list.Add(ReadValue(s, ref i, depth + 1));
                        SkipWhitespace(s, ref i);
                        if (i < s.Length && s[i] == ',') { i++; continue; }
                        Expect(s, ref i, ']');
                        return list;
                    }
                }
                case '"':
                    return ReadString(s, ref i);
                case 't':
                    Literal(s, ref i, "true");
                    return true;
                case 'f':
                    Literal(s, ref i, "false");
                    return false;
                case 'n':
                    Literal(s, ref i, "null");
                    return null;
                default:
                    return ReadNumber(s, ref i);
            }
        }

        static void Expect(string s, ref int i, char c)
        {
            if (i >= s.Length || s[i] != c) throw new FormatException();
            i++;
        }

        static void Literal(string s, ref int i, string word)
        {
            if (string.CompareOrdinal(s, i, word, 0, word.Length) != 0) throw new FormatException();
            i += word.Length;
        }

        static object ReadNumber(string s, ref int i)
        {
            var start = i;
            while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '-' || s[i] == '+' || s[i] == '.' || s[i] == 'e' || s[i] == 'E')) i++;
            double number;
            if (i == start || !double.TryParse(s.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out number))
                throw new FormatException();
            return number;
        }

        static string ReadString(string s, ref int i)
        {
            Expect(s, ref i, '"');
            StringBuilder builder = null;
            var start = i;
            while (true)
            {
                if (i >= s.Length) throw new FormatException();
                var c = s[i];
                if (c == '"')
                {
                    var tail = s.Substring(start, i - start);
                    i++;
                    return builder == null ? tail : builder.Append(tail).ToString();
                }
                if (c != '\\') { i++; continue; }
                if (builder == null) builder = new StringBuilder();
                builder.Append(s, start, i - start);
                if (i + 1 >= s.Length) throw new FormatException();
                var escape = s[i + 1];
                i += 2;
                switch (escape)
                {
                    case 'n': builder.Append('\n'); break;
                    case 't': builder.Append('\t'); break;
                    case 'r': builder.Append('\r'); break;
                    case 'b': builder.Append('\b'); break;
                    case 'f': builder.Append('\f'); break;
                    case 'u':
                        ushort code;
                        if (i + 4 > s.Length || !ushort.TryParse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code))
                            throw new FormatException();
                        builder.Append((char)code);
                        i += 4;
                        break;
                    default: builder.Append(escape); break;
                }
                start = i;
            }
        }

        static void WriteValue(StringBuilder b, object value)
        {
            if (value == null) { b.Append("null"); return; }
            var text = value as string;
            if (text != null) { WriteString(b, text); return; }
            if (value is bool) { b.Append((bool)value ? "true" : "false"); return; }
            var map = value as Dictionary<string, object>;
            if (map != null)
            {
                b.Append('{');
                var first = true;
                foreach (var pair in map)
                {
                    if (!first) b.Append(',');
                    first = false;
                    WriteString(b, pair.Key);
                    b.Append(':');
                    WriteValue(b, pair.Value);
                }
                b.Append('}');
                return;
            }
            var list = value as List<object>;
            if (list != null)
            {
                b.Append('[');
                for (var n = 0; n < list.Count; n++)
                {
                    if (n > 0) b.Append(',');
                    WriteValue(b, list[n]);
                }
                b.Append(']');
                return;
            }
            b.Append(Number(Convert.ToDouble(value, CultureInfo.InvariantCulture)));
        }

        public static void WriteString(StringBuilder b, string text)
        {
            b.Append('"');
            foreach (var c in text)
            {
                switch (c)
                {
                    case '"': b.Append("\\\""); break;
                    case '\\': b.Append("\\\\"); break;
                    case '\n': b.Append("\\n"); break;
                    case '\r': b.Append("\\r"); break;
                    case '\t': b.Append("\\t"); break;
                    default:
                        if (c < ' ') b.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else b.Append(c);
                        break;
                }
            }
            b.Append('"');
        }
    }

    /// <summary>Reading a parsed JSON object without caring what is missing.</summary>
    internal static class JsonExtensions
    {
        public static Dictionary<string, object> Map(this Dictionary<string, object> d, string key)
        {
            object value;
            return d != null && d.TryGetValue(key, out value) ? value as Dictionary<string, object> : null;
        }

        public static List<object> List(this Dictionary<string, object> d, string key)
        {
            object value;
            return d != null && d.TryGetValue(key, out value) ? value as List<object> : null;
        }

        public static string Text(this Dictionary<string, object> d, string key, string fallback = "")
        {
            object value;
            return d != null && d.TryGetValue(key, out value) && value is string ? (string)value : fallback;
        }

        public static bool Flag(this Dictionary<string, object> d, string key)
        {
            object value;
            return d != null && d.TryGetValue(key, out value) && value is bool && (bool)value;
        }

        public static double? Number(this Dictionary<string, object> d, string key)
        {
            object value;
            return d != null && d.TryGetValue(key, out value) && value is double ? (double?)value : null;
        }

        public static int Int(this Dictionary<string, object> d, string key)
        {
            return (int)(d.Number(key) ?? 0);
        }

        public static object Raw(this Dictionary<string, object> d, string key)
        {
            object value;
            return d != null && d.TryGetValue(key, out value) ? value : null;
        }
    }
}
