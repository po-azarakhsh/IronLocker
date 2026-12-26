namespace IronLock.App;

internal static class PresetOrder
{
    private static readonly string PathName = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IronLock", "preset-order.txt");

    public static Preset[] Load() => Load(PathName);

    internal static Preset[] Load(string path)
    {
        var known = BuiltInPresets.All.ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);
        var ordered = new List<Preset>();
        if (File.Exists(path))
        {
            foreach (var name in File.ReadAllLines(path))
            {
                if (known.Remove(name.Trim(), out var preset)) ordered.Add(preset);
            }
        }
        foreach (var preset in BuiltInPresets.All)
            if (known.ContainsKey(preset.Name)) ordered.Add(preset);
        return [..ordered];
    }

    public static void Save(IEnumerable<Preset> presets) => Save(PathName, presets);

    internal static void Save(string path, IEnumerable<Preset> presets)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllLines(path, presets.Select(p => p.Name));
    }

    public static void SaveVisible(Preset[] order, IEnumerable<string> visibleNames, int visibleCount) =>
        SaveVisible(PathName, order, visibleNames, visibleCount);

    internal static void SaveVisible(string path, Preset[] order, IEnumerable<string> visibleNames, int visibleCount)
    {
        var visible = visibleNames.Select(name => order.First(p => p.Name == name)).ToArray();
        Save(path, visible.Concat(order.Skip(visibleCount)));
    }
}
