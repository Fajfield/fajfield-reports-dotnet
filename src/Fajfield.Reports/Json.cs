// A small JSON writer and reader, so the package has no dependencies and runs on .NET Framework 4.6.1+ too.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;

namespace Fajfield.Reports
{
    /// <summary>How property names of your objects are written into report data.</summary>
    public enum PropertyNaming
    {
        /// <summary><c>InvoiceNo</c> becomes <c>invoiceNo</c>, matching templates made in the designer (the default).</summary>
        CamelCase,
        /// <summary>Property names are written exactly as declared.</summary>
        AsIs,
    }

    internal static class Json
    {
        public static string Write(object value, PropertyNaming naming)
        {
            var sb = new StringBuilder();
            WriteValue(sb, value, naming, 0);
            return sb.ToString();
        }

        static string Name(string n, PropertyNaming naming) =>
            naming == PropertyNaming.CamelCase && n.Length > 0 && char.IsUpper(n[0]) ? char.ToLowerInvariant(n[0]) + n.Substring(1) : n;

        static void WriteValue(StringBuilder sb, object v, PropertyNaming naming, int depth)
        {
            if (depth > 64) throw new ArgumentException("Report data is nested too deeply (or refers to itself).");
            switch (v)
            {
                case null: sb.Append("null"); return;
                case DBNull _: sb.Append("null"); return;
                case string s: WriteString(sb, s); return;
                case bool b: sb.Append(b ? "true" : "false"); return;
                case char c: WriteString(sb, c.ToString()); return;
                case DateTime d: WriteString(sb, d.TimeOfDay == TimeSpan.Zero && d.Kind != DateTimeKind.Utc ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : d.ToString("o", CultureInfo.InvariantCulture)); return;
                case DateTimeOffset o: WriteString(sb, o.ToString("o", CultureInfo.InvariantCulture)); return;
                case TimeSpan t: WriteString(sb, t.ToString("c", CultureInfo.InvariantCulture)); return;
                case Guid g: WriteString(sb, g.ToString()); return;
#if NET6_0_OR_GREATER
                case DateOnly dO: WriteString(sb, dO.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)); return;
                case TimeOnly tO: WriteString(sb, tO.ToString("HH:mm:ss", CultureInfo.InvariantCulture)); return;
#endif
                case Enum e: WriteString(sb, e.ToString()); return;
                case double dbl: sb.Append(double.IsNaN(dbl) || double.IsInfinity(dbl) ? "null" : dbl.ToString("R", CultureInfo.InvariantCulture)); return;
                case float f: sb.Append(float.IsNaN(f) || float.IsInfinity(f) ? "null" : f.ToString("R", CultureInfo.InvariantCulture)); return;
                case decimal m: sb.Append(m.ToString(CultureInfo.InvariantCulture)); return;
                case byte _: case sbyte _: case short _: case ushort _: case int _: case uint _: case long _: case ulong _:
                    sb.Append(Convert.ToString(v, CultureInfo.InvariantCulture)); return;
                case RawJson raw: sb.Append(raw.Text); return;
                case IDictionary dict:
                    sb.Append('{');
                    var first = true;
                    foreach (DictionaryEntry kv in dict) { if (!first) sb.Append(','); first = false; WriteString(sb, Convert.ToString(kv.Key, CultureInfo.InvariantCulture)); sb.Append(':'); WriteValue(sb, kv.Value, naming, depth + 1); }
                    sb.Append('}');
                    return;
                case IEnumerable list:
                    sb.Append('[');
                    var i = 0;
                    foreach (var item in list) { if (i++ > 0) sb.Append(','); WriteValue(sb, item, naming, depth + 1); }
                    sb.Append(']');
                    return;
            }
            // Objects, anonymous types, records: their public readable properties.
            sb.Append('{');
            var n = 0;
            foreach (var p in v.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanRead && p.GetIndexParameters().Length == 0))
            {
                if (n++ > 0) sb.Append(',');
                WriteString(sb, Name(p.Name, naming)); sb.Append(':'); WriteValue(sb, p.GetValue(v, null), naming, depth + 1);
            }
            sb.Append('}');
        }

        public static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (var c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture)); else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        /// <summary>Parses JSON into Dictionary&lt;string, object&gt;, List&lt;object&gt;, string, double, bool or null.</summary>
        public static object Read(string s)
        {
            var i = 0;
            var v = ReadValue(s, ref i);
            return v;
        }

        static void Ws(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }

        static object ReadValue(string s, ref int i)
        {
            Ws(s, ref i);
            if (i >= s.Length) throw new FormatException("Unexpected end of JSON.");
            var c = s[i];
            if (c == '{')
            {
                var o = new Dictionary<string, object>(); i++; Ws(s, ref i);
                if (i < s.Length && s[i] == '}') { i++; return o; }
                while (true)
                {
                    Ws(s, ref i); var k = ReadString(s, ref i); Ws(s, ref i);
                    if (i >= s.Length || s[i] != ':') throw new FormatException("Expected ':' in JSON.");
                    i++; o[k] = ReadValue(s, ref i); Ws(s, ref i);
                    if (i < s.Length && s[i] == ',') { i++; continue; }
                    if (i < s.Length && s[i] == '}') { i++; return o; }
                    throw new FormatException("Expected ',' or '}' in JSON.");
                }
            }
            if (c == '[')
            {
                var a = new List<object>(); i++; Ws(s, ref i);
                if (i < s.Length && s[i] == ']') { i++; return a; }
                while (true)
                {
                    a.Add(ReadValue(s, ref i)); Ws(s, ref i);
                    if (i < s.Length && s[i] == ',') { i++; continue; }
                    if (i < s.Length && s[i] == ']') { i++; return a; }
                    throw new FormatException("Expected ',' or ']' in JSON.");
                }
            }
            if (c == '"') return ReadString(s, ref i);
            if (string.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return true; }
            if (string.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return false; }
            if (string.CompareOrdinal(s, i, "null", 0, 4) == 0) { i += 4; return null; }
            var start = i;
            while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
            if (start == i) throw new FormatException($"Unexpected '{c}' in JSON.");
            return double.Parse(s.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        static string ReadString(string s, ref int i)
        {
            if (i >= s.Length || s[i] != '"') throw new FormatException("Expected a string in JSON.");
            var sb = new StringBuilder(); i++;
            while (i < s.Length && s[i] != '"')
            {
                var c = s[i++];
                if (c != '\\') { sb.Append(c); continue; }
                var e = s[i++];
                switch (e)
                {
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'u': sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture)); i += 4; break;
                    default: sb.Append(e); break;
                }
            }
            i++;
            return sb.ToString();
        }
    }

    /// <summary>JSON text you already have (from a database, a file or another serializer), sent as is.</summary>
    public sealed class RawJson
    {
        public RawJson(string text) { Text = text ?? "null"; }
        public string Text { get; }
    }
}
