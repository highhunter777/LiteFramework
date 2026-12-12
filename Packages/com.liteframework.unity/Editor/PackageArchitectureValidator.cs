using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Linq;

namespace LiteFramework.Editor.Validation
{
    /// <summary>
    /// 校验包依赖架构和源码布局。
    /// </summary>
    public static class PackageArchitectureValidator
    {
        private const string DotweenPackage = "com.liteframework.tween.dotween";
        private const string DotweenAssembly = "LiteFramework.Tween.Dotween";
        private const string DotweenLibrary = "DOTween.dll";
        private const string AudioPackagePrefix = "com.liteframework.audio.";
        private const string AudioAssemblyPrefix = "LiteFramework.Audio.";
        private const string UiPackagePrefix = "com.liteframework.ui.";
        private const string UiCoreDefine = "LITEFRAMEWORK_UI_CORE";
        private const string LocalizationPackagePrefix = "com.liteframework.localization.";
        private const string LocalizationAssemblyPrefix = "LiteFramework.Localization.";
        private const string ConfigPackagePrefix = "com.liteframework.config.";
        private const string ConfigAssemblyPrefix = "LiteFramework.Config.";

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
            ValidateInfrastructurePlugins(packages, assemblies, byAssembly, report);
            ValidateUiPlugins(packages, assemblies, byAssembly, report);
            ValidateNetworkPlugins(packages, assemblies, byAssembly, report);
            ValidateAudioPlugins(packages, assemblies, byAssembly, report);
            ValidateContentPlugins(packages, assemblies, byAssembly, report);
            ValidateInputAndEntityPlugins(packages, assemblies, byAssembly, report);
            ValidateBatchThreeBPlugins(packages, assemblies, byAssembly, report);
            ValidateDotweenPlugin(packages, assemblies, byAssembly, report);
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
                            JsonStringArray(json, "defineConstraints"),
                            HasVersionDefine(json, UiPackagePrefix + "core", UiCoreDefine),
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
            PackageInfo core = packages.Find(candidate => candidate.Name == "com.liteframework.core");
            PackageInfo unity = packages.Find(candidate => candidate.Name == "com.liteframework.unity");
            ValidateRequiredPackage(core, "com.liteframework.core", "LiteFramework.Core", report);
            ValidateRequiredPackage(unity, "com.liteframework.unity", "LiteFramework.Unity", report);

            if (core != null)
            {
                ValidateManifestDependencies(core, Array.Empty<string>(), report);
                ValidateRuntimeAssemblies(core, "LiteFramework.Core", byAssembly, assemblies, report,
                    requireNoEngineReferences: true, allowUnityReferences: false, allowedReferences: Array.Empty<string>());
            }
            if (unity != null)
            {
                ValidateManifestDependencies(unity, new[] { "com.liteframework.core" }, report);
                ValidateRuntimeAssemblies(unity, "LiteFramework.Unity", byAssembly, assemblies, report,
                    requireNoEngineReferences: false, allowUnityReferences: true, allowedReferences: new[] { "LiteFramework.Core" });
            }
        }

        private static void ValidateRequiredPackage(PackageInfo package, string packageName, string assemblyName, ValidationReport report)
        {
            if (package == null)
            {
                report.Error(packageName, "缺少必需的 L0 包。");
                return;
            }
            report.Pass(package.Name, "L0 包存在。");
        }

        private static void ValidateManifestDependencies(PackageInfo package, string[] allowed, ValidationReport report,
            string layer = "L0", bool allowUnityModules = false)
        {
            int before = report.ErrorCount;
            foreach (string dependency in package.Dependencies)
            {
                if (Array.IndexOf(allowed, dependency) < 0 &&
                    !(allowUnityModules && dependency.StartsWith("com.unity.modules.", StringComparison.Ordinal)))
                    report.Error(package.Name, layer + " 包清单依赖超出允许范围：" + dependency + "。");
            }
            if (report.ErrorCount == before)
                report.Pass(package.Name, layer + " 包清单依赖边界通过。");
        }

        private static void ValidateRuntimeAssemblies(PackageInfo package, string primaryAssembly,
            Dictionary<string, AssemblyInfo> byAssembly, List<AssemblyInfo> assemblies, ValidationReport report,
            bool requireNoEngineReferences, bool allowUnityReferences, string[] allowedReferences,
            string layer = "L0")
        {
            int before = report.ErrorCount;
            ValidateRuntimeAssemblyPresence(package.Name, primaryAssembly, byAssembly, report);
            foreach (AssemblyInfo assembly in assemblies)
            {
                if (assembly.PackageName != package.Name || assembly.EditorOrTest) continue;
                ValidateRuntimeReferences(assembly, byAssembly, report, requireNoEngineReferences,
                    allowUnityReferences, allowedReferences);
            }
            if (report.ErrorCount == before)
                report.Pass(package.Name, layer + " 依赖边界检查通过。");
        }

        private static void ValidateRuntimeAssemblyPresence(string packageName, string assemblyName,
            Dictionary<string, AssemblyInfo> byAssembly, ValidationReport report)
        {
            if (!byAssembly.TryGetValue(assemblyName, out AssemblyInfo assembly) ||
                assembly.PackageName != packageName || assembly.EditorOrTest)
                report.Error(packageName, "缺少运行时程序集 " + assemblyName + "。");
        }

        private static void ValidateRuntimeReferences(AssemblyInfo assembly,
            Dictionary<string, AssemblyInfo> byAssembly, ValidationReport report,
            bool requireNoEngineReferences, bool allowUnityReferences, string[] allowedReferences,
            bool builtInModulesOnly = false)
        {
            if (requireNoEngineReferences && !assembly.NoEngineReferences)
                report.Error(assembly.File, "运行时 asmdef 必须设置 noEngineReferences: true。");
            if (assembly.PackageName == "com.liteframework.core" && assembly.References.Count != 0)
                report.Error(assembly.File, "Core 运行时 asmdef 的 references 必须为空。");
            foreach (string reference in assembly.References)
            {
                if (Array.IndexOf(allowedReferences, reference) >= 0) continue;
                if (allowUnityReferences && !byAssembly.ContainsKey(reference) &&
                    (builtInModulesOnly ? IsUnityModule(reference) : IsUnityReference(reference))) continue;
                report.Error(assembly.File, assembly.PackageName + " 的引用超出允许范围：" + reference + "。");
            }
            foreach (string reference in assembly.PrecompiledReferences)
                report.Error(assembly.File, "运行时程序集不得引用预编译插件：" + reference + "。");
        }

        private static void ValidateInfrastructurePlugins(List<PackageInfo> packages, List<AssemblyInfo> assemblies,
            Dictionary<string, AssemblyInfo> byAssembly, ValidationReport report)
        {
            ValidatePlugin("com.liteframework.asset.yooasset", "LiteFramework.Asset.YooAsset",
                "com.tuyoogame.yooasset", "YooAsset", null);
            ValidatePlugin("com.liteframework.hotupdate.hybridclr", "LiteFramework.HotUpdate.HybridClr",
                "com.code-philosophy.hybridclr", "HybridCLR.Runtime", "HybridCLR.Editor");

            void ValidatePlugin(string name, string primary, string vendorPackage, string vendorRuntime, string vendorEditor)
            {
                PackageInfo package = packages.Find(candidate => candidate.Name == name);
                if (package == null) return;

                int before = report.ErrorCount;
                ValidateManifestDependencies(package, new[] { "com.liteframework.core", "com.liteframework.unity", vendorPackage },
                    report, "L1");
                if (!byAssembly.TryGetValue(primary, out var runtime) || runtime.PackageName != name || runtime.EditorOrTest)
                    report.Error(name, "缺少运行时程序集 " + primary + "。");

                foreach (AssemblyInfo assembly in assemblies)
                {
                    bool layerZero = assembly.PackageName == "com.liteframework.core" ||
                        assembly.PackageName == "com.liteframework.unity";
                    foreach (string reference in assembly.References)
                    {
                        byAssembly.TryGetValue(reference, out var target);
                        if (layerZero && assembly.EditorOrTest && target?.PackageName == name)
                            report.Error(assembly.File, "L0 程序集不得引用 L1：" + reference + "。");
                        if (assembly.PackageName != name) continue;
                        bool allowed = target?.PackageName == name || target?.PackageName == "com.liteframework.core" ||
                            target?.PackageName == "com.liteframework.unity" || (target == null &&
                                (reference == vendorRuntime || IsUnityReference(reference) ||
                                    (assembly.EditorOrTest && reference == vendorEditor)));
                        if (!allowed)
                            report.Error(assembly.File, "L1 程序集引用超出允许范围：" + reference + "。");
                    }

                    if (assembly.PackageName != name) continue;
                    foreach (string reference in assembly.PrecompiledReferences)
                        if (!(assembly.EditorOrTest && vendorEditor == "HybridCLR.Editor" && reference == "dnlib.dll"))
                            report.Error(assembly.File, "L1 预编译程序集引用超出允许范围：" + reference + "。");
                }

                if (report.ErrorCount == before) report.Pass(name, "L1 插件依赖边界检查通过。");
            }
        }

        private static void ValidateUiPlugins(List<PackageInfo> packages, List<AssemblyInfo> assemblies,
            Dictionary<string, AssemblyInfo> byAssembly, ValidationReport report)
        {
            string[] uiPackages = { "com.liteframework.ui.core", "com.liteframework.ui.ugui",
                "com.liteframework.ui.mvp", "com.liteframework.ui.mvvm" };
            foreach (AssemblyInfo assembly in assemblies)
            {
                if ((assembly.PackageName == "com.liteframework.core" || assembly.PackageName == "com.liteframework.unity") &&
                    assembly.References.Any(reference => byAssembly.TryGetValue(reference, out AssemblyInfo target) &&
                        target.PackageName.StartsWith("com.liteframework.ui.", StringComparison.Ordinal)))
                    report.Error(assembly.File, "L0 程序集不得引用任何 UI 插件。");
            }
            foreach (string packageName in uiPackages)
            {
                PackageInfo package = packages.Find(candidate => candidate.Name == packageName);
                if (package == null) continue;
                int before = report.ErrorCount;
                bool ugui = packageName == "com.liteframework.ui.ugui";
                string[] allowedPackages = ugui ? new[] { "com.liteframework.core", "com.liteframework.unity", "com.liteframework.ui.core", "com.unity.ugui", "com.unity.textmeshpro" } :
                    packageName == "com.liteframework.ui.core" ? new[] { "com.liteframework.core" } : new[] { "com.liteframework.core", "com.liteframework.ui.core" };
                ValidateManifestDependencies(package, allowedPackages, report, "UI");
                string assemblyName = packageName == "com.liteframework.ui.core" ? "LiteFramework.UI.Core" : packageName == "com.liteframework.ui.ugui" ? "LiteFramework.UI.Ugui" : packageName == "com.liteframework.ui.mvp" ? "LiteFramework.UI.Mvp" : "LiteFramework.UI.Mvvm";
                if (!byAssembly.TryGetValue(assemblyName, out AssemblyInfo primary) || primary.PackageName != packageName || primary.EditorOrTest)
                    report.Error(packageName, "缺少运行时程序集 " + assemblyName + "。");
                string[] allowedReferences = ugui ? new[] { "LiteFramework.Core", "LiteFramework.Unity", "LiteFramework.UI.Core" } : packageName == "com.liteframework.ui.core" ? new[] { "LiteFramework.Core" } : new[] { "LiteFramework.Core", "LiteFramework.UI.Core" };
                foreach (AssemblyInfo assembly in assemblies)
                {
                    if (assembly.PackageName != packageName) continue;
                    if (!ugui && !assembly.EditorOrTest && !assembly.NoEngineReferences) report.Error(assembly.File, "UI 纯 C# 运行时 asmdef 必须设置 noEngineReferences: true。");
                    foreach (string reference in assembly.References)
                    {
                        bool samePackage = byAssembly.TryGetValue(reference, out AssemblyInfo target) && target.PackageName == packageName;
                        if (!samePackage && Array.IndexOf(allowedReferences, reference) < 0 && !(ugui && IsUnityReference(reference))) report.Error(assembly.File, "UI 程序集引用超出允许范围：" + reference + "。");
                    }
                }
                if (report.ErrorCount == before) report.Pass(packageName, "UI 插件依赖边界检查通过。");
            }
        }

        private static void ValidateAudioPlugins(List<PackageInfo> packages, List<AssemblyInfo> assemblies,
            Dictionary<string, AssemblyInfo> byAssembly, ValidationReport report)
        {
            const string corePackage = AudioPackagePrefix + "core";
            const string unityPackage = AudioPackagePrefix + "unity";
            const string coreAssembly = AudioAssemblyPrefix + "Core";
            const string unityAssembly = AudioAssemblyPrefix + "Unity";
            const string bridgeAssembly = AudioAssemblyPrefix + "UiBridge";
            const string layer = "音频";

            PackageInfo core = packages.Find(candidate => candidate.Name == corePackage);
            if (core != null)
            {
                ValidateManifestDependencies(core, new[] { "com.liteframework.core" }, report, layer);
                ValidateRuntimeAssemblies(core, coreAssembly, byAssembly, assemblies, report,
                    requireNoEngineReferences: true, allowUnityReferences: false,
                    allowedReferences: new[] { "LiteFramework.Core" }, layer: layer);
            }

            PackageInfo unity = packages.Find(candidate => candidate.Name == unityPackage);
            if (unity != null)
            {
                int before = report.ErrorCount;
                ValidateManifestDependencies(unity, new[] { "com.liteframework.core", "com.liteframework.unity", corePackage },
                    report, layer);
                ValidateRuntimeAssemblyPresence(unityPackage, unityAssembly, byAssembly, report);
                ValidateRuntimeAssemblyPresence(unityPackage, bridgeAssembly, byAssembly, report);
                string[] backendReferences = { "LiteFramework.Core", "LiteFramework.Unity", coreAssembly };
                string[] bridgeReferences = { "LiteFramework.Core", coreAssembly, "LiteFramework.UI.Core" };
                foreach (AssemblyInfo assembly in assemblies)
                {
                    if (assembly.PackageName != unityPackage || assembly.EditorOrTest) continue;
                    bool bridge = assembly.Name == bridgeAssembly;
                    ValidateRuntimeReferences(assembly, byAssembly, report, requireNoEngineReferences: bridge,
                        allowUnityReferences: !bridge, allowedReferences: bridge ? bridgeReferences : backendReferences,
                        builtInModulesOnly: true);
                    if (bridge && (!assembly.HasUiCoreVersionDefine || !assembly.DefineConstraints.Contains(UiCoreDefine)))
                        report.Error(assembly.File, "音频 UI 桥接必须由 UI 核心包版本定义及对应的编译约束启用。");
                }
                if (report.ErrorCount == before) report.Pass(unity.Name, "音频依赖边界检查通过。");
            }

            foreach (PackageInfo package in packages)
                if (IsAudioUpstream(package.Name) && package.Dependencies.Any(IsAudioPackage))
                    report.Error(package.Name, "该包不得反向依赖音频插件。");

            foreach (AssemblyInfo assembly in assemblies)
            {
                if (!IsAudioUpstream(assembly.PackageName)) continue;
                if (assembly.References.Any(reference => reference.StartsWith(AudioAssemblyPrefix, StringComparison.Ordinal) ||
                        byAssembly.TryGetValue(reference, out AssemblyInfo target) && IsAudioPackage(target.PackageName)) ||
                    assembly.PrecompiledReferences.Any(reference => reference.StartsWith(AudioAssemblyPrefix, StringComparison.Ordinal)))
                    report.Error(assembly.File, "该程序集不得反向依赖音频插件。");
            }
        }

        private static bool IsAudioPackage(string name) => name.StartsWith(AudioPackagePrefix, StringComparison.Ordinal);

        private static bool IsAudioUpstream(string name) =>
            name == "com.liteframework.core" || name == "com.liteframework.unity" ||
            name.StartsWith(UiPackagePrefix, StringComparison.Ordinal);

        private static void ValidateContentPlugins(List<PackageInfo> packages, List<AssemblyInfo> assemblies,
            Dictionary<string, AssemblyInfo> byAssembly, ValidationReport report)
        {
            const string localizationCorePackage = LocalizationPackagePrefix + "core";
            const string localizationCoreAssembly = LocalizationAssemblyPrefix + "Core";
            ValidatePlugin(localizationCorePackage, localizationCoreAssembly,
                new[] { "com.liteframework.core" }, new[] { "LiteFramework.Core" }, pure: true);
            ValidatePlugin(LocalizationPackagePrefix + "unity", LocalizationAssemblyPrefix + "Unity",
                new[] { "com.liteframework.core", "com.liteframework.unity", localizationCorePackage, "com.unity.textmeshpro" },
                new[] { "LiteFramework.Core", "LiteFramework.Unity", localizationCoreAssembly, "Unity.TextMeshPro" }, pure: false);
            ValidatePlugin(ConfigPackagePrefix + "luban", ConfigAssemblyPrefix + "Luban",
                new[] { "com.liteframework.core", "com.liteframework.unity", "com.liteframework.config.core", "com.code-philosophy.luban" },
                new[] { "LiteFramework.Core", "LiteFramework.Config.Core", "LiteFramework.Unity", "Luban.Runtime" }, pure: false);
            ValidatePlugin(ConfigPackagePrefix + "core", ConfigAssemblyPrefix + "Core",
                new[] { "com.liteframework.core" }, new[] { "LiteFramework.Core" }, pure: true);

            foreach (AssemblyInfo assembly in assemblies)
            {
                if (assembly.PackageName != "com.liteframework.core" && assembly.PackageName != "com.liteframework.unity")
                    continue;
                if (assembly.References.Any(reference => IsContentAssembly(reference) ||
                        byAssembly.TryGetValue(reference, out AssemblyInfo target) &&
                        (target.PackageName.StartsWith(LocalizationPackagePrefix, StringComparison.Ordinal) ||
                         target.PackageName.StartsWith(ConfigPackagePrefix, StringComparison.Ordinal))) ||
                    assembly.PrecompiledReferences.Any(IsContentAssembly))
                    report.Error(assembly.File, "L0 程序集不得反向依赖本地化或配置表插件。");
            }

            void ValidatePlugin(string name, string primaryAssembly, string[] dependencies, string[] references, bool pure)
            {
                PackageInfo package = packages.Find(candidate => candidate.Name == name);
                if (package == null) return;

                const string layer = "L1 内容";
                int before = report.ErrorCount;
                ValidateManifestDependencies(package, dependencies, report, layer, allowUnityModules: !pure);
                ValidateRuntimeAssemblyPresence(package.Name, primaryAssembly, byAssembly, report);
                foreach (AssemblyInfo assembly in assemblies)
                {
                    if (assembly.PackageName != name) continue;
                    string[] allowed = assembly.EditorOrTest
                        ? references.Concat(assemblies.Where(candidate => candidate.PackageName == name)
                            .Select(candidate => candidate.Name)).ToArray()
                        : references;
                    ValidateRuntimeReferences(assembly, byAssembly, report, requireNoEngineReferences: pure && !assembly.EditorOrTest,
                        allowUnityReferences: !pure, allowedReferences: allowed, builtInModulesOnly: true);
                }
                if (report.ErrorCount == before) report.Pass(name, "L1 内容插件依赖边界检查通过。");
            }
        }

        private static void ValidateInputAndEntityPlugins(List<PackageInfo> packages, List<AssemblyInfo> assemblies,
            Dictionary<string, AssemblyInfo> byAssembly, ValidationReport report)
        {
            const string corePackage = "com.liteframework.core";
            const string unityPackage = "com.liteframework.unity";
            const string core = "LiteFramework.Core";
            const string unity = "LiteFramework.Unity";
            const string inputCorePackage = "com.liteframework.input.core";
            const string inputCore = "LiteFramework.Input.Core";
            const string entityCorePackage = "com.liteframework.entity.core";
            const string entityCore = "LiteFramework.Entity.Core";
            const string inputSystem = "Unity.InputSystem";
            const string bridge = "LiteFramework.Input.UiBridge";

            ValidatePlugin(inputCorePackage, inputCore, new[] { corePackage }, new[] { core }, pure: true);
            ValidatePlugin("com.liteframework.input.inputsystem", "LiteFramework.Input.InputSystem",
                new[] { corePackage, unityPackage, inputCorePackage, "com.unity.inputsystem" },
                new[] { core, unity, inputCore, inputSystem }, uiBridge: true);
            ValidatePlugin(entityCorePackage, entityCore, new[] { corePackage }, new[] { core }, pure: true);
            ValidatePlugin("com.liteframework.entity.unity", "LiteFramework.Entity.Unity",
                new[] { corePackage, unityPackage, entityCorePackage }, new[] { core, unity, entityCore },
                allowUnityModules: true);

            foreach (AssemblyInfo assembly in assemblies)
            {
                if (assembly.PackageName != corePackage && assembly.PackageName != unityPackage) continue;
                if (assembly.References.Any(reference =>
                        reference.StartsWith("LiteFramework.Input.", StringComparison.Ordinal) ||
                        reference.StartsWith("LiteFramework.Entity.", StringComparison.Ordinal) ||
                        byAssembly.TryGetValue(reference, out AssemblyInfo target) &&
                        (target.PackageName.StartsWith("com.liteframework.input.", StringComparison.Ordinal) ||
                         target.PackageName.StartsWith("com.liteframework.entity.", StringComparison.Ordinal))) ||
                    assembly.PrecompiledReferences.Any(reference =>
                        reference.StartsWith("LiteFramework.Input.", StringComparison.Ordinal) ||
                        reference.StartsWith("LiteFramework.Entity.", StringComparison.Ordinal)))
                    report.Error(assembly.File, "L0 程序集不得反向依赖输入或实体插件。");
            }

            void ValidatePlugin(string name, string primary, string[] dependencies, string[] references,
                bool pure = false, bool allowUnityModules = false, bool uiBridge = false)
            {
                PackageInfo package = packages.Find(candidate => candidate.Name == name);
                if (package == null) return;

                const string scope = "输入与实体";
                int before = report.ErrorCount;
                ValidateManifestDependencies(package, dependencies, report, scope, allowUnityModules);
                ValidateRuntimeAssemblyPresence(name, primary, byAssembly, report);
                if (uiBridge) ValidateRuntimeAssemblyPresence(name, bridge, byAssembly, report);
                foreach (AssemblyInfo assembly in assemblies)
                {
                    if (assembly.PackageName != name || assembly.EditorOrTest || assembly.Name == "LiteFramework.Async.UniTask.UiBridge") continue;
                    bool isBridge = uiBridge && assembly.Name == bridge;
                    ValidateRuntimeReferences(assembly, byAssembly, report, pure, allowUnityModules,
                        isBridge ? new[] { core, inputCore, "LiteFramework.UI.Core", inputSystem } : references,
                        builtInModulesOnly: true);
                    if (isBridge && (!assembly.HasUiCoreVersionDefine || !assembly.DefineConstraints.Contains(UiCoreDefine)))
                        report.Error(assembly.File, "输入 UI 桥接必须由 UI 核心包版本定义及对应的编译约束启用。");
                }
                if (report.ErrorCount == before) report.Pass(name, "输入与实体插件依赖边界检查通过。");
            }
        }

        private static bool IsContentAssembly(string reference) =>
            reference.StartsWith(LocalizationAssemblyPrefix, StringComparison.Ordinal) ||
            reference.StartsWith(ConfigAssemblyPrefix, StringComparison.Ordinal);

        private static void ValidateBatchThreeBPlugins(List<PackageInfo> packages, List<AssemblyInfo> assemblies,
            Dictionary<string, AssemblyInfo> byAssembly, ValidationReport report)
        {
            ValidatePlugin("com.liteframework.async.unitask", "LiteFramework.Async.UniTask",
                new[] { "com.liteframework.core", "com.cysharp.unitask" },
                new[] { "LiteFramework.Core", "UniTask" }, allowUnityModules: true);
            ValidatePlugin("com.liteframework.serialization.newtonsoft", "LiteFramework.Serialization.Newtonsoft",
                new[] { "com.liteframework.core", "com.unity.nuget.newtonsoft-json" },
                new[] { "LiteFramework.Core", "Unity.Newtonsoft.Json" }, allowUnityModules: true);
            ValidatePlugin("com.liteframework.vfx.unity", "LiteFramework.Vfx.Unity",
                new[] { "com.liteframework.core", "com.liteframework.unity", "com.liteframework.entity.unity" },
                new[] { "LiteFramework.Core", "LiteFramework.Unity", "LiteFramework.Entity.Unity" }, allowUnityModules: true);

            PackageInfo asyncPackage = packages.Find(candidate => candidate.Name == "com.liteframework.async.unitask");
            if (asyncPackage == null) return;
            int before = report.ErrorCount;
            ValidateRuntimeAssemblyPresence(asyncPackage.Name, "LiteFramework.Async.UniTask.UiBridge", byAssembly, report);
            foreach (AssemblyInfo assembly in assemblies)
            {
                if (assembly.PackageName != asyncPackage.Name || assembly.EditorOrTest || assembly.Name != "LiteFramework.Async.UniTask.UiBridge") continue;
                ValidateRuntimeReferences(assembly, byAssembly, report, requireNoEngineReferences: true,
                    allowUnityReferences: false, allowedReferences: new[] { "LiteFramework.Async.UniTask", "LiteFramework.UI.Core", "UniTask" });
                if (!assembly.HasUiCoreVersionDefine || !assembly.DefineConstraints.Contains(UiCoreDefine))
                    report.Error(assembly.File, "UniTask UI 桥接必须由 UI 核心包版本定义及对应的编译约束启用。");
            }
            if (report.ErrorCount == before) report.Pass(asyncPackage.Name, "UniTask UI 桥接依赖门控通过。");

            void ValidatePlugin(string name, string primary, string[] dependencies, string[] references, bool allowUnityModules)
            {
                PackageInfo package = packages.Find(candidate => candidate.Name == name);
                if (package == null) return;
                int initialErrors = report.ErrorCount;
                ValidateManifestDependencies(package, dependencies, report, "L1", allowUnityModules);
                ValidateRuntimeAssemblyPresence(name, primary, byAssembly, report);
                foreach (AssemblyInfo assembly in assemblies)
                {
                    if (assembly.PackageName != name || assembly.EditorOrTest || assembly.Name == "LiteFramework.Async.UniTask.UiBridge") continue;
                    ValidateRuntimeReferences(assembly, byAssembly, report, requireNoEngineReferences: false,
                        allowUnityReferences: allowUnityModules, allowedReferences: references, builtInModulesOnly: allowUnityModules);
                }
                if (report.ErrorCount == initialErrors) report.Pass(name, "Batch 3B 插件依赖边界通过。");
            }
        }

        private static void ValidateDotweenPlugin(List<PackageInfo> packages, List<AssemblyInfo> assemblies,
            Dictionary<string, AssemblyInfo> byAssembly, ValidationReport report)
        {
            PackageInfo package = packages.Find(candidate => candidate.Name == DotweenPackage);
            if (package == null) return;

            int before = report.ErrorCount;
            ValidateManifestDependencies(package, new[] { "com.liteframework.core", "com.liteframework.unity",
                "com.liteframework.ui.core", "com.demigiant.dotween", "com.unity.ugui" }, report, "DOTween");
            if (!byAssembly.TryGetValue(DotweenAssembly, out AssemblyInfo runtime) ||
                runtime.PackageName != DotweenPackage || runtime.EditorOrTest)
                report.Error(DotweenPackage, "缺少运行时程序集 " + DotweenAssembly + "。");

            string[] allowed = { "LiteFramework.Core", "LiteFramework.Unity", "LiteFramework.UI.Core",
                "DOTween.Modules", "UnityEngine.UI" };
            foreach (AssemblyInfo assembly in assemblies)
            {
                if (assembly.PackageName != DotweenPackage) continue;
                foreach (string reference in assembly.References)
                {
                    bool samePackage = byAssembly.TryGetValue(reference, out AssemblyInfo target) &&
                        target.PackageName == DotweenPackage;
                    bool uguiIntegrationTest = assembly.Name == DotweenAssembly + ".PlayModeTests" &&
                        assembly.EditorOrTest && reference == "LiteFramework.UI.Ugui";
                    if (!samePackage && !uguiIntegrationTest && Array.IndexOf(allowed, reference) < 0)
                        report.Error(assembly.File, "DOTween 程序集引用超出允许范围：" + reference + "。");
                }

                foreach (string reference in assembly.PrecompiledReferences)
                    if (reference != DotweenLibrary)
                        report.Error(assembly.File, "DOTween 预编译程序集引用超出允许范围：" + reference + "。");
            }

            if (report.ErrorCount == before) report.Pass(DotweenPackage, "DOTween 插件依赖边界检查通过。");
        }

        private static void ValidateNetworkPlugins(List<PackageInfo> packages, List<AssemblyInfo> assemblies,
            Dictionary<string, AssemblyInfo> byAssembly, ValidationReport report)
        {
            const string core = "com.liteframework.core";
            const string contracts = "com.liteframework.network.contracts";
            const string coreAssembly = "LiteFramework.Core";
            const string contractsAssembly = "LiteFramework.Network.Contracts";

            Validate(contracts, contractsAssembly, new[] { core }, new[] { coreAssembly });
            Validate("com.liteframework.network.custom", "LiteFramework.Network.Custom",
                new[] { core, contracts }, new[] { coreAssembly, contractsAssembly });

            void Validate(string name, string primary, string[] dependencies, string[] references)
            {
                PackageInfo package = packages.Find(candidate => candidate.Name == name);
                if (package == null) return;
                ValidateManifestDependencies(package, dependencies, report, layer: "L2");
                ValidateRuntimeAssemblies(package, primary, byAssembly, assemblies, report,
                    requireNoEngineReferences: true, allowUnityReferences: false, allowedReferences: references, layer: "L2");
            }
        }

        private static void ValidateFamilyDependencies(List<PackageInfo> packages, List<AssemblyInfo> assemblies,
            Dictionary<string, AssemblyInfo> byAssembly, ValidationReport report)
        {
            foreach (PackageInfo package in packages)
            {
                foreach (string dependency in package.Dependencies)
                {
                    if (dependency == DotweenPackage && IsDotweenUpstream(package.Name))
                        report.Error(package.Name, "该包不得反向依赖 DOTween 插件。");
                    ValidateFamilyReference(package.Name, dependency, package.Name, report);
                }
            }
            foreach (AssemblyInfo assembly in assemblies)
            {
                if (IsDotweenUpstream(assembly.PackageName))
                {
                    if (assembly.References.Any(reference => reference == DotweenAssembly ||
                            byAssembly.TryGetValue(reference, out AssemblyInfo target) && target.PackageName == DotweenPackage))
                        report.Error(assembly.File, "该程序集不得反向依赖 DOTween 插件。");
                    if (assembly.PrecompiledReferences.Contains(DotweenLibrary))
                        report.Error(assembly.File, "该程序集不得直接引用 DOTween.dll。");
                }

                if (assembly.EditorOrTest) continue;
                foreach (string reference in assembly.References)
                    if (byAssembly.TryGetValue(reference, out AssemblyInfo target))
                        ValidateFamilyReference(assembly.PackageName, target.PackageName, assembly.File, report);
            }
        }

        private static bool IsDotweenUpstream(string packageName) =>
            packageName == "com.liteframework.core" || packageName == "com.liteframework.unity" ||
            packageName == "com.liteframework.ui.core" || packageName == "com.liteframework.ui.ugui" ||
            packageName == "com.liteframework.ui.mvp" || packageName == "com.liteframework.ui.mvvm";

        private static void ValidateFamilyReference(string source, string target, string scope, ValidationReport report)
        {
            if ((source == "com.liteframework.ui.mvp" && target == "com.liteframework.ui.mvvm") ||
                (source == "com.liteframework.ui.mvvm" && target == "com.liteframework.ui.mvp"))
                report.Error(scope, "ui.mvp 与 ui.mvvm 不得互相依赖。");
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
            if (platforms.Count == 1 && platforms[0] == "Editor") return true;
            return JsonStringArray(json, "optionalUnityReferences").Contains("TestAssemblies");
        }

        private static bool HasVersionDefine(string json, string package, string define)
        {
            Match array = Regex.Match(json, "\\\"versionDefines\\\"\\s*:\\s*\\[([^\\]]*)\\]");
            if (!array.Success) return false;
            foreach (Match entry in Regex.Matches(array.Groups[1].Value, @"\{[^}]*\}"))
                if (JsonString(entry.Value, "name") == package && JsonString(entry.Value, "define") == define)
                    return true;
            return false;
        }

        private static bool IsUnityReference(string reference) =>
            reference == "UnityEngine.UI" || reference == "Unity.TextMeshPro" || IsUnityModule(reference);

        private static bool IsUnityModule(string reference) => reference == "UnityEngine" ||
            Regex.IsMatch(reference, @"^UnityEngine\.[A-Za-z0-9]+Module$", RegexOptions.CultureInvariant);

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

        /// <summary>
        /// 记录包的名称、目录与依赖。
        /// </summary>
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

        /// <summary>
        /// 记录程序集定义的归属、引用与平台设置。
        /// </summary>
        private sealed class AssemblyInfo
        {
            public AssemblyInfo(string name, string packageName, string file, bool noEngineReferences,
                List<string> references, List<string> precompiledReferences, List<string> defineConstraints,
                bool hasUiCoreVersionDefine, bool editorOrTest)
            {
                Name = name; PackageName = packageName; File = file; NoEngineReferences = noEngineReferences; References = references;
                PrecompiledReferences = precompiledReferences;
                DefineConstraints = defineConstraints;
                HasUiCoreVersionDefine = hasUiCoreVersionDefine;
                EditorOrTest = editorOrTest;
            }
            public string Name { get; }
            public string PackageName { get; }
            public string File { get; }
            public bool NoEngineReferences { get; }
            public List<string> References { get; }
            public List<string> PrecompiledReferences { get; }
            public List<string> DefineConstraints { get; }
            public bool HasUiCoreVersionDefine { get; }
            public bool EditorOrTest { get; }
        }
    }
}
