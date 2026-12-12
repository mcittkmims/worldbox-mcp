using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace WorldBoxMcp
{
    // A tool result that is not ready yet. Polled once per frame on the main thread.
    public sealed class Pending
    {
        public Func<JToken> Poll;      // return null while still working
        public float TimeoutSeconds = 60f;
        public string What = "operation";
    }

    public sealed class Tool
    {
        public string Name;
        public string Description;
        public JObject Schema;
        public bool NeedsWorld;
        public Func<JObject, object> Run;   // returns JToken or Pending
    }

    // One parameter of a tool's input schema.
    public sealed class P
    {
        public string Name, Type, Description;
        public bool Required;
        public static P Str(string n, string d, bool req = false) { return new P { Name = n, Type = "string", Description = d, Required = req }; }
        public static P Int(string n, string d, bool req = false) { return new P { Name = n, Type = "integer", Description = d, Required = req }; }
        public static P Num(string n, string d, bool req = false) { return new P { Name = n, Type = "number", Description = d, Required = req }; }
        public static P Bool(string n, string d, bool req = false) { return new P { Name = n, Type = "boolean", Description = d, Required = req }; }
        public static P List(string n, string d, bool req = false) { return new P { Name = n, Type = "array", Description = d, Required = req }; }
        public static P Objs(string n, string d, bool req = false) { return new P { Name = n, Type = "array:object", Description = d, Required = req }; }
        public static P Obj(string n, string d, bool req = false) { return new P { Name = n, Type = "object", Description = d, Required = req }; }
    }

    public static class Registry
    {
        public static readonly Dictionary<string, Tool> Tools = new Dictionary<string, Tool>();
        public static readonly List<Tool> Ordered = new List<Tool>();

        public static void Add(string name, string description, bool needsWorld, Func<JObject, object> run, params P[] ps)
        {
            var props = new JObject();
            var required = new JArray();
            foreach (P p in ps)
            {
                var prop = new JObject { ["type"] = p.Type, ["description"] = p.Description };
                if (p.Type == "array") prop["items"] = new JObject { ["type"] = "string" };
                if (p.Type == "array:object") { prop["type"] = "array"; prop["items"] = new JObject { ["type"] = "object" }; }
                props[p.Name] = prop;
                if (p.Required) required.Add(p.Name);
            }
            var schema = new JObject { ["type"] = "object", ["properties"] = props };
            if (required.Count > 0) schema["required"] = required;
            var t = new Tool { Name = name, Description = description, Schema = schema, NeedsWorld = needsWorld, Run = run };
            Tools[name] = t;
            Ordered.Add(t);
        }

        // Runs a tool after checking that every option passed is one the tool knows.
        // A misspelt option would otherwise be ignored without a word.
        public static object Invoke(Tool t, JObject args)
        {
            var props = (JObject)t.Schema["properties"];
            foreach (JProperty p in args.Properties())
                if (props[p.Name] == null)
                {
                    var names = new List<string>();
                    foreach (JProperty k in props.Properties()) names.Add(k.Name);
                    throw new ArgumentException("unknown option '" + p.Name + "' for " + t.Name + (names.Count > 0 ? "; it takes: " + string.Join(", ", names.ToArray()) : "; it takes no options"));
                }
            return t.Run(args);
        }

        public static JArray Manifest()
        {
            var a = new JArray();
            foreach (Tool t in Ordered)
                a.Add(new JObject { ["name"] = t.Name, ["description"] = t.Description, ["inputSchema"] = t.Schema });
            return a;
        }
    }

    public static class Args
    {
        public static string Str(JObject a, string k, string def = null) { JToken t = a[k]; return t == null || t.Type == JTokenType.Null ? def : (string)t; }
        public static int Int(JObject a, string k, int def) { JToken t = a[k]; return t == null || t.Type == JTokenType.Null ? def : (int)t; }
        public static float Num(JObject a, string k, float def) { JToken t = a[k]; return t == null || t.Type == JTokenType.Null ? def : (float)t; }
        public static bool Bool(JObject a, string k, bool def) { JToken t = a[k]; return t == null || t.Type == JTokenType.Null ? def : (bool)t; }
        public static bool Has(JObject a, string k) { JToken t = a[k]; return t != null && t.Type != JTokenType.Null; }
        // A list argument: a JSON array of strings, or one comma-separated string.
        public static List<string> List(JObject a, string k)
        {
            var r = new List<string>();
            JToken t = a[k];
            if (t == null || t.Type == JTokenType.Null) return r;
            if (t.Type == JTokenType.Array) { foreach (JToken x in t) r.Add((string)x); }
            else foreach (string x in ((string)t).Split(',')) if (x.Trim().Length > 0) r.Add(x.Trim());
            return r;
        }
        public static string Need(JObject a, string k)
        {
            string s = Str(a, k);
            if (string.IsNullOrEmpty(s)) throw new ArgumentException("missing argument: " + k);
            return s;
        }
    }
}
