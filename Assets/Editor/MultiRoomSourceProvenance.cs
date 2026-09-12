using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;

// No timestamps or absolute paths enter the fingerprint. Inputs are Git-tracked
// and non-ignored untracked source/assets/settings, including editor build tools.
public static class MultiRoomSourceProvenance
{
    public const string SelectionPolicy = "multiroom-authored-inputs-v2";
    public const string GeneratedIdentityPath = "Assets/MultiRoomStudy.BuildIdentity.json";
    public const string DynamicFallbackPath = "Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF - Fallback.asset";
    [Serializable] public sealed class SafeField { public string name, value; }
    [Serializable] public sealed class Input
    {
        public string path, sha256, status, category;
        public long byte_count;
        public SafeField[] safe_fields = Array.Empty<SafeField>();
    }
    [Serializable] public sealed class Repository
    {
        public string head, branch, fingerprint;
        public string selection_policy = SelectionPolicy;
        public bool dirty;
        public Input[] inputs;
    }
    [Serializable] public sealed class Manifest
    {
        public int schema_version = 2;
        public string selection_policy = SelectionPolicy;
        public Repository mobile, compatible_server;
    }
    [Serializable] public sealed class SafeFieldChange { public string name, expected, actual; }
    [Serializable] public sealed class InputChange
    {
        public string repository, path, category, kind, expected_sha256, actual_sha256, expected_status, actual_status;
        public long expected_byte_count, actual_byte_count;
        public string stage, operation;
        public SafeFieldChange[] fields;
    }
    [Serializable] public sealed class Diff
    {
        public bool matches, identical_input_maps, aggregate_hash_changed;
        public string stage, operation, expected_manifest_path, actual_manifest_path, diff_path;
        public InputChange[] changes;
        public string[] anomalies;
    }
    public static string Hash(byte[] bytes)
    {
        using (var hash = SHA256.Create())
            return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
    }
    public static bool Included(string path, bool server)
    {
        string p = NormalizePath(path);
        string lower = p.ToLowerInvariant();
        string[] roots = server ? new[] { "app/", "scripts/", "requirements", "pyproject.toml", "uv.lock", "poetry.lock" }
            : new[] { "Assets/", "Packages/", "ProjectSettings/", "Tools/" };
        if (!roots.Any(prefix => p.StartsWith(prefix, StringComparison.Ordinal))) return false;
        if (p.StartsWith("Assets/MultiRoomStudy.ValidationCopy.unity", StringComparison.Ordinal)) return false;
        if (p == GeneratedIdentityPath || p == GeneratedIdentityPath + ".meta") return false;
        string[] excludedSegments = { "secrets", ".secrets", "credentials", "logs", "data", "artifacts", "__pycache__", ".pytest_cache" };
        if (lower.Split('/').Any(excludedSegments.Contains)) return false;
        string name = Path.GetFileName(lower);
        if (name.StartsWith(".env", StringComparison.Ordinal) || name.Contains("credential") || name.Contains("secret") || name.EndsWith(".sources.json")) return false;
        return !new[] { ".apk", ".aab", ".pcap", ".pcapng", ".sqlite", ".sqlite3", ".log", ".pyc", ".keystore", ".jks", ".pem", ".key", ".p12", ".pfx" }.Contains(Path.GetExtension(lower));
    }
    public static string NormalizePath(string path)
    {
        if (string.IsNullOrEmpty(path)) throw new InvalidOperationException("Empty source path");
        string p = path.Replace('\\', '/');
        if (p.StartsWith("/", StringComparison.Ordinal) || p.Contains(":") || p.Contains("\0") || p.Contains("\n") || p.Contains("\r") ||
            p.Split('/').Any(s => s == "..")) throw new InvalidOperationException("Unsafe source path");
        return string.Join("/", p.Split('/').Where(s => s.Length != 0 && s != "."));
    }
    public static string Category(string path)
    {
        string p = NormalizePath(path);
        if (p.EndsWith(".meta", StringComparison.Ordinal)) return "asset_metadata";
        if (p == DynamicFallbackPath) return "tmp_dynamic_font";
        if (p.StartsWith("ProjectSettings/", StringComparison.Ordinal)) return "project_settings";
        if (p.StartsWith("Packages/", StringComparison.Ordinal)) return "dependency";
        if (p.EndsWith(".unity", StringComparison.Ordinal)) return "scene";
        if (p.StartsWith("Assets/Editor/", StringComparison.Ordinal) || p.StartsWith("Tools/", StringComparison.Ordinal)) return "build_tool";
        if (p.EndsWith(".cs", StringComparison.Ordinal) || p.EndsWith(".py", StringComparison.Ordinal)) return "source";
        return "asset_or_configuration";
    }
    // Only explicitly approved, non-secret fields are copied into diagnostics.
    // Other input bytes are represented solely by length and content hash.
    public static SafeField[] SafeFields(string path, byte[] bytes)
    {
        string p = NormalizePath(path);
        if (p == "ProjectSettings/QualitySettings.asset" && bytes != null)
        {
            // Quality settings contain render configuration only. Report exact
            // field paths/values, including the platform defaults, without
            // widening diagnostics to arbitrary personal ProjectSettings.
            var qualityFields = new List<SafeField>(); int level = -1;
            string scope = "";
            foreach (string line in Encoding.UTF8.GetString(bytes).Replace("\r\n", "\n").Split('\n'))
            {
                if (line == "  m_QualitySettings:") { scope = "levels"; continue; }
                if (line.StartsWith("  m_PerPlatformDefaultQuality:", StringComparison.Ordinal)) { scope = "defaults"; }
                else if (line.StartsWith("  m_", StringComparison.Ordinal) && !line.StartsWith("  m_QualitySettings:", StringComparison.Ordinal)) scope = "";
                if (scope == "levels" && line.StartsWith("  - serializedVersion:", StringComparison.Ordinal)) level++;
                Match field = Regex.Match(line, "^ *(?:- )?([A-Za-z0-9_ ]+): ?(.*)$");
                if (!field.Success) continue;
                string name = field.Groups[1].Value, value = field.Groups[2].Value;
                qualityFields.Add(new SafeField { name = scope == "levels" ? "m_QualitySettings[" + level + "]." + name :
                    scope == "defaults" && name != "m_PerPlatformDefaultQuality" ? "m_PerPlatformDefaultQuality." + name : name, value = value });
            }
            return qualityFields.OrderBy(f => f.name, StringComparer.Ordinal).ToArray();
        }
        bool settings = p == "ProjectSettings/ProjectSettings.asset", font = p == DynamicFallbackPath;
        if ((!settings && !font) || bytes == null) return Array.Empty<SafeField>();
        string[] scalarKeys = settings ? new[] { "productName", "bundleVersion", "AndroidBundleVersionCode" } :
            new[] { "m_AtlasPopulationMode", "m_ClearDynamicDataOnBuild", "m_AtlasTextureIndex", "m_AtlasWidth", "m_AtlasHeight", "m_Width", "m_Height", "m_CompleteImageSize" };
        string[] tableKeys = settings ? new[] { "preloadedAssets" } :
            new[] { "m_GlyphTable", "m_CharacterTable", "m_UsedGlyphRects", "m_FreeGlyphRects", "m_AtlasTextures" };
        var fields = new List<SafeField>();
        string[] lines = Encoding.UTF8.GetString(bytes).Replace("\r\n", "\n").Split('\n');
        string section = "";
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i] == "Texture2D:") section = "Texture2D.";
            else if (lines[i] == "MonoBehaviour:") section = "";
            Match match = Regex.Match(lines[i], "^  ([A-Za-z0-9_]+): ?(.*)$");
            if (!match.Success) continue;
            string key = match.Groups[1].Value, value = match.Groups[2].Value;
            if (scalarKeys.Contains(key)) fields.Add(new SafeField { name = section + key, value = value });
            else if (tableKeys.Contains(key))
            {
                var block = new List<string> { value };
                for (int j = i + 1; j < lines.Length && (lines[j].StartsWith("    ", StringComparison.Ordinal) || lines[j].StartsWith("  -", StringComparison.Ordinal)); j++)
                    block.Add(lines[j]);
                string content = string.Join("\n", block);
                fields.Add(new SafeField { name = section + key, value = settings ? content :
                    "entries=" + block.Count(l => l.StartsWith("  -", StringComparison.Ordinal)) + ";sha256=" + Hash(Encoding.UTF8.GetBytes(content)) });
            }
        }
        return fields.OrderBy(f => f.name, StringComparer.Ordinal).ToArray();
    }
    public static string ComputeFingerprint(Repository repository)
    {
        string canonical = repository.selection_policy + "\n" + repository.head + "\n" + repository.branch + "\n" +
            string.Join("", (repository.inputs ?? Array.Empty<Input>()).OrderBy(i => NormalizePath(i.path), StringComparer.Ordinal)
                .Select(i => NormalizePath(i.path) + "\0" + i.status + "\0" + i.sha256 + "\0" +
                    i.byte_count.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\0" + i.category + "\n"));
        return Hash(Encoding.UTF8.GetBytes(canonical));
    }
    private static string Git(string root, string arguments)
    {
        if (root.Contains("\"") || root.Contains("\n")) throw new InvalidOperationException("Unsafe repository path");
        var start = new ProcessStartInfo("git", "-c safe.directory=\"" + root.Replace('\\', '/') + "\" " + arguments)
        { WorkingDirectory = root, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        using (var process = Process.Start(start))
        {
            var error = process.StandardError.ReadToEndAsync();
            string result = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            if (process.ExitCode != 0) throw new InvalidOperationException("Source provenance Git command failed: " + error.Result);
            return result;
        }
    }
    public static Repository Capture(string root, bool server)
    {
        root = Path.GetFullPath(root);
        var statuses = new Dictionary<string, string>(StringComparer.Ordinal);
        string[] status = Git(root, "status --porcelain=v1 -z --untracked-files=all").Split('\0');
        for (int i = 0; i < status.Length; i++)
        {
            if (status[i].Length < 4) continue;
            string code = status[i].Substring(0, 2), path = NormalizePath(status[i].Substring(3));
            statuses[path] = code;
            if (code.Contains("R") || code.Contains("C")) i++;
        }
        var inputs = new List<Input>();
        foreach (string path in Git(root, "ls-files -z --cached --others --exclude-standard").Split('\0')
            .Where(p => p.Length > 0).Select(NormalizePath).Where(p => Included(p, server)).Distinct(StringComparer.Ordinal).OrderBy(p => p, StringComparer.Ordinal))
        {
            string full = Path.GetFullPath(Path.Combine(root, path));
            if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Source input escaped repository");
            if (File.Exists(full) && (File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0) throw new InvalidOperationException("Linked source input is not attestable: " + path);
            byte[] bytes = File.Exists(full) ? File.ReadAllBytes(full) : null;
            inputs.Add(new Input { path = path, sha256 = bytes == null ? "missing" : Hash(bytes), byte_count = bytes?.LongLength ?? -1,
                category = Category(path), safe_fields = SafeFields(path, bytes), status = statuses.TryGetValue(path, out string value) ? value : "  " });
        }
        var result = new Repository { head = Git(root, "rev-parse HEAD").Trim(), branch = Git(root, "branch --show-current").Trim(), inputs = inputs.ToArray() };
        result.dirty = result.inputs.Any(i => i.status != "  ");
        result.fingerprint = ComputeFingerprint(result);
        return result;
    }
    public static Manifest CapturePair(string mobileRoot) => new Manifest
    {
        mobile = Capture(mobileRoot, false),
        compatible_server = Capture(Path.Combine(mobileRoot, "..", "detection-server"), true)
    };
    public static void RequireUnchanged(Manifest expected, Manifest actual)
    {
        Diff diff = Compare(expected, actual, "verification", null);
        if (!diff.matches) throw new InvalidOperationException(FailureMessage(diff));
    }
    private static string FailureMessage(Diff diff) => "Relevant source changed or provenance is inconsistent at " + diff.stage +
        "; source-to-APK attestation rejected. Inputs: " + string.Join(", ", diff.changes.Select(c => c.repository + "/" + c.path)) +
        ". Anomalies: " + string.Join(", ", diff.anomalies);
    private static void CheckRepository(Repository repository, string label, List<string> anomalies)
    {
        if (repository == null) { anomalies.Add(label + ":missing_repository"); return; }
        if (repository.selection_policy != SelectionPolicy) anomalies.Add(label + ":selection_policy");
        if (repository.inputs == null) { anomalies.Add(label + ":missing_input_map"); return; }
        string[] paths;
        try { paths = repository.inputs.Select(i => NormalizePath(i.path)).ToArray(); }
        catch (Exception) { anomalies.Add(label + ":invalid_path"); return; }
        if (!paths.SequenceEqual(repository.inputs.Select(i => i.path))) anomalies.Add(label + ":path_normalization");
        if (!paths.SequenceEqual(paths.OrderBy(p => p, StringComparer.Ordinal))) anomalies.Add(label + ":input_order");
        if (paths.Distinct(StringComparer.Ordinal).Count() != paths.Length) anomalies.Add(label + ":duplicate_path");
        if (paths.Any(p => p == GeneratedIdentityPath || p == GeneratedIdentityPath + ".meta")) anomalies.Add(label + ":generated_identity_self_inclusion");
        if (repository.fingerprint != ComputeFingerprint(repository)) anomalies.Add(label + ":aggregate_hash_inconsistent");
    }
    public static Diff Compare(Manifest expected, Manifest actual, string stage, string operation)
    {
        var anomalies = new List<string>(); var changes = new List<InputChange>();
        if (expected == null || actual == null) throw new ArgumentNullException(expected == null ? nameof(expected) : nameof(actual));
        if (expected.schema_version != 2 || actual.schema_version != 2) anomalies.Add("manifest_schema");
        if (expected.selection_policy != SelectionPolicy || actual.selection_policy != SelectionPolicy || expected.selection_policy != actual.selection_policy)
            anomalies.Add("manifest_selection_policy");
        bool aggregateChanged = false;
        foreach (var pair in new[] { Tuple.Create("mobile", expected.mobile, actual.mobile), Tuple.Create("compatible_server", expected.compatible_server, actual.compatible_server) })
        {
            string repo = pair.Item1; Repository before = pair.Item2, after = pair.Item3;
            CheckRepository(before, "expected." + repo, anomalies); CheckRepository(after, "actual." + repo, anomalies);
            if (before == null || after == null) continue;
            if (before.selection_policy != after.selection_policy) anomalies.Add(repo + ":input_selection_policy_changed");
            if (before.head != after.head || before.branch != after.branch) anomalies.Add(repo + ":source_revision_changed");
            aggregateChanged |= before.fingerprint != after.fingerprint;
            var oldMap = (before.inputs ?? Array.Empty<Input>()).GroupBy(i => i.path, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            var newMap = (after.inputs ?? Array.Empty<Input>()).GroupBy(i => i.path, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            foreach (string path in oldMap.Keys.Union(newMap.Keys).OrderBy(p => p, StringComparer.Ordinal))
            {
                oldMap.TryGetValue(path, out Input oldInput); newMap.TryGetValue(path, out Input newInput);
                if (oldInput != null && newInput != null && oldInput.sha256 == newInput.sha256 && oldInput.byte_count == newInput.byte_count &&
                    oldInput.status == newInput.status && oldInput.category == newInput.category) continue;
                var oldFields = (oldInput?.safe_fields ?? Array.Empty<SafeField>()).GroupBy(f => f.name).ToDictionary(g => g.Key, g => g.First().value);
                var newFields = (newInput?.safe_fields ?? Array.Empty<SafeField>()).GroupBy(f => f.name).ToDictionary(g => g.Key, g => g.First().value);
                changes.Add(new InputChange { repository = repo, path = path, category = newInput?.category ?? oldInput?.category,
                    kind = oldInput == null ? "added" : newInput == null ? "removed" : "changed", expected_sha256 = oldInput?.sha256, actual_sha256 = newInput?.sha256,
                    expected_byte_count = oldInput?.byte_count ?? -1, actual_byte_count = newInput?.byte_count ?? -1,
                    expected_status = oldInput?.status, actual_status = newInput?.status, stage = stage, operation = operation,
                    fields = oldFields.Keys.Union(newFields.Keys).OrderBy(k => k, StringComparer.Ordinal).Select(k => new SafeFieldChange { name = k,
                        expected = oldFields.TryGetValue(k, out string oldValue) ? oldValue : null, actual = newFields.TryGetValue(k, out string newValue) ? newValue : null })
                        .Where(f => f.expected != f.actual).ToArray() });
            }
        }
        if (changes.Count == 0 && aggregateChanged) anomalies.Add("identical_input_maps_different_aggregate_hashes");
        return new Diff { stage = stage, operation = operation, matches = changes.Count == 0 && anomalies.Count == 0 && !aggregateChanged,
            identical_input_maps = changes.Count == 0, aggregate_hash_changed = aggregateChanged, changes = changes.ToArray(), anomalies = anomalies.Distinct().ToArray() };
    }
    public static Diff WriteComparison(string dir, string stage, Manifest expected, Manifest actual, string operation)
    {
        Diff diff = Compare(expected, actual, stage, operation);
        Directory.CreateDirectory(dir);
        string name = Regex.Replace(stage ?? "verification", "[^A-Za-z0-9_-]", "_");
        string prefix = Path.Combine(dir, name);
        for (int suffix = 1; File.Exists(prefix + ".diff.json"); suffix++) prefix = Path.Combine(dir, name + "-" + suffix);
        diff.expected_manifest_path = prefix + ".expected.sources.json";
        diff.actual_manifest_path = prefix + ".actual.sources.json";
        diff.diff_path = prefix + ".diff.json";
        var encoding = new UTF8Encoding(false);
        File.WriteAllText(diff.expected_manifest_path, JsonConvert.SerializeObject(expected, Formatting.Indented) + "\n", encoding);
        File.WriteAllText(diff.actual_manifest_path, JsonConvert.SerializeObject(actual, Formatting.Indented) + "\n", encoding);
        File.WriteAllText(diff.diff_path, JsonConvert.SerializeObject(diff, Formatting.Indented) + "\n", encoding);
        return diff;
    }
    public static void RequireUnchangedAt(Manifest expected, Manifest actual, string diagnosticDir, string stage, string operation)
    {
        Diff diff = WriteComparison(diagnosticDir, stage, expected, actual, operation);
        if (!diff.matches) throw new InvalidOperationException(FailureMessage(diff) + ". Evidence: " + diff.diff_path);
    }
}
