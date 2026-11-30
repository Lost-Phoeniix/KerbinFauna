using System.Collections.Generic;
using System.IO;
using KerbinFauna.Logic;

// Minimal KSP config text parser (NAME { key = value }, // comments), so tests read the shipped .cfg files as KSP would.
static class Cfg
{
    public static List<CfgNode> Parse(string text, string source = "")
    {
        var root = new CfgNode { Source = source };
        var stack = new Stack<CfgNode>(); stack.Push(root);
        string pending = null;
        foreach (string raw in text.Replace("\r", "").Split('\n'))
        {
            string line = raw;
            int c = line.IndexOf("//"); if (c >= 0) line = line.Substring(0, c);
            line = line.Trim();
            while (line.Length > 0)
            {
                if (line.StartsWith("{")) { var n = new CfgNode { Name = pending ?? "", Source = source }; stack.Peek().Nodes.Add(n); stack.Push(n); pending = null; line = line.Substring(1).Trim(); continue; }
                if (line.StartsWith("}")) { stack.Pop(); line = line.Substring(1).Trim(); continue; }
                int b = line.IndexOfAny(new[] { '{', '}' });
                string part = b >= 0 ? line.Substring(0, b).Trim() : line;
                line = b >= 0 ? line.Substring(b) : "";
                int eq = part.IndexOf('=');
                if (eq >= 0) stack.Peek().Values.Add(new KeyValuePair<string, string>(part.Substring(0, eq).Trim(), part.Substring(eq + 1).Trim()));
                else if (part.Length > 0) pending = part;
            }
        }
        return root.Nodes;
    }

    public static List<CfgNode> Files(string dir, string nodeName)
    {
        var r = new List<CfgNode>();
        foreach (string f in Directory.GetFiles(dir, "*.cfg", SearchOption.AllDirectories))
            foreach (CfgNode n in Parse(File.ReadAllText(f), Path.GetFileName(f))) if (n.Name == nodeName) r.Add(n);
        return r;
    }
}
