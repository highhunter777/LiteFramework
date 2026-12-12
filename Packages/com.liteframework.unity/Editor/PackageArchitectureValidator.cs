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
        private const string CorePackage = "com.liteframework.core";
        private const string UnityPackage = "com.liteframework.unity";
        private const string CoreAssembly = "LiteFramework.Core";
        private const string UnityAssembly = "LiteFramework.Unity";
        private const string AudioPackage = "com.liteframework.audio";
        private const string AudioAssemblyPrefix = "LiteFramework.Audio.";
        private const string UiPackage = "com.liteframework.ui";
        private const string UiCoreAssembly = "LiteFramework.UI.Core";
        private const string UiCoreDefine = "LITEFRAMEWORK_UI_CORE";
        private const string LocalizationPackage = "com.liteframework.localization";
        private const string LocalizationAssemblyPrefix = "LiteFramework.Localization.";
        private const string ConfigPackage = "com.liteframework.config";
        private const string ConfigAssemblyPrefix = "LiteFramework.Config.";
        private const string InputPackage = "com.liteframework.input";
        private const string InputAssemblyPrefix = "LiteFramework.Input.";
        private const string EntityPackage = "com.liteframework.entity";
        private const string EntityAssemblyPrefix = "LiteFramework.Entity.";
        private const string VfxAssembly = "LiteFramework.Vfx.Unity";
        private const string GasPackage = "com.liteframework.gameplay.gas";
        private const string GasPrefix = "LiteFramework.Gameplay.Gas.";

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
            ValidateCapabilityPackages(packages, assemblies, byAssembly, report);
            ValidateUpstreamDependencies(packages, assemblies, byAssembly, report);
            ValidateBatchThreeBPlugins(packages, assemblies, byAssembly, report);
            ValidateGasPackage(packages, assemblies, byAssembly, report);
            ValidateDotweenPlugin(packages, assemblies, byAssembly, report);
            ValidateFamilyDependencies(packages, assemblies, byAssembly, report);
            ValidatePureRuntimeAssemblies(assemblies, report);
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
                            json,
                            Regex.IsMatch(json, "\"references\"\\s*:\\s*\\[\\s*\\]"),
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
            PackageInfo core = packages.Find(candidate => candidate.Name == CorePackage);
            PackageInfo unity = packages.Find(candidate => candidate.Name == UnityPackage);
            ValidateRequiredPackage(core, CorePackage, report);
            ValidateRequiredPackage(unity, UnityPackage, report);

            if (core != null)
            {
                ValidateManifestDependencies(core, Array.Empty<string>(), report);
                ValidateRuntimeAssemblies(core, CoreAssembly, byAssembly, assemblies, report,
                    allowUnityReferences: false, allowedReferences: Array.Empty<string>());
            }
            if (unity != null)
            {
                ValidateManifestDependencies(unity, new[] { CorePackage }, report);
                ValidateRuntimeAssemblies(unity, UnityAssembly, byAssembly, assemblies, report,
                    allowUnityReferences: true, allowedReferences: new[] { CoreAssembly });
            }
        }

        private static void ValidateRequiredPackage(PackageInfo package, string packageName, ValidationReport report)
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
            bool allowUnityReferences, string[] allowedReferences,
            string layer = "L0")
        {
            int before = report.ErrorCount;
            ValidateRuntimeAssemblyPresence(package.Name, primaryAssembly, byAssembly, report);
            foreach (AssemblyInfo assembly in assemblies)
            {
                if (assembly.PackageName != package.Name || assembly.EditorOrTest) continue;
                ValidateRuntimeReferences(assembly, byAssembly, report, allowUnityReferences, allowedReferences);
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
            bool allowUnityReferences, string[] allowedReferences,
            bool builtInModulesOnly = false)
        {
            if (assembly.PackageName == CorePackage && !assembly.HasEmptyReferences)
                report.Error(assembly.File, "Core 运行时 asmdef 的 references 必须为空。");
            foreach (string reference in assembly.References)
            {
                if (Array.IndexOf(allowedReferences, reference) >= 0) continue;
                if (assembly.PackageName == GasPackage && assembly.Name == GasPrefix + "CueBridge" &&
                    !byAssembly.ContainsKey(reference) &&
                    (reference == VfxAssembly || reference == AudioAssemblyPrefix + "Core")) continue;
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
                "com.tuyoogame.yooasset", "YooAsset", "YooAsset.Editor");
            ValidatePlugin("com.liteframework.hotupdate.hybridclr", "LiteFramework.HotUpdate.HybridClr",
                "com.code-philosophy.hybridclr", "HybridCLR.Runtime", "HybridCLR.Editor");

            void ValidatePlugin(string name, string primary, string vendorPackage, string vendorRuntime, string vendorEditor)
            {
                PackageInfo package = packages.Find(candidate => candidate.Name == name);
                if (package == null) return;

                int before = report.ErrorCount;
                ValidateManifestDependencies(package, new[] { CorePackage, UnityPackage, vendorPackage },
                    report, "L1");
                if (!byAssembly.TryGetValue(primary, out var runtime) || runtime.PackageName != name || runtime.EditorOrTest)
                    report.Error(name, "缺少运行时程序集 " + primary + "。");

                foreach (AssemblyInfo assembly in assemblies)
                {
                    bool layerZero = assembly.PackageName == CorePackage ||
                        assembly.PackageName == UnityPackage;
                    foreach (string reference in assembly.References)
                    {
                        byAssembly.TryGetValue(reference, out var target);
                        if (layerZero && assembly.EditorOrTest && target?.PackageName == name)
                            report.Error(assembly.File, "L0 程序集不得引用 L1：" + reference + "。");
                        if (assembly.PackageName != name) continue;
                        bool allowed = target?.PackageName == name || target?.PackageName == CorePackage ||
                            target?.PackageName == UnityPackage || (target == null &&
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

        private static void ValidateCapabilityPackages(List<PackageInfo> packages, List<AssemblyInfo> assemblies,
            Dictionary<string, AssemblyInfo> byAssembly, ValidationReport report)
        {
            const string audioCore = AudioAssemblyPrefix + "Core";
            const string localizationCore = LocalizationAssemblyPrefix + "Core";
            const string configCore = ConfigAssemblyPrefix + "Core";
            const string inputCore = InputAssemblyPrefix + "Core";
            const string entityCore = EntityAssemblyPrefix + "Core";
            const string entityUnity = EntityAssemblyPrefix + "Unity";
            const string networkContracts = "LiteFramework.Network.Contracts";
            const string textMeshPro = "Unity.TextMeshPro";
            const string inputSystem = "Unity.InputSystem";

            ValidatePackage(AudioPackage, "音频", new[] { CorePackage, UnityPackage },
                new RuntimeAssemblyRule(audioCore, new[] { CoreAssembly }),
                new RuntimeAssemblyRule(AudioAssemblyPrefix + "Unity", new[] { CoreAssembly, UnityAssembly, audioCore }, allowUnityModules: true),
                new RuntimeAssemblyRule(AudioAssemblyPrefix + "UiBridge", new[] { CoreAssembly, audioCore, UiCoreAssembly }, uiBridge: true));
            ValidatePackage(LocalizationPackage, "L1 内容", new[] { CorePackage, UnityPackage, "com.unity.textmeshpro" },
                new RuntimeAssemblyRule(localizationCore, new[] { CoreAssembly }),
                new RuntimeAssemblyRule(LocalizationAssemblyPrefix + "Unity",
                    new[] { CoreAssembly, UnityAssembly, localizationCore, textMeshPro }, allowUnityModules: true));
            ValidatePackage(ConfigPackage, "L1 内容", new[] { CorePackage, UnityPackage, "com.code-philosophy.luban" },
                new RuntimeAssemblyRule(configCore, new[] { CoreAssembly }),
                new RuntimeAssemblyRule(ConfigAssemblyPrefix + "Luban",
                    new[] { CoreAssembly, UnityAssembly, configCore, "Luban.Runtime" }, allowUnityModules: true));
            ValidatePackage(InputPackage, "输入", new[] { CorePackage, UnityPackage, "com.unity.inputsystem" },
                new RuntimeAssemblyRule(inputCore, new[] { CoreAssembly }),
                new RuntimeAssemblyRule(InputAssemblyPrefix + "InputSystem", new[] { CoreAssembly, UnityAssembly, inputCore, inputSystem }),
                new RuntimeAssemblyRule(InputAssemblyPrefix + "UiBridge", new[] { CoreAssembly, inputCore, UiCoreAssembly, inputSystem }, uiBridge: true));
            ValidatePackage(EntityPackage, "实体", new[] { CorePackage, UnityPackage },
                new RuntimeAssemblyRule(entityCore, new[] { CoreAssembly }),
                new RuntimeAssemblyRule(entityUnity, new[] { CoreAssembly, UnityAssembly, entityCore }, allowUnityModules: true),
                new RuntimeAssemblyRule(VfxAssembly, new[] { CoreAssembly, UnityAssembly, entityUnity }, allowUnityModules: true));
            ValidatePackage("com.liteframework.network", "L2", new[] { CorePackage },
                new RuntimeAssemblyRule(networkContracts, new[] { CoreAssembly }),
                new RuntimeAssemblyRule("LiteFramework.Network.Custom", new[] { CoreAssembly, networkContracts }));
            ValidatePackage(UiPackage, "UI", new[] { CorePackage, UnityPackage, "com.unity.ugui", "com.unity.textmeshpro" },
                new RuntimeAssemblyRule(UiCoreAssembly, new[] { CoreAssembly }),
                new RuntimeAssemblyRule("LiteFramework.UI.Ugui",
                    new[] { CoreAssembly, UnityAssembly, UiCoreAssembly, "UnityEngine.UI", textMeshPro }, allowUnityModules: true));
            ValidatePackage("com.liteframework.ui.mvp", "UI", new[] { CorePackage, UiPackage },
                new RuntimeAssemblyRule("LiteFramework.UI.Mvp", new[] { CoreAssembly, UiCoreAssembly }));
            ValidatePackage("com.liteframework.ui.mvvm", "UI", new[] { CorePackage, UiPackage },
                new RuntimeAssemblyRule("LiteFramework.UI.Mvvm", new[] { CoreAssembly, UiCoreAssembly }));

            void ValidatePackage(string name, string scope, string[] dependencies, params RuntimeAssemblyRule[] rules)
            {
                PackageInfo package = packages.Find(candidate => candidate.Name == name);
                if (package == null) return;

                int before = report.ErrorCount;
                bool allowModulesInManifest = name == EntityPackage || name == LocalizationPackage || name == ConfigPackage;
                ValidateManifestDependencies(package, dependencies, report, scope, allowModulesInManifest);
                foreach (RuntimeAssemblyRule rule in rules)
                    ValidateRuntimeAssemblyPresence(name, rule.Name, byAssembly, report);

                AssemblyInfo[] packageAssemblies = assemblies.Where(assembly => assembly.PackageName == name).ToArray();
                foreach (AssemblyInfo assembly in packageAssemblies)
                {
                    if (assembly.EditorOrTest)
                    {
                        if (scope == "UI" || scope == "L1 内容")
                        {
                            string[] allowedReferences = rules.SelectMany(rule => rule.References)
                                .Concat(packageAssemblies.Select(candidate => candidate.Name)).Distinct().ToArray();
                            ValidateRuntimeReferences(assembly, byAssembly, report, rules.Any(rule => rule.AllowUnityModules),
                                allowedReferences, builtInModulesOnly: true);
                        }
                        continue;
                    }

                    RuntimeAssemblyRule ruleForAssembly = Array.Find(rules, rule => rule.Name == assembly.Name);
                    if (ruleForAssembly == null)
                    {
                        report.Error(assembly.File, "运行时程序集没有声明依赖边界：" + assembly.Name + "。");
                        continue;
                    }
                    ValidateRuntimeReferences(assembly, byAssembly, report, ruleForAssembly.AllowUnityModules,
                        ruleForAssembly.References, builtInModulesOnly: true);
                    if (ruleForAssembly.UiBridge)
                        ValidateUiBridgeGate(assembly, scope, report);
                }
                if (report.ErrorCount == before) report.Pass(name, scope + " 依赖边界检查通过。");
            }
        }

        private static void ValidatePureRuntimeAssemblies(List<AssemblyInfo> assemblies, ValidationReport report)
        {
            foreach (AssemblyInfo assembly in assemblies)
            {
                if (assembly.EditorOrTest || assembly.NoEngineReferences) continue;
                if (assembly.Name.EndsWith(".Core", StringComparison.Ordinal) ||
                    assembly.Name.EndsWith(".Contracts", StringComparison.Ordinal) ||
                    assembly.Name.EndsWith(".Custom", StringComparison.Ordinal) ||
                    assembly.Name == "LiteFramework.UI.Mvp" || assembly.Name == "LiteFramework.UI.Mvvm" ||
                    assembly.Name == AudioAssemblyPrefix + "UiBridge" || assembly.Name == "LiteFramework.Async.UniTask.UiBridge")
                    report.Error(assembly.File, "运行时 asmdef 必须设置 noEngineReferences: true。");
            }
        }

        private static void ValidateUiBridgeGate(AssemblyInfo assembly, string scope, ValidationReport report)
        {
            if (!assembly.HasUiCoreVersionDefine || !assembly.DefineConstraints.Contains(UiCoreDefine))
                report.Error(assembly.File, scope + " UI 桥接必须由 UI 包版本定义及对应的编译约束启用。");
        }

        private static void ValidateGasPackage(List<PackageInfo> packages, List<AssemblyInfo> assemblies,
            Dictionary<string, AssemblyInfo> byAssembly, ValidationReport report)
        {
            PackageInfo package = packages.Find(candidate => candidate.Name == GasPackage);
            if (package == null) return;

            int before = report.ErrorCount;
            const string gasCore = GasPrefix + "Core";
            const string gasUnity = GasPrefix + "Unity";
            const string gasBridge = GasPrefix + "CueBridge";
            ValidateManifestDependencies(package, new[] { CorePackage, UnityPackage }, report, "L3 GAS");
            ValidateRuntimeAssemblyPresence(GasPackage, gasCore, byAssembly, report);
            ValidateRuntimeAssemblyPresence(GasPackage, gasUnity, byAssembly, report);
            ValidateRuntimeAssemblyPresence(GasPackage, gasBridge, byAssembly, report);
            foreach (AssemblyInfo assembly in assemblies)
            {
                if (assembly.PackageName != GasPackage || assembly.EditorOrTest) continue;
                string[] required;
                switch (assembly.Name)
                {
                    case gasCore:
                        required = new[] { CoreAssembly };
                        break;
                    case gasUnity:
                        required = new[] { CoreAssembly, UnityAssembly, gasCore };
                        break;
                    case gasBridge:
                        required = new[] { CoreAssembly, gasCore, gasUnity, VfxAssembly, AudioAssemblyPrefix + "Core" };
                        ValidateGasGate(EntityPackage, "LITEFRAMEWORK_HAS_ENTITY");
                        ValidateGasGate(AudioPackage, "LITEFRAMEWORK_HAS_AUDIO");
                        break;
                    default:
                        report.Error(assembly.File, "GAS 不允许额外的运行时程序集：" + assembly.Name + "。");
                        continue;
                }
                ValidateRuntimeReferences(assembly, byAssembly, report, false, required);
                foreach (string reference in required)
                    if (ShouldRequireGasReference(assembly, reference, byAssembly) &&
                        !assembly.References.Contains(reference))
                        report.Error(assembly.File, "GAS 缺少程序集引用：" + reference + "。");

                void ValidateGasGate(string dependency, string define)
                {
                    if (!assembly.DefineConstraints.Contains(define) || !HasVersionDefine(assembly.Json, dependency, define))
                        report.Error(assembly.File, "GAS CueBridge 缺少包版本定义及对应的编译约束：" + dependency + "。");
                }
            }
            if (report.ErrorCount == before) report.Pass(package.Name, "L3 GAS 依赖边界检查通过。");
        }

        private static bool ShouldRequireGasReference(AssemblyInfo assembly, string reference,
            Dictionary<string, AssemblyInfo> byAssembly)
        {
            bool optionalMedia = reference == VfxAssembly || reference == AudioAssemblyPrefix + "Core";
            return !optionalMedia || byAssembly.ContainsKey(reference);
        }

        private static void ValidateUpstreamDependencies(List<PackageInfo> packages, List<AssemblyInfo> assemblies,
            Dictionary<string, AssemblyInfo> byAssembly, ValidationReport report)
        {
            foreach (PackageInfo package in packages)
                if ((IsLayerZero(package.Name) || IsUiPackage(package.Name)) &&
                    package.Dependencies.Any(dependency => IsPackageFamily(dependency, AudioPackage)))
                    report.Error(package.Name, "该包不得反向依赖音频插件。");

            foreach (AssemblyInfo assembly in assemblies)
            {
                bool layerZero = IsLayerZero(assembly.PackageName);
                if ((layerZero || IsUiPackage(assembly.PackageName)) && ReferencesFamily(AudioPackage, AudioAssemblyPrefix))
                    report.Error(assembly.File, "该程序集不得反向依赖音频插件。");
                if (!layerZero) continue;
                if (ReferencesFamily(UiPackage, "LiteFramework.UI."))
                    report.Error(assembly.File, "L0 程序集不得引用任何 UI 插件。");
                if (ReferencesFamily(LocalizationPackage, LocalizationAssemblyPrefix) || ReferencesFamily(ConfigPackage, ConfigAssemblyPrefix))
                    report.Error(assembly.File, "L0 程序集不得反向依赖本地化或配置表插件。");
                if (ReferencesFamily(InputPackage, InputAssemblyPrefix) || ReferencesFamily(EntityPackage, EntityAssemblyPrefix) ||
                    assembly.References.Contains(VfxAssembly) || assembly.PrecompiledReferences.Contains(VfxAssembly + ".dll"))
                    report.Error(assembly.File, "L0 程序集不得反向依赖输入或实体插件。");
                if (ReferencesFamily(GasPackage, GasPrefix))
                    report.Error(assembly.File, "L0 程序集不得反向依赖 GAS 插件。");

                bool ReferencesFamily(string package, string assemblyPrefix) =>
                    assembly.References.Any(reference => reference.StartsWith(assemblyPrefix, StringComparison.Ordinal) ||
                        byAssembly.TryGetValue(reference, out AssemblyInfo target) && IsPackageFamily(target.PackageName, package)) ||
                    assembly.PrecompiledReferences.Any(reference => reference.StartsWith(assemblyPrefix, StringComparison.Ordinal));
            }
        }

        private static bool IsLayerZero(string name) => name == CorePackage || name == UnityPackage;

        private static bool IsPackageFamily(string name, string family) =>
            name == family || name.StartsWith(family + ".", StringComparison.Ordinal);

        private static bool IsUiPackage(string name) => IsPackageFamily(name, UiPackage);

        private static void ValidateBatchThreeBPlugins(List<PackageInfo> packages, List<AssemblyInfo> assemblies,
            Dictionary<string, AssemblyInfo> byAssembly, ValidationReport report)
        {
            ValidatePlugin("com.liteframework.async.unitask", "LiteFramework.Async.UniTask",
                new[] { CorePackage, "com.cysharp.unitask" },
                new[] { CoreAssembly, "UniTask" }, allowUnityModules: true);
            ValidatePlugin("com.liteframework.serialization.newtonsoft", "LiteFramework.Serialization.Newtonsoft",
                new[] { CorePackage, "com.unity.nuget.newtonsoft-json" },
                new[] { CoreAssembly, "Unity.Newtonsoft.Json" }, allowUnityModules: true);

            PackageInfo asyncPackage = packages.Find(candidate => candidate.Name == "com.liteframework.async.unitask");
            if (asyncPackage == null) return;
            int before = report.ErrorCount;
            ValidateRuntimeAssemblyPresence(asyncPackage.Name, "LiteFramework.Async.UniTask.UiBridge", byAssembly, report);
            foreach (AssemblyInfo assembly in assemblies)
            {
                if (assembly.PackageName != asyncPackage.Name || assembly.EditorOrTest || assembly.Name != "LiteFramework.Async.UniTask.UiBridge") continue;
                ValidateRuntimeReferences(assembly, byAssembly, report, allowUnityReferences: false, allowedReferences: new[] { "LiteFramework.Async.UniTask", "LiteFramework.UI.Core", "UniTask" });
                ValidateUiBridgeGate(assembly, "UniTask", report);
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
                    ValidateRuntimeReferences(assembly, byAssembly, report, allowUnityReferences: allowUnityModules, allowedReferences: references, builtInModulesOnly: allowUnityModules);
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
            ValidateManifestDependencies(package, new[] { CorePackage, UnityPackage,
                UiPackage, "com.demigiant.dotween", "com.unity.ugui" }, report, "DOTween");
            if (!byAssembly.TryGetValue(DotweenAssembly, out AssemblyInfo runtime) ||
                runtime.PackageName != DotweenPackage || runtime.EditorOrTest)
                report.Error(DotweenPackage, "缺少运行时程序集 " + DotweenAssembly + "。");

            string[] allowed = { CoreAssembly, UnityAssembly, "LiteFramework.UI.Core",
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
            IsLayerZero(packageName) || IsUiPackage(packageName);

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
        /// 声明一个运行时程序集允许使用的引用及 UI 桥接门控。
        /// </summary>
        private sealed class RuntimeAssemblyRule
        {
            public RuntimeAssemblyRule(string name, string[] references, bool allowUnityModules = false, bool uiBridge = false)
            {
                Name = name;
                References = references;
                AllowUnityModules = allowUnityModules;
                UiBridge = uiBridge;
            }

            public string Name { get; }
            public string[] References { get; }
            public bool AllowUnityModules { get; }
            public bool UiBridge { get; }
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
                string json, bool hasEmptyReferences, bool editorOrTest)
            {
                Name = name; PackageName = packageName; File = file; NoEngineReferences = noEngineReferences; References = references;
                PrecompiledReferences = precompiledReferences;
                DefineConstraints = defineConstraints;
                Json = json;
                HasEmptyReferences = hasEmptyReferences;
                EditorOrTest = editorOrTest;
            }
            public string Name { get; }
            public string PackageName { get; }
            public string File { get; }
            public bool NoEngineReferences { get; }
            public List<string> References { get; }
            public List<string> PrecompiledReferences { get; }
            public List<string> DefineConstraints { get; }
            public string Json { get; }
            public bool HasUiCoreVersionDefine => HasVersionDefine(Json, UiPackage, UiCoreDefine);
            public bool HasEmptyReferences { get; }
            public bool EditorOrTest { get; }
        }
    }
}
