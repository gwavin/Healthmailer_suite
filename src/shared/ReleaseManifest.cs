using System.Security.Cryptography;
using System.Text;

namespace PrintRxer.Shared;

internal static class ReleaseManifest
{
    public const string FileName = "SHA256SUMS.txt";

    public static bool IsExcludedFromManifest(string relativePath)
    {
        string normalized = Normalize(relativePath);
        if (string.Equals(normalized, FileName, StringComparison.OrdinalIgnoreCase) ||
            normalized.EndsWith("/" + FileName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (normalized.EndsWith(".log", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return normalized.Contains("/bin/logs/", StringComparison.OrdinalIgnoreCase) ||
            normalized.StartsWith("bin/logs/", StringComparison.OrdinalIgnoreCase) ||
            normalized.Contains("/_publish/", StringComparison.OrdinalIgnoreCase);
    }

    public static IReadOnlyDictionary<string, string> Parse(string manifestPath)
    {
        Dictionary<string, string> entries = new(StringComparer.OrdinalIgnoreCase);
        foreach (string rawLine in File.ReadAllLines(manifestPath))
        {
            string line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal))
            {
                continue;
            }

            int split = line.IndexOf("  ", StringComparison.Ordinal);
            if (split < 0)
            {
                throw new InvalidDataException("SHA256SUMS.txt contains a malformed line: " + line);
            }

            string hash = line[..split].Trim().ToLowerInvariant();
            string relativePath = Normalize(line[(split + 2)..]);
            if (hash.Length != 64 || relativePath.Length == 0)
            {
                throw new InvalidDataException("SHA256SUMS.txt contains a malformed line: " + line);
            }

            entries[relativePath] = hash;
        }

        return entries;
    }

    public static void Verify(string bundleRoot, IEnumerable<string>? requiredRelativePaths = null)
    {
        string root = Path.GetFullPath(bundleRoot);
        string manifestPath = Path.Combine(root, FileName);
        if (!File.Exists(manifestPath))
        {
            throw new FileNotFoundException("Release manifest SHA256SUMS.txt is missing. Installation cannot continue.", manifestPath);
        }

        IReadOnlyDictionary<string, string> entries = Parse(manifestPath);
        if (entries.Count == 0)
        {
            throw new InvalidDataException("SHA256SUMS.txt does not list any files.");
        }

        List<string> failures = new();
        foreach ((string relativePath, string expectedHash) in entries)
        {
            string fullPath = Path.GetFullPath(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));
            if (!fullPath.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                failures.Add(relativePath + ": path escapes the bundle root.");
                continue;
            }

            if (!File.Exists(fullPath))
            {
                failures.Add(relativePath + ": listed in SHA256SUMS.txt but missing from the bundle.");
                continue;
            }

            string actual = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(fullPath))).ToLowerInvariant();
            if (!string.Equals(actual, expectedHash, StringComparison.OrdinalIgnoreCase))
            {
                failures.Add(relativePath + ": SHA256 mismatch.");
            }
        }

        if (requiredRelativePaths is not null)
        {
            foreach (string required in requiredRelativePaths)
            {
                string normalized = Normalize(required);
                if (IsExcludedFromManifest(normalized))
                {
                    continue;
                }

                if (!entries.ContainsKey(normalized))
                {
                    failures.Add(normalized + ": required payload file is not listed in SHA256SUMS.txt.");
                }
            }
        }

        if (failures.Count > 0)
        {
            throw new InvalidDataException(
                "Release integrity check failed. The bundle was not installed." + Environment.NewLine +
                string.Join(Environment.NewLine, failures));
        }
    }

    public static IEnumerable<string> EnumeratePayloadFiles(string bundleRoot)
    {
        string root = Path.GetFullPath(bundleRoot);
        string payload = Path.Combine(root, "payload");
        if (!Directory.Exists(payload))
        {
            yield break;
        }

        foreach (string file in Directory.EnumerateFiles(payload, "*", SearchOption.AllDirectories))
        {
            string relative = Normalize(Path.GetRelativePath(root, file));
            if (!IsExcludedFromManifest(relative))
            {
                yield return relative;
            }
        }
    }

    private static string Normalize(string relativePath)
    {
        return relativePath.Trim().Replace('\\', '/').TrimStart('/');
    }
}
