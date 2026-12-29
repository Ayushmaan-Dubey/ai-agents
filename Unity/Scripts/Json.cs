using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

// A tiny JSON reader. Objects become dictionaries, arrays become lists, numbers become doubles.
public static class Json
{
    public static object Parse(string text) { int i = 0; return Value(text, ref i); }

    // The exact text of one field in the outer object. Claude's replies must go back unchanged, so we never rebuild them.
    public static string Raw(string text, string field)
    {
        int i = 0;
        Skip(text, ref i);
        if (i >= text.Length || text[i] != '{') return null;
        i++;
        while (true)
        {
            Skip(text, ref i);
            if (i >= text.Length || text[i] == '}') return null;
            if (text[i] == ',') { i++; continue; }
            string name = Text(text, ref i);
            Skip(text, ref i); i++; // the colon
            Skip(text, ref i);
            int start = i;
            Value(text, ref i);
            if (name == field) return text.Substring(start, i - start);
        }
    }

    public static string Str(Dictionary<string, object> o, string key)
    { return o != null && o.TryGetValue(key, out object v) && v is string s ? s : ""; }

    public static double Num(Dictionary<string, object> o, string key, double otherwise = 0)
    { return o != null && o.TryGetValue(key, out object v) && v is double d ? d : otherwise; }

    public static bool Yes(Dictionary<string, object> o, string key)
    { return o != null && o.TryGetValue(key, out object v) && v is bool b && b; }

    public static List<object> Items(Dictionary<string, object> o, string key)
    { return o != null && o.TryGetValue(key, out object v) && v is List<object> l ? l : new List<object>(); }

    public static string Quote(string text)
    {
        var sb = new StringBuilder("\"");
        foreach (char c in text ?? "")
        {
            if (c == '"' || c == '\\') sb.Append('\\').Append(c);
            else if (c == '\n') sb.Append("\\n");
            else if (c < ' ') sb.Append(' ');
            else sb.Append(c);
        }
        return sb.Append('"').ToString();
    }

    static void Skip(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }

    static object Value(string s, ref int i)
    {
        Skip(s, ref i);
        if (i >= s.Length) throw new FormatException("JSON ended too early");
        char c = s[i];
        if (c == '"') return Text(s, ref i);
        if (c == '{')
        {
            var o = new Dictionary<string, object>();
            i++;
            while (true)
            {
                Skip(s, ref i);
                if (s[i] == '}') { i++; return o; }
                if (s[i] == ',') { i++; continue; }
                string key = Text(s, ref i);
                Skip(s, ref i);
                if (s[i] != ':') throw new FormatException("Missing : at " + i);
                i++;
                o[key] = Value(s, ref i);
            }
        }
        if (c == '[')
        {
            var list = new List<object>();
            i++;
            while (true)
            {
                Skip(s, ref i);
                if (s[i] == ']') { i++; return list; }
                if (s[i] == ',') { i++; continue; }
                list.Add(Value(s, ref i));
            }
        }
        int from = i;
        while (i < s.Length && ",]} \t\r\n".IndexOf(s[i]) < 0) i++;
        string word = s.Substring(from, i - from);
        if (word == "true") return true;
        if (word == "false") return false;
        if (word == "null") return null;
        return double.Parse(word, CultureInfo.InvariantCulture);
    }

    static string Text(string s, ref int i)
    {
        if (s[i] != '"') throw new FormatException("Expected text at " + i);
        i++;
        var sb = new StringBuilder();
        while (s[i] != '"')
        {
            char c = s[i++];
            if (c != '\\') { sb.Append(c); continue; }
            c = s[i++];
            if (c == 'n') sb.Append('\n');
            else if (c == 't') sb.Append('\t');
            else if (c == 'r') sb.Append('\r');
            else if (c == 'b') sb.Append('\b');
            else if (c == 'f') sb.Append('\f');
            else if (c == 'u') { sb.Append((char)Convert.ToInt32(s.Substring(i, 4), 16)); i += 4; }
            else sb.Append(c);
        }
        i++;
        return sb.ToString();
    }
}
