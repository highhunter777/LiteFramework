using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using dnlib.DotNet;
using HybridCLR;
using HybridCLR.CodeGen.AOT;
using HybridCLR.Meta;
using HybridCLR.Settings;
using HybridCLR.Utils;
using UnityEditor;
using UnityEditor.Build.Player;
using UnityEngine;

namespace LiteFramework.HotUpdate.HybridClr.Editor
{
    /// <summary>编译目标平台的热更程序集并导出按依赖顺序排列的资源清单。</summary>
    public static class HotUpdateBuildTools
    {
        [MenuItem("LiteFramework/Hot Update/Build and Export Selected Config")]
        private static void BuildSelectedConfig()
        {
            var config = Selection.activeObject as HotUpdateBuildConfig;
            if (config == null) throw new InvalidOperationException("请先选中 HotUpdateBuildConfig 资产。");
            BuildAndExport(config, EditorUserBuildSettings.activeBuildTarget, EditorUserBuildSettings.development);
        }

        public static void BuildForCi()
        {
            string[] args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, "-hotUpdateConfig");
            if (index < 0 || index == args.Length - 1)
                throw new ArgumentException("须通过 -hotUpdateConfig 传入配置资产路径。");
            var config = AssetDatabase.LoadAssetAtPath<HotUpdateBuildConfig>(args[index + 1]);
            if (config == null) throw new FileNotFoundException("找不到热更构建配置。", args[index + 1]);
            BuildAndExport(config, EditorUserBuildSettings.activeBuildTarget, EditorUserBuildSettings.development);
        }

        public static void BuildAndExport(HotUpdateBuildConfig config, BuildTarget target, bool developmentBuild = false)
        {
            if (config == null) throw new ArgumentNullException(nameof(config));
            if (!HotUpdateManifest.IsFileName(config.ManifestFileName) ||
                !config.ManifestFileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("清单文件名须以 .json 结尾。", nameof(config));
            string manifestPath = Path.Combine(ResolveOutput(config.ManifestOutputDirectory), config.ManifestFileName);
            string aotOutput = ResolveOutput(config.AotOutputDirectory);
            string hotOutput = ResolveOutput(config.HotUpdateOutputDirectory);

            var settings = HybridCLRSettings.instance;
            if (!settings.enable) throw new InvalidOperationException("当前项目尚未启用 HybridCLR。");
            var names = SettingsUtil.HotUpdateAssemblyNamesExcludePreserved;
            if (names.Count == 0) throw new InvalidOperationException("HybridCLR 未配置可导出的热更程序集。");
            if (names.Any(name => !HotUpdateManifest.IsFileName(name)) ||
                names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Count)
                throw new InvalidOperationException("HybridCLR 热更程序集名称无效或重复。");

            string compiled = SettingsUtil.GetHotUpdateDllsOutputDirByTarget(target);
            CompilePlayerScripts(target, developmentBuild, compiled);
            var resolver = MetaUtil.CreateHotUpdateAssemblyResolver(target, names);
            var hotPaths = names.Select(name => resolver.ResolveAssembly(name, true));
            string[] sortedHot = SortByDependencies(hotPaths);
            var aotNames = CollectAotAssemblies(target, names, settings.maxGenericReferenceIteration,
                config.AdditionalAotAssemblies ?? Array.Empty<string>());
            string aotInput = SettingsUtil.GetAssembliesPostIl2CppStripDir(target);
            var aotPaths = aotNames.Select(name => Path.Combine(aotInput, name));

            var output = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            var manifest = new HotUpdateManifest
            {
                AotMetadataAssemblies = PrepareExports(aotPaths, aotOutput, output),
                HotUpdateAssemblies = PrepareExports(sortedHot, hotOutput, output)
            };

            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (var file in output) WriteExport(file.Key, file.Value);
                WriteExport(manifestPath, System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(manifest, true)));
            }
            finally { AssetDatabase.StopAssetEditing(); }

            AssetDatabase.Refresh();
            Debug.Log($"热更导出完成，AOT 元数据 {manifest.AotMetadataAssemblies.Length} 项，热更程序集 {manifest.HotUpdateAssemblies.Length} 项。");
        }

        private static void CompilePlayerScripts(BuildTarget target, bool developmentBuild, string output)
        {
            Directory.CreateDirectory(output);
            try
            {
                var result = PlayerBuildInterface.CompilePlayerScripts(new ScriptCompilationSettings
                {
                    group = BuildPipeline.GetBuildTargetGroup(target),
                    target = target,
                    options = developmentBuild ? ScriptCompilationOptions.DevelopmentBuild : ScriptCompilationOptions.None
                }, output);
                if (result.assemblies == null || result.assemblies.Count == 0)
                    throw new InvalidOperationException($"未能编译 {target} 的玩家程序集。");
            }
            finally { EditorUtility.ClearProgressBar(); }
        }

        private static IEnumerable<string> CollectAotAssemblies(BuildTarget target, List<string> hotNames,
            int maxIterations, IEnumerable<string> additional)
        {
            var collector = new AssemblyReferenceDeepCollector(MetaUtil.CreateHotUpdateAndAOTAssemblyResolver(target, hotNames), hotNames);
            var analyzer = new AOTReferenceAnalyzer(new AOTReferenceAnalyzer.Options
            {
                MaxIterationCount = Math.Min(20, maxIterations),
                Collector = collector
            });
            analyzer.Run();

            var names = analyzer.AotGenericTypes.Select(type => type.Type.Module.Name.String)
                .Concat(analyzer.AotGenericMethods.Select(method => method.Method.Module.Name.String))
                .Concat(additional)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            if (names.Any(name => !HotUpdateManifest.IsFileName(name) || !name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("AOT 元数据名称须为有效的 DLL 文件名。");
            return names;
        }

        internal static string[] SortByDependencies(IEnumerable<string> dllPaths)
        {
            var modules = new Dictionary<string, (string Path, string[] References)>(StringComparer.OrdinalIgnoreCase);
            foreach (string path in dllPaths)
            {
                using var module = ModuleDefMD.Load(path);
                if (module.Assembly == null) throw new InvalidDataException($"文件缺少程序集标识：{path}。");
                string name = module.Assembly.Name.String;
                string[] references = module.GetAssemblyRefs().Select(reference => reference.Name.String).ToArray();
                if (!modules.TryAdd(name, (path, references)))
                    throw new InvalidDataException($"热更程序集名称重复：{name}。");
            }

            return SortGraph(modules.ToDictionary(item => item.Key, item => item.Value.References, modules.Comparer))
                .Select(name => modules[name].Path)
                .ToArray();
        }

        internal static string[] SortGraph(Dictionary<string, string[]> graph)
        {
            var names = graph.Keys.ToDictionary(name => name, graph.Comparer);
            var visiting = new HashSet<string>(graph.Comparer);
            var visited = new HashSet<string>(graph.Comparer);
            var ordered = new List<string>(graph.Count);
            var path = new List<string>();
            foreach (string name in graph.Keys.OrderBy(value => value, StringComparer.Ordinal))
                Visit(name);
            return ordered.ToArray();

            void Visit(string name)
            {
                if (visited.Contains(name) || !graph.TryGetValue(name, out var refs)) return;
                if (!visiting.Add(name))
                    throw new InvalidDataException("热更程序集存在循环依赖：" + string.Join(" → ", path.Append(name)));
                path.Add(name);
                foreach (string dependency in refs.OrderBy(value => value, StringComparer.Ordinal))
                    if (names.TryGetValue(dependency, out string declaredName)) Visit(declaredName);
                path.RemoveAt(path.Count - 1);
                visiting.Remove(name);
                visited.Add(name);
                ordered.Add(name);
            }
        }

        private static HotUpdateManifest.AssemblyFile[] PrepareExports(IEnumerable<string> inputs, string directory,
            Dictionary<string, byte[]> output)
        {
            var entries = new List<HotUpdateManifest.AssemblyFile>();
            foreach (string input in inputs)
            {
                if (!File.Exists(input))
                    throw new FileNotFoundException("找不到构建产物。请先为同一目标生成裁剪后的 AOT 程序集。", input);
                byte[] bytes = File.ReadAllBytes(input);
                string name = Path.GetFileName(input);
                if (name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) name += ".bytes";
                string path = Path.Combine(directory, name);
                if (!output.TryAdd(path, bytes)) throw new InvalidOperationException($"导出文件路径重复：{path}。");
                entries.Add(new HotUpdateManifest.AssemblyFile { FileName = name, Sha256 = HotUpdateManifest.ComputeSha256(bytes) });
            }
            return entries.ToArray();
        }

        private static string ResolveOutput(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory) || Path.IsPathRooted(directory))
                throw new ArgumentException("导出目录须为以 Assets 开头的项目相对路径。", nameof(directory));
            string path = Path.GetFullPath(Path.Combine(SettingsUtil.ProjectDir, directory));
            string root = Path.GetFullPath(Application.dataPath);
            if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("导出目录须位于 Assets 下。", nameof(directory));
            return path;
        }

        private static void WriteExport(string path, byte[] bytes)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temporary, bytes);
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
    }
}
