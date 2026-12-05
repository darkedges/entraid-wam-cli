namespace Api;

/// <summary>Minimal KEY=VALUE loader. Never overrides variables that are already set.</summary>
internal static class EnvFile
{
    public static void Load(string path)
    {
        if (!File.Exists(path)) return;

        foreach (var raw in File.ReadLines(path))
        {
            var line = raw.Trim();
            var separator = line.IndexOf('=');
            if (line.StartsWith('#') || separator <= 0) continue;

            var key = line[..separator].Trim();
            var value = line[(separator + 1)..].Trim().Trim('"');
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(key)))
                Environment.SetEnvironmentVariable(key, value);
        }
    }
}
