// Which devices the user has hidden. Stored in settings.txt next to the exe
// (one line per hidden device: "<key>\t<name>"), nothing goes to the registry.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

class Settings
{
    static readonly string FilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.txt");
    public readonly Dictionary<string, string> Hidden = new Dictionary<string, string>(); // key -> display name

    public static Settings Load()
    {
        var s = new Settings();
        try
        {
            if (File.Exists(FilePath))
                foreach (var line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    var parts = line.Split('\t');
                    if (parts[0].Length > 0) s.Hidden[parts[0]] = parts.Length > 1 ? parts[1] : parts[0];
                }
        }
        catch { }
        return s;
    }

    public void Save()
    {
        try
        {
            var lines = new List<string>();
            foreach (var kv in Hidden) lines.Add(kv.Key + "\t" + kv.Value);
            File.WriteAllLines(FilePath, lines, Encoding.UTF8);
        }
        catch { }
    }

    public bool IsHidden(string key) { return Hidden.ContainsKey(key); }
}
