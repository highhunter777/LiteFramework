// Responsibility: Validates package metadata, dependency boundaries, cycles, and framework source placement.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace LiteFramework.Editor.Validation
{
    /// <summary>
    /// File-system-only architecture validator. It deliberately has no Unity API dependency,
    /// so the same engine can be exercised with temporary package trees in EditMode tests.
    /// </summary>
    public static class PackageArchitectureValidator
    {
        public static ValidationReport Validate(string packagesRoot, string assetsRoot)
        {
            ValidationReport report = new ValidationReport();
            if (string.IsNullOrWhiteSpace(packagesRoot) || !Directory.Exists(packagesRoot))
            {
                report.Error("Packages", "Packages 根目录不存在：" + packagesRoot);
                return report;
            }

            List<PackageInfo> packages = LoadPackages(packagesRoot, report);
            List<AssemblyInfo> assemblies = LoadAssemblies(packages, report);
            Dictionary<string, AssemblyInfo> byAssembly = BuildAssemblyIndex(assemblies, report);

            ResolveGuids(assemblies, report);
            ValidateLayerZero(packages, assemblies, byAssembly, report);
            ValidateFamilyDependencies(packages, assemblies, byAssembly, report);
            ValidateCycles(assemblies, byAssembly, report);
            ValidateAssets(assetsRoot, report);

            if (packages.Count > 0)
            {
                report.Pass("Packages", "已扫描 " + packages.Count + " 个 com.liteframework.* 包。");
            }

            return report;
        }

        private static List<PackageInfo> LoadPackages(string packagesRoot, ValidationReport report)
        {
            List<PackageInfo> packages = new List<PackageInfo>();
            string[] directories = Directory.GetDirectories(packagesRoot, "com.liteframework.*", SearchOption.TopDirectoryOnly);
            Array.Sort(directories, StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < directories.Length; i++)
            {
                string directory = directories[i];
                string packageJsonPath = Path.Combine(directory, "package.json");
                string relative = Relative(packagesRoot, packageJsonPath);
                if (!File.Exists(packageJsonPath))
                {
                    report.Error(relative, "缺少 package.json。");
                    continue;
                }

                try
                {
                    string json = File.ReadAllText(packageJsonPath);
                    if (!LooksLikeJsonObject(json))
                    {
                        report.Error(relative, "package.json 不是合法 JSON 对象。");
                        continue;
                    }
                    string name = JsonString(json, "name");
                    string version = JsonString(json, "version");
                    string displayName = JsonString(json, "displayName");
                    bool valid = true;
                    if (string.IsNullOrWhiteSpace(name))
                    {
                        report.Error(relative, "package.json 缺少 name。");
                        valid = false;
                    }
                    if (string.IsNullOrWhiteSpace(version))
                    {
                        report.Error(relative, "package.json 缺少 version。");
                        valid = false;
                    }
                    if (string.IsNullOrWhiteSpace(displayName))
                    {
                        report.Error(relative, "package.json 缺少 displayName。");
                        valid = false;
                    }
                    if (!string.Equals(Path.GetFileName(directory), name, StringComparison.Ordinal))
                    {
                        report.Error(relative, "包目录名与 package.json name 不一致：目录 " +
                            Path.GetFileName(directory) + ", name " + (name ?? "<空>") + "。");
                        valid = false;
                    }
                    if (!string.IsNullOrWhiteSpace(name) && name.IndexOf(".adapter.", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        report.Error(relative, "能力包名称必须采用扁平能力域格式，不得包含 .adapter.。");
                        valid = false;
                    }

                    if (valid)
                    {
                        packages.Add(new PackageInfo(name, directory, JsonObjectKeys(json, "dependencies")));
                        report.Pass(relative, "package.json 规范通过。");
                    }
                }
                catch (Exception exception)
                {
                    report.Error(relative, "package.json 解析失败：" + exception.Message);
                }
            }

            return packages;
        }

        private static List<AssemblyInfo> LoadAssemblies(List<PackageInfo> packages, ValidationReport report)
        {
            List<AssemblyInfo> assemblies = new List<AssemblyInfo>();
            for (int i = 0; i < packages.Count; i++)
            {
                PackageInfo package = packages[i];
                string[] files = Directory.GetFiles(package.Directory, "*.asmdef", SearchOption.AllDirectories);
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                for (int j = 0; j < files.Length; j++)
                {
                    string file = files[j];
                    try
                    {
                        string json = File.ReadAllText(file);
                        if (!LooksLikeJsonObject(json))
                        {
                            report.Error(file, "asmdef 不是合法 JSON 对象。");
                            continue;
                        }
                        string name = JsonString(json, "name");
                        if (string.IsNullOrWhiteSpace(name))
                        {
                            report.Error(file, "运行时 asmdef 缺少 name。");
                            continue;
                        }

                        assemblies.Add(new AssemblyInfo(
                            name,
                            package.Name,
                            file,
                            JsonBool(json, "noEngineReferences"),
                            JsonStringArray(json, "references"),
                            JsonStringArray(json, "precompiledReferences"),
                            IsEditorOrTest(json)));
                    }
                    catch (Exception exception)
                    {
                        report.Error(file, "asmdef 解析失败：" + exception.Message);
                    }
                }
            }

            return assemblies;
        }

        private static Dictionary<string, AssemblyInfo> BuildAssemblyIndex(
            List<AssemblyInfo> assemblies,
            ValidationReport report)
        {
            Dictionary<string, AssemblyInfo> result = new Dictionary<string, AssemblyInfo>(StringComparer.Ordinal);
            for (int i = 0; i < assemblies.Count; i++)
            {
                AssemblyInfo assembly = assemblies[i];
                if (result.ContainsKey(assembly.Name))
                {
                    report.Error(assembly.File, "程序集重名：" + assembly.Name + "。");
                    continue;
                }
                result.Add(assembly.Name, assembly);
            }
            return result;
        }

        private static void ResolveGuids(List<AssemblyInfo> assemblies, ValidationReport report)
        {
            var byGuid = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (AssemblyInfo assembly in assemblies)
            {
                string meta = assembly.File + ".meta";
                if (!File.Exists(meta)) continue;
                Match match = Regex.Match(File.ReadAllText(meta), @"^guid:\s*([a-fA-F0-9]{32})\s*$", RegexOptions.Multiline);
                if (!match.Success) continue;
                if (byGuid.ContainsKey(match.Groups[1].Value))
                    report.Error(meta, "程序集 GUID 重复。");
                else byGuid.Add(match.Groups[1].Value, assembly.Name);
            }
            foreach (AssemblyInfo assembly in assemblies)
            {
                for (int i = 0; i < assembly.References.Count; i++)
                {
                    string reference = assembly.References[i];
                    if (reference.StartsWith("GUID:", StringComparison.OrdinalIgnoreCase) &&
                        byGuid.TryGetValue(reference.Substring(5), out string name))
                        assembly.References[i] = name;
                }
            }
        }

        private static void ValidateLayerZero(List<PackageInfo> packages, List<AssemblyInfo> assemblies,
            Dictionary<string, AssemblyInfo> byAssembly, ValidationReport report)
        {
            string[] tiers = { "core", "contracts", "runtime", "unity" };
            string[] names = { "LiteFramework.Core", "LiteFramework.Contracts", "LiteFramework.Runtime", "LiteFramework.Unity" };
            for (int tier = 0; tier < tiers.Length; tier++)
            {
                bool unityHost = tier == tiers.Length - 1;
                string packageName = "com.liteframework." + tiers[tier];
                PackageInfo package = packages.Find(candidate => candidate.Name == packageName);
                if (package == null)
                {
                    if (!unityHost) report.Error(packageName, "缺少必需的 L0 包。");
                    continue;
                }

                int before = report.ErrorCount;
                foreach (string dependency in package.Dependencies)
                {
                    string prefix = "com.liteframework.";
                    int index = dependency.StartsWith(prefix, StringComparison.Ordinal)
                        ? Array.IndexOf(tiers, dependency.Substring(prefix.Length)) : -1;
                    if (index < 0 || index >= tier)
                        report.Error(packageName, "L0 包清单依赖超出允许范围：" + dependency + "。");
                }

                if (!byAssembly.TryGetValue(names[tier], out AssemblyInfo primary) ||
                    primary.PackageName != packageName || primary.EditorOrTest)
                    report.Error(packageName, "缺少运行时程序集 " + names[tier] + "。");

                foreach (AssemblyInfo assembly in assemblies)
                {
                    if (assembly.PackageName != packageName || assembly.EditorOrTest) continue;
                    if (!unityHost && !assembly.NoEngineReferences)
                        report.Error(assembly.File, "运行时 asmdef 必须设置 noEngineReferences: true。");
                    if (tier == 0 && assembly.References.Count != 0)
                        report.Error(assembly.File, "Core 运行时 asmdef 的 references 必须为空。");
                    foreach (string reference in assembly.References)
                    {
                        int index = Array.IndexOf(names, reference);
                        if (index >= 0 && index < tier) continue;
                        if (unityHost && !byAssembly.ContainsKey(reference) && IsUnityReference(reference)) continue;
                        report.Error(assembly.File, packageName + " 的引用超出允许范围：" + reference + "。");
                    }
                    foreach (string reference in assembly.PrecompiledReferences)
                    {
                        if (unityHost && reference.EndsWith(".dll", StringComparison.Ordinal) &&
                            IsUnityReference(Path.GetFileNameWithoutExtension(reference))) continue;
                        report.Error(assembly.File, "L0 运行时程序集不得引用预编译插件：" + reference + "。");
                    }
                }
                if (report.ErrorCount == before) report.Pass(packageName, "L0 依赖边界检查通过。");
            }
        }

        private static void ValidateFamilyDependencies(List<PackageInfo> packages, List<AssemblyInfo> assemblies,
            Dictionary<string, AssemblyInfo> byAssembly, ValidationReport report)
        {
            foreach (PackageInfo package in packages)
            {
                foreach (string dependency in package.Dependencies)
                    ValidateFamilyReference(package.Name, dependency, package.Name, report);
            }
            foreach (AssemblyInfo assembly in assemblies)
            {
                if (assembly.EditorOrTest) continue;
                if (assembly.PackageName == "com.liteframework.network.contracts" && !assembly.NoEngineReferences)
                    report.Error(assembly.File, "network.contracts 必须设置 noEngineReferences: true。");
                foreach (string reference in assembly.References)
                    if (byAssembly.TryGetValue(reference, out AssemblyInfo target))
                        ValidateFamilyReference(assembly.PackageName, target.PackageName, assembly.File, report);
            }
        }

        private static void ValidateFamilyReference(string source, string target, string scope, ValidationReport report)
        {
            if ((source == "com.liteframework.ui.mvp" && target == "com.liteframework.ui.mvvm") ||
                (source == "com.liteframework.ui.mvvm" && target == "com.liteframework.ui.mvp"))
                report.Error(scope, "ui.mvp 与 ui.mvvm 不得互相依赖。");
            if (source == "com.liteframework.network.contracts" &&
                (target == "com.liteframework.network.custom" || target == "com.liteframework.network.fishnet"))
                report.Error(scope, "network.contracts 不得依赖联机实现：" + target + "。");
        }

        private static void ValidateCycles(List<AssemblyInfo> assemblies, Dictionary<string, AssemblyInfo> byAssembly, ValidationReport report)
        {
            Dictionary<string, int> state = new Dictionary<string, int>(StringComparer.Ordinal);
            List<string> stack = new List<string>();
            HashSet<string> reported = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < assemblies.Count; i++)
            {
                if (!assemblies[i].EditorOrTest && !state.ContainsKey(assemblies[i].Name))
                {
                    Visit(assemblies[i].Name, byAssembly, state, stack, reported, report);
                }
            }
            if (reported.Count == 0)
            {
                report.Pass("Dependencies", "未发现 LiteFramework 运行时循环依赖。");
            }
        }

        private static void Visit(string name, Dictionary<string, AssemblyInfo> byAssembly, Dictionary<string, int> state,
            List<string> stack, HashSet<string> reported, ValidationReport report)
        {
            state[name] = 1;
            stack.Add(name);
            AssemblyInfo assembly = byAssembly[name];
            for (int i = 0; i < assembly.References.Count; i++)
            {
                string reference = assembly.References[i];
                AssemblyInfo target;
                if (!byAssembly.TryGetValue(reference, out target) || target.EditorOrTest)
                {
                    continue;
                }
                int targetState;
                state.TryGetValue(reference, out targetState);
                if (targetState == 0)
                {
                    Visit(reference, byAssembly, state, stack, reported, report);
                }
                else if (targetState == 1)
                {
                    int start = stack.IndexOf(reference);
                    List<string> cycle = stack.GetRange(start < 0 ? 0 : start, stack.Count - (start < 0 ? 0 : start));
                    cycle.Add(reference);
                    List<string> keyParts = new List<string>(cycle);
                    keyParts.Sort(StringComparer.Ordinal);
                    string key = string.Join("|", keyParts);
                    if (reported.Add(key))
                    {
                        report.Error(assembly.File, "循环引用：" + string.Join(" -> ", cycle));
                    }
                }
            }
            stack.RemoveAt(stack.Count - 1);
            state[name] = 2;
        }

        private static void ValidateAssets(string assetsRoot, ValidationReport report)
        {
            if (string.IsNullOrWhiteSpace(assetsRoot) || !Directory.Exists(assetsRoot))
            {
                return;
            }
            string[] files = Directory.GetFiles(assetsRoot, "*.asmdef", SearchOption.AllDirectories);
            for (int i = 0; i < files.Length; i++)
            {
                try
                {
                    string json = File.ReadAllText(files[i]);
                    string name = JsonString(json, "name");
                    if (name != null && name.StartsWith("LiteFramework.", StringComparison.Ordinal) && !IsEditorOrTest(json))
                    {
                        report.Error(files[i], "Assets/ 下禁止放置 LiteFramework.* 框架运行时 asmdef。");
                    }
                }
                catch (Exception exception)
                {
                    report.Error(files[i], "Assets asmdef 解析失败：" + exception.Message);
                }
            }
        }

        private static bool IsEditorOrTest(string json)
        {
            List<string> platforms = JsonStringArray(json, "includePlatforms");
            return platforms.Count == 1 && platforms[0] == "Editor";
        }

        private static bool IsUnityReference(string reference)
        {
            return reference == "UnityEngine" ||
                Regex.IsMatch(reference, @"^UnityEngine\.[A-Za-z0-9]+Module$", RegexOptions.CultureInvariant);
        }

        private static List<string> JsonObjectKeys(string json, string key)
        {
            var result = new List<string>();
            Match map = Regex.Match(json, "\"" + Regex.Escape(key) + "\"\\s*:\\s*\\{([^}]*)\\}");
            if (!map.Success) return result;
            foreach (Match entry in Regex.Matches(map.Groups[1].Value, "\"([^\"]+)\"\\s*:"))
                result.Add(entry.Groups[1].Value);
            return result;
        }

        private static string JsonString(string json, string key)
        {
            Match match = Regex.Match(json, "\\\"" + Regex.Escape(key) + "\\\"\\s*:\\s*\\\"((?:\\\\.|[^\\\"\\\\])*)\\\"", RegexOptions.CultureInvariant);
            return match.Success ? Regex.Unescape(match.Groups[1].Value) : null;
        }

        private static bool LooksLikeJsonObject(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return false;
            }

            string trimmed = json.Trim();
            if (!trimmed.StartsWith("{", StringComparison.Ordinal) || !trimmed.EndsWith("}", StringComparison.Ordinal))
            {
                return false;
            }

            int depth = 0;
            bool inString = false;
            bool escaped = false;
            for (int i = 0; i < trimmed.Length; i++)
            {
                char character = trimmed[i];
                if (escaped)
                {
                    escaped = false;
                    continue;
                }
                if (inString && character == '\\')
                {
                    escaped = true;
                    continue;
                }
                if (character == '\"')
                {
                    inString = !inString;
                    continue;
                }
                if (inString)
                {
                    continue;
                }
                if (character == '{')
                {
                    depth++;
                }
                else if (character == '}' && --depth < 0)
                {
                    return false;
                }
            }
            return !inString && !escaped && depth == 0;
        }

        private static bool JsonBool(string json, string key)
        {
            Match match = Regex.Match(json, "\\\"" + Regex.Escape(key) + "\\\"\\s*:\\s*(true|false)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            bool value;
            return match.Success && bool.TryParse(match.Groups[1].Value, out value) && value;
        }

        private static List<string> JsonStringArray(string json, string key)
        {
            List<string> result = new List<string>();
            Match match = Regex.Match(json, "\\\"" + Regex.Escape(key) + "\\\"\\s*:\\s*\\[([^]]*)\\]", RegexOptions.CultureInvariant | RegexOptions.Singleline);
            if (!match.Success)
            {
                return result;
            }
            MatchCollection values = Regex.Matches(match.Groups[1].Value, "\\\"((?:\\\\.|[^\\\"\\\\])*)\\\"", RegexOptions.CultureInvariant);
            for (int i = 0; i < values.Count; i++)
            {
                result.Add(Regex.Unescape(values[i].Groups[1].Value).Trim());
            }
            return result;
        }

        private static string Relative(string root, string path)
        {
            string normalizedRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string normalizedPath = Path.GetFullPath(path);
            if (normalizedPath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
            {
                return normalizedPath.Substring(normalizedRoot.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Replace('\\', '/');
            }
            return normalizedPath.Replace('\\', '/');
        }

        private sealed class PackageInfo
        {
            public PackageInfo(string name, string directory, List<string> dependencies)
            {
                Name = name;
                Directory = directory;
                Dependencies = dependencies;
            }
            public string Name { get; }
            public string Directory { get; }
            public List<string> Dependencies { get; }
        }

        private sealed class AssemblyInfo
        {
            public AssemblyInfo(string name, string packageName, string file, bool noEngineReferences,
                List<string> references, List<string> precompiledReferences, bool editorOrTest)
            {
                Name = name; PackageName = packageName; File = file; NoEngineReferences = noEngineReferences; References = references;
                PrecompiledReferences = precompiledReferences;
                EditorOrTest = editorOrTest;
            }
            public string Name { get; }
            public string PackageName { get; }
            public string File { get; }
            public bool NoEngineReferences { get; }
            public List<string> References { get; }
            public List<string> PrecompiledReferences { get; }
            public bool EditorOrTest { get; }
        }
    }
}
